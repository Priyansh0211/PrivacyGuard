﻿using Microsoft.AspNetCore.DataProtection;
using PrivacyGuard.Connectors;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Connectors;

namespace PrivacyGuard.Services
{
    public class DataSourceService : IDataSourceService
    {
        // Same purpose string as before, so values saved by the old code still decrypt.
        private const string ProtectorPurpose = "Kavach.DataSource.ConnectionStrings.v1";

        private readonly IDataSourceRepository _repository;
        private readonly IDataProtector _protector;
        private readonly ISourceConnectorFactory _connectors;
        private readonly ConnectorNetworkGuard _networkGuard;
        private readonly IProviderCredentialRepository _webhookKeys;
        private readonly ILogger<DataSourceService> _logger;

        public DataSourceService(
            IDataSourceRepository repository,
            IDataProtectionProvider dataProtectionProvider,
            ISourceConnectorFactory connectors,
            ConnectorNetworkGuard networkGuard,
            IProviderCredentialRepository webhookKeys,
            ILogger<DataSourceService> logger)
        {
            _repository = repository;
            _webhookKeys = webhookKeys;
            _protector = dataProtectionProvider.CreateProtector(ProtectorPurpose);
            _connectors = connectors;
            _networkGuard = networkGuard;
            _logger = logger;
        }

        public async Task<List<DataSourceResponse>> GetAllAsync(
            Guid organizationId,
            Guid? orgUnitId = null,
            CancellationToken cancellationToken = default)
        {
            var items = await _repository.GetAllByOrganizationAsync(
                organizationId, orgUnitId, cancellationToken);

            return items.Select(MapToResponse).ToList();
        }

        public async Task<DataSourceResponse?> GetByIdAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var item = await _repository.GetByIdAsync(id, organizationId, cancellationToken);
            return item == null ? null : MapToResponse(item);
        }

        public async Task<DataSourceResponse> CreateAsync(
            Guid organizationId,
            CreateDataSourceRequest request,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(request.SourceName))
                throw new ArgumentException("SourceName is required.");

            if (!Enum.IsDefined(request.DbType))
                throw new ArgumentException("Unknown database type.");

            var existing = await _repository.GetByNameAsync(
                request.SourceName.Trim(), organizationId, cancellationToken);

            if (existing != null)
                throw new InvalidOperationException("A data source with this name already exists.");

            var entity = new DataSourceConfig
            {
                OrganizationId = organizationId,
                OrgUnitId = request.OrgUnitId,
                SourceName = request.SourceName.Trim(),
                DbType = request.DbType,
                ConnectionMode = NormalizeMode(request.ConnectionMode, request.DbType),
                IsActive = true
            };

            if (request.DbType == DataSourceDbType.Internal)
            {
                entity.LastHealthStatus = "Healthy";
                entity.LastCheckedAtUtc = DateTime.UtcNow;
            }
            else if (entity.ConnectionMode == ConnectorModes.ApiBridge)
            {
                // No host and no logins: Kavach never connects to the database. People arrive through the webhook key;
                // erasure and DSAR requests go out to ApiBridgeEndpointUrl.
                entity.ApiBridgeEndpointUrl = await ValidateEndpointAsync(request.ApiBridgeEndpointUrl, cancellationToken);
                entity.LastHealthStatus = "WaitingForData";
            }
            else
            {
                var connector = _connectors.Get(request.DbType);

                var input = new ConnectionInput(
                    request.Host, request.Port, request.DatabaseName, request.TrustServerCertificate,
                    request.Discovery, request.Execution, RemoveExecution: false,
                    request.DiscoveryConnectionString, request.ExecutionConnectionString);

                await ApplyConnectionAsync(entity, connector, input, cancellationToken);
                entity.LastHealthStatus = "PendingCheck";
            }

            var created = await _repository.CreateAsync(entity, cancellationToken);
            return MapToResponse(created);
        }

        public async Task<DataSourceResponse?> UpdateAsync(
            Guid id,
            Guid organizationId,
            UpdateDataSourceRequest request,
            CancellationToken cancellationToken = default)
        {
            var entity = await _repository.GetByIdAsync(id, organizationId, cancellationToken);
            if (entity == null)
                return null;

            if (string.IsNullOrWhiteSpace(request.SourceName))
                throw new ArgumentException("SourceName is required.");

            var duplicate = await _repository.GetByNameAsync(
                request.SourceName.Trim(), organizationId, cancellationToken);

            if (duplicate != null && duplicate.Id != id)
                throw new InvalidOperationException("A data source with this name already exists.");

            entity.OrgUnitId = request.OrgUnitId;
            entity.SourceName = request.SourceName.Trim();
            if (!string.IsNullOrWhiteSpace(request.ConnectionMode)
                && !string.Equals(NormalizeMode(request.ConnectionMode, entity.DbType), entity.ConnectionMode, StringComparison.Ordinal))
                throw new ArgumentException("The connection mode of a data source cannot be changed. Create a new source for the other mode.");

            if (entity.ConnectionMode == ConnectorModes.ApiBridge && request.ApiBridgeEndpointUrl != null)
                entity.ApiBridgeEndpointUrl = await ValidateEndpointAsync(request.ApiBridgeEndpointUrl, cancellationToken);

            if (entity.DbType != DataSourceDbType.Internal && entity.ConnectionMode == ConnectorModes.DirectTls)
            {
                var connector = _connectors.Get(entity.DbType);

                var input = new ConnectionInput(
                    request.Host, request.Port, request.DatabaseName, request.TrustServerCertificate,
                    request.Discovery, request.Execution, request.RemoveExecution,
                    request.DiscoveryConnectionString, request.ExecutionConnectionString);

                var targetChanged = await ApplyConnectionAsync(entity, connector, input, cancellationToken);
                if (targetChanged)
                {
                    // Old test results no longer describe this target.
                    entity.LastHealthStatus = "PendingCheck";
                    entity.LastCheckedAtUtc = null;
                    entity.ServerVersion = null;
                    entity.DiscoveryLoginCanWrite = null;
                }
            }

            entity.UpdatedAtUtc = DateTime.UtcNow;
            var updated = await _repository.UpdateAsync(entity, cancellationToken);
            return MapToResponse(updated);
        }

        public async Task<bool> DeleteAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            return await _repository.DeleteAsync(id, organizationId, cancellationToken);
        }

        public async Task<ConnectionHealthResult> TestConnectionAsync(
            Guid id,
            Guid organizationId,
            CancellationToken cancellationToken = default)
        {
            var entity = await _repository.GetByIdAsync(id, organizationId, cancellationToken);
            if (entity == null)
                throw new KeyNotFoundException("Data source not found.");

            var now = DateTime.UtcNow;

            if (entity.DbType == DataSourceDbType.Internal)
            {
                entity.LastHealthStatus = "Healthy";
                entity.LastCheckedAtUtc = now;
                await _repository.UpdateAsync(entity, cancellationToken);

                return new ConnectionHealthResult(
                    entity.Id, true, "Healthy", "Internal Kavach data source is active.", now);
            }

            if (entity.ConnectionMode == ConnectorModes.ApiBridge)
                return await CheckApiBridgeAsync(entity, now, cancellationToken);

            if (entity.ConnectionMode != ConnectorModes.DirectTls)
            {
                return new ConnectionHealthResult(
                    entity.Id, false, "Unsupported", $"Connection mode '{entity.ConnectionMode}' is not available yet.", now);
            }

            var protectedDiscovery = entity.EncryptedDiscoveryConnStr ?? entity.EncryptedExecutionConnStr;
            if (string.IsNullOrWhiteSpace(protectedDiscovery))
            {
                entity.LastHealthStatus = "Unconfigured";
                entity.LastCheckedAtUtc = now;
                await _repository.UpdateAsync(entity, cancellationToken);

                return new ConnectionHealthResult(
                    entity.Id, false, "Unconfigured", "No login is saved for this source.", now);
            }

            var connector = _connectors.Get(entity.DbType);

            SourceTestResult discoveryResult;
            try
            {
                var connStr = Unprotect(protectedDiscovery);
                connector.Validate(connStr);
                await _networkGuard.EnsureAllowedAsync(connector.Parse(connStr).Host, cancellationToken);
                discoveryResult = await connector.TestAsync(connStr, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                var message = ex is ArgumentException or InvalidOperationException
                    ? ex.Message
                    : connector.DescribeFailure(ex);

                // Full exception goes to the server log only, never to the API response.
                _logger.LogWarning(ex, "Connection test failed for data source {DataSourceId}", entity.Id);

                entity.LastHealthStatus = "Unreachable";
                entity.LastCheckedAtUtc = now;
                await _repository.UpdateAsync(entity, cancellationToken);

                return new ConnectionHealthResult(entity.Id, false, "Unreachable", message, now);
            }

            // Optional second test: the write login, if one is saved.
            bool? executionHealthy = null;
            string? executionMessage = null;
            if (!string.IsNullOrWhiteSpace(entity.EncryptedDiscoveryConnStr)
                && !string.IsNullOrWhiteSpace(entity.EncryptedExecutionConnStr))
            {
                try
                {
                    var execConnStr = Unprotect(entity.EncryptedExecutionConnStr);
                    connector.Validate(execConnStr);
                    await connector.TestAsync(execConnStr, cancellationToken);
                    executionHealthy = true;
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    _logger.LogWarning(ex, "Execution login test failed for data source {DataSourceId}", entity.Id);
                    executionHealthy = false;
                    executionMessage = "Write login: " + (ex is ArgumentException or InvalidOperationException
                        ? ex.Message
                        : connector.DescribeFailure(ex));
                }
            }

            entity.LastHealthStatus = "Healthy";
            entity.LastCheckedAtUtc = now;
            entity.ServerVersion = discoveryResult.ServerVersion;
            entity.DiscoveryLoginCanWrite = discoveryResult.LoginCanWrite;
            await _repository.UpdateAsync(entity, cancellationToken);

            var warnings = new List<string>();
            if (discoveryResult.LoginCanWrite == true)
                warnings.Add("The discovery login can change data. Ask the DBA for a read-only login.");
            if (entity.TrustServerCertificate)
                warnings.Add("The server certificate is not being verified.");
            if (executionMessage != null)
                warnings.Add(executionMessage);

            return new ConnectionHealthResult(
                entity.Id,
                true,
                "Healthy",
                $"Connected over TLS to {discoveryResult.ServerVersion}.",
                now,
                discoveryResult.ServerVersion,
                discoveryResult.LoginCanWrite,
                executionHealthy,
                warnings.Count == 0 ? null : string.Join(" ", warnings));
        }

        // ------------------------------------------------------------------------------------

        private sealed record ConnectionInput(
            string? Host,
            int? Port,
            string? DatabaseName,
            bool? TrustServerCertificate,
            SourceCredentialRequest? Discovery,
            SourceCredentialRequest? Execution,
            bool RemoveExecution,
            string? LegacyDiscoveryConnectionString,
            string? LegacyExecutionConnectionString);

        private sealed record Credential(string Username, string Password);

        /// <summary>
        /// Works out the target and both logins from the request plus whatever is already saved,
        /// builds TLS-only connection strings, checks the host, encrypts them, and fills the
        /// non-secret display fields. Returns true when host, port or database changed.
        /// </summary>
        private async Task<bool> ApplyConnectionAsync(
            DataSourceConfig entity,
            ISourceConnector connector,
            ConnectionInput input,
            CancellationToken cancellationToken)
        {
            var savedDiscovery = TryParseSaved(connector, entity.EncryptedDiscoveryConnStr);
            var savedExecution = TryParseSaved(connector, entity.EncryptedExecutionConnStr);

            // Older clients may still send a full connection string; read it into parts.
            var legacyDiscovery = ParseLegacy(connector, input.LegacyDiscoveryConnectionString);
            var legacyExecution = ParseLegacy(connector, input.LegacyExecutionConnectionString);

            var host = FirstNonBlank(input.Host, legacyDiscovery?.Host, legacyExecution?.Host, entity.Host, savedDiscovery?.Host, savedExecution?.Host);
            var database = FirstNonBlank(input.DatabaseName, legacyDiscovery?.DatabaseName, legacyExecution?.DatabaseName, entity.DatabaseName, savedDiscovery?.DatabaseName, savedExecution?.DatabaseName);
            var port = input.Port ?? legacyDiscovery?.Port ?? legacyExecution?.Port ?? entity.Port ?? savedDiscovery?.Port ?? connector.DefaultPort;
            var trust = input.TrustServerCertificate ?? legacyDiscovery?.TrustServerCertificate ?? entity.TrustServerCertificate;

            if (string.IsNullOrWhiteSpace(host))
                throw new ArgumentException("Host is required.");
            if (string.IsNullOrWhiteSpace(database))
                throw new ArgumentException("Database name is required.");
            if (port is < 1 or > 65535)
                throw new ArgumentException("Port must be between 1 and 65535.");
            if (host.Length > 255 || database.Length > 128)
                throw new ArgumentException("Host or database name is too long.");

            host = host.Trim();
            database = database.Trim();

            await _networkGuard.EnsureAllowedAsync(host, cancellationToken);

            // Old records may only have a write login saved; it then also serves for discovery
            // until the admin adds a separate read-only login.
            var discovery = ResolveCredential("discovery", input.Discovery, legacyDiscovery, savedDiscovery ?? savedExecution, required: true)!;
            var execution = input.RemoveExecution
                ? null
                : ResolveCredential("write", input.Execution, legacyExecution, savedExecution, required: false);

            var targetChanged =
                !string.Equals(entity.Host, host, StringComparison.OrdinalIgnoreCase)
                || entity.Port != port
                || !string.Equals(entity.DatabaseName, database, StringComparison.OrdinalIgnoreCase);

            entity.Host = host;
            entity.Port = port;
            entity.DatabaseName = database;
            entity.TrustServerCertificate = trust;

            entity.EncryptedDiscoveryConnStr = BuildAndProtect(connector, host, port, database, trust, discovery);
            entity.DiscoveryUsername = discovery.Username;

            if (execution == null)
            {
                entity.EncryptedExecutionConnStr = null;
                entity.ExecutionUsername = null;
            }
            else
            {
                entity.EncryptedExecutionConnStr = BuildAndProtect(connector, host, port, database, trust, execution);
                entity.ExecutionUsername = execution.Username;
            }

            return targetChanged;
        }

        private static Credential? ResolveCredential(
            string label,
            SourceCredentialRequest? requested,
            ConnectionDetails? legacy,
            ConnectionDetails? saved,
            bool required)
        {
            string? username;
            string? password;

            if (requested != null && !string.IsNullOrWhiteSpace(requested.Username))
            {
                username = requested.Username.Trim();
                password = string.IsNullOrEmpty(requested.Password) ? null : requested.Password;

                // A blank password means "keep the saved one", but only for the same username.
                if (password == null && saved != null
                    && string.Equals(saved.Username, username, StringComparison.Ordinal))
                {
                    password = saved.Password;
                }
            }
            else if (legacy != null)
            {
                username = legacy.Username;
                password = legacy.Password;
            }
            else if (saved != null)
            {
                username = saved.Username;
                password = saved.Password;
            }
            else
            {
                if (required)
                    throw new ArgumentException($"The {label} username and password are required.");
                return null;
            }

            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
                throw new ArgumentException($"The {label} username and password are required.");
            if (username.Length > 128 || password.Length > 256)
                throw new ArgumentException($"The {label} username or password is too long.");

            return new Credential(username, password);
        }

        private string BuildAndProtect(
            ISourceConnector connector, string host, int port, string database, bool trust, Credential credential)
        {
            var connStr = connector.BuildConnectionString(
                new ConnectionDetails(host, port, database, credential.Username, credential.Password, trust));
            connector.Validate(connStr);
            return _protector.Protect(connStr);
        }

        private ConnectionDetails? TryParseSaved(ISourceConnector connector, string? protectedValue)
        {
            if (string.IsNullOrWhiteSpace(protectedValue))
                return null;
            try
            {
                return connector.Parse(_protector.Unprotect(protectedValue));
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                // Key ring changed (e.g. keys were not persisted). The user must re-enter the password.
                return null;
            }
        }

        private static ConnectionDetails? ParseLegacy(ISourceConnector connector, string? connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                return null;
            connector.Validate(connectionString);
            return connector.Parse(connectionString);
        }

        private string Unprotect(string protectedValue)
        {
            try
            {
                return _protector.Unprotect(protectedValue);
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                throw new InvalidOperationException(
                    "The saved login can no longer be decrypted (encryption keys changed). Edit the source and enter the password again.");
            }
        }

        // ------------------------------------------------------------------ Step 8: many databases on one server

        private const int MaxBulkDatabases = 50;

        /// <summary>One server and one login, resolved from the request or from a source that is already added.</summary>
        private sealed record ServerTarget(ISourceConnector Connector, string Host, int Port, bool Trust,
            string Username, string Password, SourceCredentialRequest? SavedExecution);

        public async Task<DiscoverDatabasesResponse> DiscoverDatabasesAsync(
            Guid organizationId, DiscoverDatabasesRequest request, CancellationToken cancellationToken = default)
        {
            var server = await ResolveServerAsync(organizationId, request.DbType, request.Host, request.Port,
                request.TrustServerCertificate, request.Discovery, request.FromDataSourceId, cancellationToken);
            var connector = server.Connector;

            var connStr = connector.BuildConnectionString(new ConnectionDetails(
                server.Host, server.Port, connector.ServerDefaultDatabase, server.Username, server.Password, server.Trust));
            connector.Validate(connStr);

            List<string> names;
            try
            {
                names = await connector.ListDatabasesAsync(connStr, cancellationToken);
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or TimeoutException)
            {
                throw new InvalidOperationException(connector.DescribeFailure(ex));
            }

            // Mark the databases that already have a data source on this same server.
            var existing = (await _repository.GetAllByOrganizationAsync(organizationId, null, cancellationToken))
                .Where(d => d.DbType == request.DbType
                            && d.ConnectionMode == ConnectorModes.DirectTls
                            && string.Equals(d.Host, server.Host, StringComparison.OrdinalIgnoreCase)
                            && (d.Port ?? connector.DefaultPort) == server.Port)
                .ToList();

            var list = names.Select(n =>
            {
                var hit = existing.FirstOrDefault(d => string.Equals(d.DatabaseName, n, StringComparison.OrdinalIgnoreCase));
                return new DiscoveredDatabase(n, hit?.Id, hit?.SourceName);
            }).ToList();

            return new DiscoverDatabasesResponse(request.DbType, server.Host, server.Port, list);
        }

        public async Task<BulkCreateDataSourcesResponse> CreateBulkAsync(
            Guid organizationId, BulkCreateDataSourcesRequest request, CancellationToken cancellationToken = default)
        {
            var items = (request.Databases ?? new List<BulkDatabaseItem>())
                .Where(i => !string.IsNullOrWhiteSpace(i.DatabaseName))
                .GroupBy(i => i.DatabaseName.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
            if (items.Count == 0)
                throw new ArgumentException("Choose at least one database.");
            if (items.Count > MaxBulkDatabases)
                throw new ArgumentException($"At most {MaxBulkDatabases} databases at once.");

            var server = await ResolveServerAsync(organizationId, request.DbType, request.Host, request.Port,
                request.TrustServerCertificate, request.Discovery, request.FromDataSourceId, cancellationToken);
            var execution = request.Execution ?? server.SavedExecution;

            var results = new List<BulkCreateItemResult>();
            foreach (var item in items)
            {
                var database = item.DatabaseName.Trim();
                var name = string.IsNullOrWhiteSpace(item.SourceName) ? $"{database} ({server.Host})" : item.SourceName.Trim();
                if (name.Length > 120) name = name[..120];

                try
                {
                    var created = await CreateAsync(organizationId, new CreateDataSourceRequest(
                        item.OrgUnitId ?? request.OrgUnitId, name, request.DbType, ConnectorModes.DirectTls,
                        server.Host, server.Port, database, server.Trust,
                        new SourceCredentialRequest(server.Username, server.Password), execution), cancellationToken);
                    results.Add(new BulkCreateItemResult(database, true, created.Id, created.SourceName, null));
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    results.Add(new BulkCreateItemResult(database, false, null, name, ex.Message));
                }
            }

            return new BulkCreateDataSourcesResponse(results.Count(r => r.Success), results.Count(r => !r.Success), results);
        }

        private async Task<ServerTarget> ResolveServerAsync(Guid organizationId, DataSourceDbType dbType, string? host, int? port,
            bool trust, SourceCredentialRequest? login, Guid? fromDataSourceId, CancellationToken cancellationToken)
        {
            if (dbType == DataSourceDbType.Internal || !Enum.IsDefined(dbType))
                throw new ArgumentException("Choose SQL Server, MySQL or PostgreSQL.");
            var connector = _connectors.Get(dbType);

            ServerTarget target;
            if (fromDataSourceId.HasValue)
            {
                var source = await _repository.GetByIdAsync(fromDataSourceId.Value, organizationId, cancellationToken)
                    ?? throw new KeyNotFoundException("Data source not found.");
                if (source.DbType != dbType || source.ConnectionMode != ConnectorModes.DirectTls)
                    throw new ArgumentException("That data source is not a Direct DB source of this database type.");

                var saved = TryParseSaved(connector, source.EncryptedDiscoveryConnStr ?? source.EncryptedExecutionConnStr)
                    ?? throw new InvalidOperationException("The saved login of that source can no longer be read. Edit it and enter the password again.");
                var savedWrite = TryParseSaved(connector, source.EncryptedExecutionConnStr);

                target = new ServerTarget(connector, saved.Host, saved.Port, source.TrustServerCertificate,
                    saved.Username, saved.Password,
                    savedWrite == null ? null : new SourceCredentialRequest(savedWrite.Username, savedWrite.Password));
            }
            else
            {
                if (string.IsNullOrWhiteSpace(host)) throw new ArgumentException("Host is required.");
                var p = port ?? connector.DefaultPort;
                if (p is < 1 or > 65535) throw new ArgumentException("Port must be between 1 and 65535.");
                if (string.IsNullOrWhiteSpace(login?.Username) || string.IsNullOrEmpty(login.Password))
                    throw new ArgumentException("The read login (user name and password) is required.");
                target = new ServerTarget(connector, host.Trim(), p, trust, login.Username.Trim(), login.Password, null);
            }

            await _networkGuard.EnsureAllowedAsync(target.Host, cancellationToken);
            return target;
        }

        /// <summary>
        /// An ApiBridge source has nothing to log in to. It is healthy when it has an active, unexpired webhook key.
        /// </summary>
        private async Task<ConnectionHealthResult> CheckApiBridgeAsync(DataSourceConfig entity, DateTime now, CancellationToken cancellationToken)
        {
            var keys = await _webhookKeys.ListByDataSourceAsync(entity.Id, entity.OrganizationId, cancellationToken);
            var active = keys.Where(k => k.IsActive && (k.ExpiresAtUtc == null || k.ExpiresAtUtc > now)).ToList();
            var lastBatch = active.Max(k => k.LastUsedAtUtc);

            var outboundReady = !string.IsNullOrWhiteSpace(entity.ApiBridgeEndpointUrl) && !string.IsNullOrWhiteSpace(entity.EncryptedApiBridgeSecret);
            var healthy = active.Count > 0;
            var status = !healthy ? "Unconfigured" : lastBatch == null ? "WaitingForData" : "Healthy";
            var message = !healthy
                ? "API Bridge: no active webhook key. Create one under Import people > Webhook keys and give it to the source system."
                : lastBatch == null
                    ? "API Bridge: webhook key is active. No batch has arrived yet."
                    : $"API Bridge: webhook key is active. Last batch received {lastBatch.Value:yyyy-MM-dd HH:mm} UTC.";
            string? warning = outboundReady
                ? null
                : "Erasure and DSAR cannot be sent yet: set the endpoint address and create the signing secret.";

            entity.LastHealthStatus = status;
            entity.LastCheckedAtUtc = now;
            await _repository.UpdateAsync(entity, cancellationToken);

            return new ConnectionHealthResult(entity.Id, healthy, status, message, now, Warning: warning);
        }

        /// <summary>HTTPS only (plain HTTP only when private targets are allowed, i.e. local testing), and a public host.</summary>
        private async Task<string?> ValidateEndpointAsync(string? url, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            url = url.Trim();
            if (url.Length > 500 || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && _networkGuard.AllowsPrivateTargets)))
                throw new ArgumentException("The API Bridge endpoint must be a full https:// address.");
            if (!string.IsNullOrEmpty(uri.UserInfo))
                throw new ArgumentException("Do not put a user name or password in the endpoint address.");

            await _networkGuard.EnsureAllowedAsync(uri.Host, cancellationToken);
            return uri.ToString();
        }

        private static string NormalizeMode(string? requested, DataSourceDbType dbType)
        {
            if (dbType == DataSourceDbType.Internal)
                return ConnectorModes.DirectTls;

            var mode = string.IsNullOrWhiteSpace(requested) ? ConnectorModes.DirectTls : requested.Trim();

            var supported = ConnectorModes.Supported.FirstOrDefault(m => m.Equals(mode, StringComparison.OrdinalIgnoreCase));
            if (supported != null)
                return supported;

            if (ConnectorModes.Reserved.Any(m => m.Equals(mode, StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException($"Connection mode '{mode}' is not available yet. Use Direct DB for now.");

            throw new ArgumentException($"Unknown connection mode '{mode}'.");
        }

        private static string? FirstNonBlank(params string?[] values) =>
            values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

        private static DataSourceResponse MapToResponse(DataSourceConfig item)
        {
            return new DataSourceResponse(
                item.Id,
                item.OrganizationId,
                item.OrgUnitId,
                item.SourceName,
                item.DbType,
                item.ConnectionMode,
                !string.IsNullOrWhiteSpace(item.EncryptedDiscoveryConnStr),
                !string.IsNullOrWhiteSpace(item.EncryptedExecutionConnStr),
                item.LastHealthStatus,
                item.LastCheckedAtUtc,
                item.CreatedAtUtc,
                item.Host,
                item.Port,
                item.DatabaseName,
                item.DiscoveryUsername,
                item.ExecutionUsername,
                item.TrustServerCertificate,
                item.ServerVersion,
                item.DiscoveryLoginCanWrite,
                item.LastInventoryScanAtUtc,
                item.ApiBridgeEndpointUrl,
                !string.IsNullOrWhiteSpace(item.EncryptedApiBridgeSecret));
        }
    }
}
