using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Step 8: automatic identity linking. Without a link, erasure on a source finds "nothing to erase" and
    /// completes while the person's rows are still there. This service searches the approved Email/Phone
    /// columns of each source for the principal's own e-mail and phone, and offers the keys it finds.
    /// </summary>
    public class IdentityLinkingService : IIdentityLinkingService
    {
        private const string KeyProtectorPurpose = "Kavach.PrincipalIdentityMap.ExternalKey.v1";
        private const string CandidateProtectorPurpose = "Kavach.IdentityLinking.Candidate.v1";
        private static readonly TimeSpan CandidateLifetime = TimeSpan.FromMinutes(30);
        private const int MaxKeysPerProbe = 10;
        private const int MaxCandidates = 10;

        private static readonly HashSet<string> NumericTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "tinyint", "smallint", "mediumint", "int", "integer", "bigint", "decimal", "numeric",
            "float", "double", "real", "double precision", "money"
        };

        private readonly IDataPrincipalRepository _principals;
        private readonly IDataSourceRepository _dataSources;
        private readonly ISchemaFieldMappingRepository _liveMappings;
        private readonly IPrincipalIdentityMapRepository _identityMaps;
        private readonly IPrincipalIdentityMapService _identityMapService;
        private readonly IMappingVersionService _mappingVersions;
        private readonly ISourceConnectionResolver _connectionResolver;
        private readonly IDataProtector _keyProtector;
        private readonly ITimeLimitedDataProtector _candidateProtector;
        private readonly ILogger<IdentityLinkingService> _logger;

        public IdentityLinkingService(
            IDataPrincipalRepository principals,
            IDataSourceRepository dataSources,
            ISchemaFieldMappingRepository liveMappings,
            IPrincipalIdentityMapRepository identityMaps,
            IPrincipalIdentityMapService identityMapService,
            IMappingVersionService mappingVersions,
            ISourceConnectionResolver connectionResolver,
            IDataProtectionProvider dataProtectionProvider,
            ILogger<IdentityLinkingService> logger)
        {
            _principals = principals;
            _dataSources = dataSources;
            _liveMappings = liveMappings;
            _identityMaps = identityMaps;
            _identityMapService = identityMapService;
            _mappingVersions = mappingVersions;
            _connectionResolver = connectionResolver;
            _keyProtector = dataProtectionProvider.CreateProtector(KeyProtectorPurpose);
            _candidateProtector = dataProtectionProvider.CreateProtector(CandidateProtectorPurpose).ToTimeLimitedDataProtector();
            _logger = logger;
        }

        // ------------------------------------------------------------------ public API

        public async Task<IdentityDiscoveryResponse> DiscoverAsync(
            Guid organizationId, Guid dataPrincipalId, Guid? dataSourceId, CancellationToken cancellationToken = default)
        {
            var principal = await _principals.GetWithIdentifiersAsync(dataPrincipalId, organizationId, cancellationToken)
                            ?? throw new KeyNotFoundException("DataPrincipal not found in your organization.");

            List<DataSourceConfig> sources;
            if (dataSourceId.HasValue)
            {
                var ds = await _dataSources.FindActiveAsync(dataSourceId.Value, organizationId, tracking: false, cancellationToken)
                         ?? throw new KeyNotFoundException("Data source not found.");
                if (ds.DbType == DataSourceDbType.Internal)
                    throw new InvalidOperationException("The internal Kavach source does not need an identity link.");
                sources = new List<DataSourceConfig> { ds };
            }
            else
            {
                sources = (await _dataSources.GetAllByOrganizationAsync(organizationId, null, cancellationToken))
                    .Where(d => d.IsActive && d.DbType != DataSourceDbType.Internal)
                    .OrderBy(d => d.SourceName)
                    .ToList();
            }

            var results = new List<IdentitySourceResult>();
            foreach (var ds in sources)
                results.Add(await DiscoverForSourceAsync(organizationId, principal, ds, cancellationToken));

            return new IdentityDiscoveryResponse(dataPrincipalId, DateTime.UtcNow, results);
        }

        public async Task<IdentitySourceResult> DiscoverForSourceAsync(
            Guid organizationId, DataPrincipal principal, DataSourceConfig dataSource, CancellationToken cancellationToken = default)
        {
            var notes = new List<string>();
            var none = new List<IdentityMatchCandidate>();

            // 1. Already linked? Then there is nothing to search.
            var existing = await _identityMaps.GetByPrincipalAndDataSourceAsync(
                principal.DataPrincipalId, dataSource.Id, organizationId, cancellationToken);
            if (existing != null)
            {
                return Result(dataSource, IdentityDiscoveryOutcome.AlreadyLinked, MaskStoredKey(existing.EncryptedExternalKey), none, notes);
            }

            // 2. What to search with, and where.
            var emails = PrincipalEmails(principal);
            var phones = PrincipalPhones(principal);
            if (emails.Count == 0 && phones.Count == 0)
            {
                notes.Add("This principal has no e-mail or mobile number in Kavach to search with.");
                return Result(dataSource, IdentityDiscoveryOutcome.NothingToSearch, null, none, notes);
            }

            List<SchemaFieldMapping> mappings;
            try
            {
                mappings = await LoadMappingsAsync(organizationId, dataSource, notes, cancellationToken);
            }
            catch (InvalidOperationException ex)
            {
                notes.Add(ex.Message);
                return Result(dataSource, IdentityDiscoveryOutcome.Unavailable, null, none, notes);
            }

            var probes = BuildProbes(mappings, emails, phones);
            if (probes.Count == 0)
            {
                notes.Add("No mapped column of this source is marked as Email or Phone (with a lookup key), so there is nothing to search in. Map one, or link the key by hand.");
                return Result(dataSource, IdentityDiscoveryOutcome.NothingToSearch, null, none, notes);
            }

            // 3. Search the source.
            ResolvedSourceConnection connection;
            try
            {
                connection = await _connectionResolver.ResolveDiscoveryAsync(dataSource, "Identity search", cancellationToken);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                notes.Add(ex.Message);
                return Result(dataSource, IdentityDiscoveryOutcome.Unavailable, null, none, notes);
            }

            var found = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var failedProbes = 0;
            foreach (var probe in probes)
            {
                List<string> keys;
                try
                {
                    keys = await connection.Connector.FindLookupKeysAsync(
                        connection.ConnectionString, probe.SchemaName, probe.TableName, probe.KeyColumn, probe.MatchColumn,
                        probe.Values, probe.IgnoreCase, MaxKeysPerProbe, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    failedProbes++;
                    _logger.LogWarning(ex, "Identity search failed on {Schema}.{Table} of data source {DataSourceId}.",
                        probe.SchemaName, probe.TableName, dataSource.Id);
                    notes.Add($"Could not search {probe.SchemaName}.{probe.TableName}.{probe.MatchColumn}: {connection.Connector.DescribeFailure(ex)}");
                    continue;
                }

                if (keys.Count >= MaxKeysPerProbe)
                    notes.Add($"{probe.SchemaName}.{probe.TableName}.{probe.MatchColumn} matched {MaxKeysPerProbe} or more keys; only the first {MaxKeysPerProbe} are shown. The value may be shared (for example a parent's phone).");

                foreach (var key in keys)
                {
                    if (!found.TryGetValue(key, out var where))
                        found[key] = where = new List<string>();
                    var label = $"{probe.SchemaName}.{probe.TableName}.{probe.MatchColumn} ({probe.Field}) -> {probe.KeyColumn}";
                    if (!where.Contains(label)) where.Add(label);
                }
            }

            if (failedProbes == probes.Count)
                return Result(dataSource, IdentityDiscoveryOutcome.Unavailable, null, none, notes);

            // 4. Candidates. Most evidence first.
            var candidates = new List<IdentityMatchCandidate>();
            foreach (var (key, where) in found.OrderByDescending(f => f.Value.Count).ThenBy(f => f.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (candidates.Count == MaxCandidates)
                {
                    notes.Add($"More than {MaxCandidates} keys matched; only the first {MaxCandidates} are listed.");
                    break;
                }

                var owner = await _identityMapService.ResolveByExternalKeyAsync(dataSource.Id, organizationId, key, cancellationToken);
                var linkedElsewhere = owner != null && owner.DataPrincipalId != principal.DataPrincipalId;
                var token = _candidateProtector.Protect(
                    JsonSerializer.Serialize(new IdentityCandidatePayload(organizationId, principal.DataPrincipalId, dataSource.Id, key)),
                    CandidateLifetime);
                candidates.Add(new IdentityMatchCandidate(MaskKey(key), token, where, linkedElsewhere));
            }

            var usable = candidates.Count(c => !c.LinkedToAnotherPrincipal);
            if (candidates.Count > 0 && usable == 0)
                notes.Add("Every matching key is already linked to another principal (shared e-mail or phone?). Check before linking.");

            var outcome = usable switch
            {
                0 => IdentityDiscoveryOutcome.NoMatch,
                1 => IdentityDiscoveryOutcome.UniqueMatch,
                _ => IdentityDiscoveryOutcome.AmbiguousMatch
            };
            return Result(dataSource, outcome, null, candidates, notes);
        }

        public async Task<PrincipalIdentityMapResponse> ConfirmAsync(
            Guid organizationId, ConfirmIdentityLinkRequest request, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.CandidateToken))
                throw new ArgumentException("CandidateToken is required.");

            IdentityCandidatePayload? payload;
            try
            {
                payload = JsonSerializer.Deserialize<IdentityCandidatePayload>(_candidateProtector.Unprotect(request.CandidateToken));
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
            {
                throw new ArgumentException("This match has expired or is not valid. Run the identity search again.");
            }

            if (payload == null || payload.OrganizationId != organizationId)
                throw new ArgumentException("This match has expired or is not valid. Run the identity search again.");

            // Same checks as a manual link: principal and source belong to the org, key not linked twice.
            return await _identityMapService.LinkAsync(
                organizationId,
                new LinkPrincipalIdentityRequest(payload.DataPrincipalId, payload.DataSourceId, payload.Key),
                cancellationToken);
        }

        // ------------------------------------------------------------------ helpers

        private async Task<List<SchemaFieldMapping>> LoadMappingsAsync(
            Guid organizationId, DataSourceConfig ds, List<string> notes, CancellationToken cancellationToken)
        {
            if (_mappingVersions.IsApprovalRequired(ds.DbType))
            {
                // Throws InvalidOperationException when the approved snapshot fails its integrity check.
                var approved = await _mappingVersions.GetApprovedMappingsAsync(organizationId, ds.Id, cancellationToken);
                if (approved != null)
                {
                    notes.Add($"Searched the columns of approved mapping version v{approved.VersionNumber}.");
                    return approved.Mappings;
                }

                notes.Add("No approved mapping version yet: searched the current (unapproved) mappings.");
            }

            return await _liveMappings.GetByDataSourceAsync(ds.Id, organizationId, includeInactive: false, cancellationToken);
        }

        private static List<IdentityProbe> BuildProbes(List<SchemaFieldMapping> mappings, List<string> emails, List<string> phones)
        {
            var probes = new List<IdentityProbe>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var m in mappings)
            {
                if (m.CanonicalField is not (PersonalDataField.Email or PersonalDataField.Phone)) continue;
                if (string.IsNullOrWhiteSpace(m.LookupKeyColumn)) continue;
                if (string.Equals(m.ColumnName, m.LookupKeyColumn, StringComparison.OrdinalIgnoreCase)) continue;
                if (!seen.Add($"{m.SchemaName}.{m.TableName}.{m.ColumnName}.{m.LookupKeyColumn}")) continue;

                var numeric = NumericTypes.Contains((m.DataType ?? string.Empty).Trim());
                List<object> values;

                if (m.CanonicalField == PersonalDataField.Email)
                {
                    if (numeric) continue;
                    values = emails.Cast<object>().ToList();
                }
                else
                {
                    values = numeric
                        ? phones.SelectMany(p => new object[] { long.Parse(p), long.Parse("91" + p) }).Distinct().ToList()
                        : phones.SelectMany(PhoneVariants).Distinct(StringComparer.Ordinal).Cast<object>().ToList();
                }

                if (values.Count == 0) continue;
                probes.Add(new IdentityProbe(
                    m.SchemaName, m.TableName, m.LookupKeyColumn, m.ColumnName, m.CanonicalField.Value, values,
                    IgnoreCase: m.CanonicalField == PersonalDataField.Email));
            }

            return probes;
        }

        private static List<string> PrincipalEmails(DataPrincipal p)
        {
            var raw = new List<string?> { p.Email };
            raw.AddRange(p.Identifiers.Where(i => i.Kind.Contains("mail", StringComparison.OrdinalIgnoreCase)).Select(i => i.Value));
            return raw
                .Where(v => !string.IsNullOrWhiteSpace(v) && v.Contains('@'))
                .Select(v => v!.Trim().ToLowerInvariant())
                .Distinct()
                .ToList();
        }

        /// <summary>Last 10 digits of every mobile/phone the principal has (Indian numbers).</summary>
        private static List<string> PrincipalPhones(DataPrincipal p)
        {
            var raw = new List<string?> { p.Mobile };
            raw.AddRange(p.Identifiers
                .Where(i => i.Kind.Contains("mobile", StringComparison.OrdinalIgnoreCase)
                            || i.Kind.Contains("phone", StringComparison.OrdinalIgnoreCase))
                .Select(i => i.Value));

            return raw
                .Select(v => new string((v ?? string.Empty).Where(char.IsAsciiDigit).ToArray()))
                .Where(d => d.Length >= 10)
                .Select(d => d[^10..])
                .Distinct()
                .ToList();
        }

        /// <summary>The ways a 10-digit Indian mobile is usually stored. Exact matches keep the column's index usable.</summary>
        private static IEnumerable<string> PhoneVariants(string last10) => new[]
        {
            last10,
            "0" + last10,
            "91" + last10,
            "+91" + last10,
            "+91 " + last10,
            "+91-" + last10,
            "0091" + last10,
            $"{last10[..5]} {last10[5..]}",
            $"+91 {last10[..5]} {last10[5..]}"
        };

        private string MaskStoredKey(string encryptedKey)
        {
            try
            {
                return MaskKey(_keyProtector.Unprotect(encryptedKey));
            }
            catch (CryptographicException)
            {
                return "***";
            }
        }

        private static string MaskKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return "***";
            if (key.Length <= 2) return new string('*', key.Length);
            return $"{key[0]}{new string('*', key.Length - 2)}{key[^1]}";
        }

        private static IdentitySourceResult Result(
            DataSourceConfig ds, IdentityDiscoveryOutcome outcome, string? existingMasked,
            List<IdentityMatchCandidate> candidates, List<string> notes) =>
            new(ds.Id, ds.SourceName, outcome, existingMasked, candidates, notes);
    }
}
