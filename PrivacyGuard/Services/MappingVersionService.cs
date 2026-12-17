using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    /// <summary>
    /// Step 4: mapping versions and DPO approval. Admins edit live mappings freely; a version is a frozen
    /// copy that the DPO approves, and erasure jobs run only on the approved copy.
    /// </summary>
    public class MappingVersionService : IMappingVersionService
    {
        private readonly IMappingVersionRepository _versions;
        private readonly IDataSourceRepository _dataSources;
        private readonly ISchemaFieldMappingRepository _mappings;
        private readonly ITableScopeRepository _tableScopes;
        private readonly IColumnSuggestionRepository _suggestions;
        private readonly IUserRepository _users;
        private readonly INotificationService _notifications;
        private readonly ILogger<MappingVersionService> _logger;
        private readonly bool _enforce;
        private readonly bool _allowSelfApproval;

        public MappingVersionService(
            IMappingVersionRepository versions,
            IDataSourceRepository dataSources,
            ISchemaFieldMappingRepository mappings,
            ITableScopeRepository tableScopes,
            IColumnSuggestionRepository suggestions,
            IUserRepository users,
            INotificationService notifications,
            IConfiguration configuration,
            ILogger<MappingVersionService> logger)
        {
            _versions = versions;
            _dataSources = dataSources;
            _mappings = mappings;
            _tableScopes = tableScopes;
            _suggestions = suggestions;
            _users = users;
            _notifications = notifications;
            _logger = logger;
            _enforce = configuration.GetValue<bool?>("MappingApproval:Enforce") ?? true;
            // Do aankhon ka niyam hamesha laagu: jisne version submit kiya wo approve nahi karega.
            // (Pehle "MappingApproval:AllowSelfApproval" se band ho sakta tha; ab wo setting nahi padhi jaati.)
            _allowSelfApproval = false;
        }

        public bool IsApprovalRequired(DataSourceDbType dbType) =>
            _enforce && dbType != DataSourceDbType.Internal;

        // ------------------------------------------------------------------ reads

        public async Task<MappingApprovalStatus> GetStatusAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default)
        {
            var ds = await GetDataSourceAsync(organizationId, dataSourceId, cancellationToken);

            var approved = await _versions.GetByStatusAsync(organizationId, dataSourceId, MappingVersionStatus.Approved, cancellationToken);
            var pending = await _versions.GetByStatusAsync(organizationId, dataSourceId, MappingVersionStatus.PendingApproval, cancellationToken);

            var (live, _) = await BuildLiveSnapshotAsync(organizationId, dataSourceId, cancellationToken);
            var liveHash = MappingSnapshotBuilder.ComputeHash(live);

            var hasUnsubmitted = approved == null
                ? live.Mappings.Count > 0
                : !string.Equals(approved.SnapshotHash, liveHash, StringComparison.Ordinal);

            return new MappingApprovalStatus(
                dataSourceId,
                IsApprovalRequired(ds.DbType),
                approved == null ? null : ToSummary(approved),
                pending == null ? null : ToSummary(pending),
                hasUnsubmitted,
                live.Mappings.Count);
        }

        public async Task<List<MappingVersionSummary>> ListAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default)
        {
            await GetDataSourceAsync(organizationId, dataSourceId, cancellationToken);

            var rows = await _versions.ListAsync(organizationId, dataSourceId, cancellationToken);

            return rows.Select(ToSummary).ToList();
        }

        public async Task<List<PendingMappingVersionItem>> ListPendingAsync(
            Guid organizationId, Guid currentUserId, CancellationToken cancellationToken = default)
        {
            var rows = await _versions.ListPendingByOrganizationAsync(organizationId, cancellationToken);
            var names = await _users.GetUserNamesAsync(organizationId, rows.Select(v => v.SubmittedByUserId), cancellationToken);

            return rows.Select(v => new PendingMappingVersionItem(
                ToSummary(v),
                v.DataSource?.SourceName ?? "(unknown source)",
                v.DataSource?.DbType ?? DataSourceDbType.Internal,
                names.GetValueOrDefault(v.SubmittedByUserId),
                _allowSelfApproval || v.SubmittedByUserId != currentUserId)).ToList();
        }

        public async Task<MappingVersionDetail?> GetAsync(
            Guid organizationId, Guid versionId, CancellationToken cancellationToken = default)
        {
            var version = await _versions.GetByIdAsync(organizationId, versionId, tracking: false, cancellationToken);
            if (version == null) return null;

            var snapshot = MappingSnapshotBuilder.Deserialize(version.SnapshotJson);
            var changes = JsonSerializer.Deserialize<MappingChangeSummary>(version.ChangeSummaryJson, ReadOptions)
                          ?? new MappingChangeSummary(false, new(), new(), new());
            var warnings = JsonSerializer.Deserialize<List<string>>(version.WarningsJson) ?? new List<string>();

            var (live, _) = await BuildLiveSnapshotAsync(organizationId, version.DataSourceId, cancellationToken);
            var liveChanged = !string.Equals(
                version.SnapshotHash, MappingSnapshotBuilder.ComputeHash(live), StringComparison.Ordinal);

            return new MappingVersionDetail(ToSummary(version), changes, warnings, liveChanged, snapshot);
        }

        public async Task<ApprovedMappingSet?> GetApprovedMappingsAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default)
        {
            var version = await _versions.GetByStatusAsync(organizationId, dataSourceId, MappingVersionStatus.Approved, cancellationToken);
            if (version == null) return null;

            var snapshot = MappingSnapshotBuilder.Deserialize(version.SnapshotJson);

            // The snapshot must still be what the DPO approved. If the row was edited by hand
            // in the database, refuse to run erasure on it.
            if (!string.Equals(MappingSnapshotBuilder.ComputeHash(snapshot), version.SnapshotHash, StringComparison.Ordinal))
            {
                _logger.LogError("Mapping version {VersionId} of data source {DataSourceId} failed its integrity check.",
                    version.Id, dataSourceId);
                throw new InvalidOperationException(
                    $"Approved mapping version v{version.VersionNumber} failed its integrity check. Submit and approve the mappings again.");
            }

            return new ApprovedMappingSet(
                version.Id,
                version.VersionNumber,
                MappingSnapshotBuilder.ToMappings(snapshot, organizationId, dataSourceId));
        }

        // ------------------------------------------------------------------ submit / withdraw

        public async Task<SubmitMappingVersionResult> SubmitAsync(
            Guid organizationId, Guid dataSourceId, Guid userId, string? note, CancellationToken cancellationToken = default)
        {
            var ds = await GetDataSourceAsync(organizationId, dataSourceId, cancellationToken);
            if (ds.DbType == DataSourceDbType.Internal)
                throw new InvalidOperationException("The built-in data source does not use mapping versions.");

            var pending = await _versions.GetByStatusAsync(organizationId, dataSourceId, MappingVersionStatus.PendingApproval, cancellationToken);
            if (pending != null)
                throw new InvalidOperationException(
                    $"Version v{pending.VersionNumber} is already waiting for approval. Withdraw it first to submit a new one.");

            var (snapshot, scopes) = await BuildLiveSnapshotAsync(organizationId, dataSourceId, cancellationToken);
            var (errors, warnings) = await ValidateAsync(organizationId, dataSourceId, snapshot, scopes, cancellationToken);
            if (errors.Count > 0)
                return new SubmitMappingVersionResult(false, null, errors, warnings);

            var hash = MappingSnapshotBuilder.ComputeHash(snapshot);

            var approved = await _versions.GetByStatusAsync(organizationId, dataSourceId, MappingVersionStatus.Approved, cancellationToken);
            if (approved != null && string.Equals(approved.SnapshotHash, hash, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"The mappings have not changed since approved version v{approved.VersionNumber}.");

            var previousSnapshot = approved == null ? null : MappingSnapshotBuilder.Deserialize(approved.SnapshotJson);
            var changes = MappingSnapshotBuilder.Diff(previousSnapshot, snapshot);

            var lastNumber = await _versions.GetLastVersionNumberAsync(dataSourceId, cancellationToken);

            var version = new MappingVersion
            {
                OrganizationId = organizationId,
                DataSourceId = dataSourceId,
                VersionNumber = lastNumber + 1,
                Status = MappingVersionStatus.PendingApproval,
                SnapshotJson = MappingSnapshotBuilder.Serialize(snapshot),
                SnapshotHash = hash,
                MappingCount = snapshot.Mappings.Count,
                TableCount = snapshot.Tables.Count,
                ExemptCount = snapshot.Mappings.Count(m => m.IsExemptFromErasure),
                SensitiveCount = snapshot.Mappings.Count(m => m.Classification == DataClassification.Sensitive),
                ChangeSummaryJson = JsonSerializer.Serialize(changes),
                WarningsJson = JsonSerializer.Serialize(warnings),
                SubmittedByUserId = userId,
                SubmittedAtUtc = DateTime.UtcNow,
                SubmitNote = Clean(note, 500)
            };

            _versions.Add(version);
            try
            {
                await _versions.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // Two people submitted at the same moment: the unique index lets only one through.
                throw new InvalidOperationException(
                    "Another version was submitted for this data source at the same time. Reload and check its status.");
            }

            await NotifyApproversAsync(version, ds.SourceName, userId, cancellationToken);

            return new SubmitMappingVersionResult(true, ToSummary(version), errors, warnings);
        }

        public async Task<MappingVersionSummary?> WithdrawAsync(
            Guid organizationId, Guid versionId, Guid userId, CancellationToken cancellationToken = default)
        {
            var version = await FindAsync(organizationId, versionId, cancellationToken);
            if (version == null) return null;

            if (version.Status != MappingVersionStatus.PendingApproval)
                throw new InvalidOperationException("Only a version that is waiting for approval can be withdrawn.");

            version.Status = MappingVersionStatus.Withdrawn;
            version.DecidedByUserId = userId;
            version.DecidedAtUtc = DateTime.UtcNow;
            await _versions.SaveChangesAsync(cancellationToken);
            await ClearAlertsAsync(version, cancellationToken);
            return ToSummary(version);
        }

        // ------------------------------------------------------------------ DPO decision

        public async Task<MappingVersionSummary?> ApproveAsync(
            Guid organizationId, Guid versionId, Guid approverUserId, string? note, CancellationToken cancellationToken = default)
        {
            var version = await FindAsync(organizationId, versionId, cancellationToken);
            if (version == null) return null;

            if (version.Status != MappingVersionStatus.PendingApproval)
                throw new InvalidOperationException("Only a version that is waiting for approval can be approved.");

            if (!_allowSelfApproval && version.SubmittedByUserId == approverUserId)
                throw new InvalidOperationException(
                    "The person who submitted a mapping version cannot approve it. Ask the DPO or another approver.");

            // The DPO approves exactly what is stored, so make sure what is stored is still what was submitted.
            var snapshot = MappingSnapshotBuilder.Deserialize(version.SnapshotJson);
            if (!string.Equals(MappingSnapshotBuilder.ComputeHash(snapshot), version.SnapshotHash, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "This version failed its integrity check and cannot be approved. Withdraw it and submit again.");

            var ds = await GetDataSourceAsync(organizationId, version.DataSourceId, cancellationToken);
            if (ds.DbType == DataSourceDbType.Internal)
                throw new InvalidOperationException("The built-in data source does not use mapping versions.");

            var now = DateTime.UtcNow;

            await using var tx = await _versions.BeginTransactionAsync(cancellationToken);

            // Retire the old approved version first: only one version per source may be Approved.
            var previous = await _versions.GetAllByStatusForUpdateAsync(
                organizationId, version.DataSourceId, MappingVersionStatus.Approved, cancellationToken);
            foreach (var old in previous)
            {
                old.Status = MappingVersionStatus.Superseded;
                old.SupersededAtUtc = now;
            }
            if (previous.Count > 0)
                await _versions.SaveChangesAsync(cancellationToken);

            version.Status = MappingVersionStatus.Approved;
            version.DecidedByUserId = approverUserId;
            version.DecidedAtUtc = now;
            version.DecisionNote = Clean(note, 500);
            await _versions.SaveChangesAsync(cancellationToken);

            await tx.CommitAsync(cancellationToken);
            await ClearAlertsAsync(version, cancellationToken);
            return ToSummary(version);
        }

        public async Task<MappingVersionSummary?> RejectAsync(
            Guid organizationId, Guid versionId, Guid approverUserId, string? reason, CancellationToken cancellationToken = default)
        {
            var version = await FindAsync(organizationId, versionId, cancellationToken);
            if (version == null) return null;

            if (version.Status != MappingVersionStatus.PendingApproval)
                throw new InvalidOperationException("Only a version that is waiting for approval can be rejected.");

            var cleaned = Clean(reason, 500);
            if (cleaned == null)
                throw new ArgumentException("A reason is required when rejecting a mapping version.");

            version.Status = MappingVersionStatus.Rejected;
            version.DecidedByUserId = approverUserId;
            version.DecidedAtUtc = DateTime.UtcNow;
            version.DecisionNote = cleaned;
            await _versions.SaveChangesAsync(cancellationToken);
            await ClearAlertsAsync(version, cancellationToken);
            return ToSummary(version);
        }

        // ------------------------------------------------------------------ helpers

        private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };

        private const string NotificationEntityType = "MappingVersion";

        /// <summary>
        /// Tells every approver that a version waits for them. The version is already saved, so a problem here
        /// (mail server down, no approver found) is logged and never turns a good submit into an error.
        /// </summary>
        private async Task NotifyApproversAsync(
            MappingVersion version, string dataSourceName, Guid submitterUserId, CancellationToken cancellationToken)
        {
            try
            {
                var names = await _users.GetUserNamesAsync(
                    version.OrganizationId, new[] { submitterUserId }, cancellationToken);
                var submitter = names.GetValueOrDefault(submitterUserId) ?? "A team member";

                var message = $"{submitter} submitted mapping version v{version.VersionNumber} of '{dataSourceName}' " +
                              $"({version.MappingCount} columns in {version.TableCount} tables) for your approval.";
                if (!string.IsNullOrWhiteSpace(version.SubmitNote))
                    message += $" Note: {version.SubmitNote}";

                await _notifications.NotifyUsersWithPermissionAsync(
                    version.OrganizationId,
                    "Mapping.Approve",
                    // With self-approval on, the submitter may be the approver too, so they are not left out.
                    _allowSelfApproval ? null : submitterUserId,
                    new NotificationContent(
                        NotificationType.MappingApprovalRequested,
                        "Mapping approval requested",
                        message,
                        NotificationEntityType,
                        version.Id,
                        version.DataSourceId),
                    cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex,
                    "Approvers could not be notified about mapping version {VersionId}.", version.Id);
            }
        }

        /// <summary>The version is decided or withdrawn: its "waiting for approval" alerts stop showing as unread.</summary>
        private async Task ClearAlertsAsync(MappingVersion version, CancellationToken cancellationToken)
        {
            try
            {
                await _notifications.MarkRelatedAsReadAsync(
                    version.OrganizationId, NotificationEntityType, version.Id, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Alerts of mapping version {VersionId} could not be cleared.", version.Id);
            }
        }

        private async Task<DataSourceConfig> GetDataSourceAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken) =>
            await _dataSources.FindActiveAsync(dataSourceId, organizationId, tracking: false, cancellationToken)
            ?? throw new KeyNotFoundException("Data source not found.");

        private Task<MappingVersion?> FindAsync(Guid organizationId, Guid versionId, CancellationToken cancellationToken) =>
            _versions.GetByIdAsync(organizationId, versionId, tracking: true, cancellationToken);

        private async Task<(MappingSnapshot Snapshot, List<TableScope> Scopes)> BuildLiveSnapshotAsync(
            Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken)
        {
            var mappings = await _mappings.GetByDataSourceAsync(dataSourceId, organizationId, includeInactive: false, cancellationToken);
            var scopes = await _tableScopes.GetByDataSourceReadOnlyAsync(organizationId, dataSourceId, cancellationToken);

            return (MappingSnapshotBuilder.Build(mappings, scopes), scopes);
        }

        /// <summary>
        /// Errors stop the submission (the snapshot would be unsafe or incomplete to approve).
        /// Warnings go to the DPO along with the version.
        /// </summary>
        private async Task<(List<string> Errors, List<string> Warnings)> ValidateAsync(
            Guid organizationId, Guid dataSourceId, MappingSnapshot snapshot, List<TableScope> scopes,
            CancellationToken cancellationToken)
        {
            var errors = new List<string>();
            var warnings = new List<string>();

            if (snapshot.Mappings.Count == 0)
            {
                errors.Add("There are no active column mappings to submit. Accept some suggestions or add mappings first.");
                return (errors, warnings);
            }

            var scopeByTable = scopes
                .GroupBy(s => MappingSnapshotBuilder.TableKey(s.SchemaName, s.TableName))
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var table in snapshot.Tables)
            {
                var name = $"{table.SchemaName}.{table.TableName}";
                if (!scopeByTable.TryGetValue(MappingSnapshotBuilder.TableKey(table.SchemaName, table.TableName), out var scope))
                {
                    warnings.Add($"{name}: this table is not in the table inventory (mapped by hand before the inventory scan).");
                    continue;
                }

                if (scope.Decision != ScopeDecision.InScope)
                    errors.Add($"{name}: columns are mapped but the table is not marked In scope.");

                if (scope.IsMissingInLatestScan)
                    errors.Add($"{name}: the table was not found in the latest inventory scan.");

                if (!scope.LookupKeyConfirmed)
                    warnings.Add($"{name}: the lookup key has not been confirmed by a person.");

                if (scope.LookupKeyConfirmed && !string.IsNullOrWhiteSpace(scope.LookupKeyColumn))
                {
                    var wrongKey = snapshot.Mappings
                        .Where(m => MappingSnapshotBuilder.TableKey(m.SchemaName, m.TableName)
                                    == MappingSnapshotBuilder.TableKey(table.SchemaName, table.TableName)
                                    && !string.Equals(m.LookupKeyColumn, scope.LookupKeyColumn, StringComparison.OrdinalIgnoreCase))
                        .Select(m => m.ColumnName)
                        .ToList();
                    if (wrongKey.Count > 0)
                        errors.Add($"{name}: columns {string.Join(", ", wrongKey)} use a different lookup key than the table's confirmed key '{scope.LookupKeyColumn}'.");
                }
            }

            var mappedTables = snapshot.Tables
                .Select(t => MappingSnapshotBuilder.TableKey(t.SchemaName, t.TableName))
                .ToHashSet();

            foreach (var scope in scopes.Where(s => s.Decision == ScopeDecision.InScope && !s.IsMissingInLatestScan
                         && !mappedTables.Contains(MappingSnapshotBuilder.TableKey(s.SchemaName, s.TableName))))
            {
                warnings.Add($"{scope.SchemaName}.{scope.TableName}: marked In scope but no columns are mapped, so erasure will not touch it.");
            }

            var openHigh = await _suggestions.CountOpenHighConfidenceAsync(organizationId, dataSourceId, cancellationToken);
            if (openHigh > 0)
                warnings.Add($"{openHigh} high-confidence column suggestion(s) are still open and not part of this version.");

            return (errors, warnings);
        }

        private static string? Clean(string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var trimmed = value.Trim();
            return trimmed.Length > max ? trimmed[..max] : trimmed;
        }

        private static MappingVersionSummary ToSummary(MappingVersion v) => new(
            v.Id, v.DataSourceId, v.VersionNumber, v.Status,
            v.MappingCount, v.TableCount, v.ExemptCount, v.SensitiveCount,
            v.SnapshotHash, v.SubmittedByUserId, v.SubmittedAtUtc, v.SubmitNote,
            v.DecidedByUserId, v.DecidedAtUtc, v.DecisionNote);
    }
}
