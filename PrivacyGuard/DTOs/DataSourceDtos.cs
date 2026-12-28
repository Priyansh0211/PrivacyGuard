using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
{
    /// <summary>A login for the source. On edit, a blank Password keeps the saved one (same username only).</summary>
    public record SourceCredentialRequest(
        string? Username,
        string? Password);

    /// <summary>
    /// Direct DB: send Host/Port/DatabaseName + Discovery (a read-only login). Kavach only reads the organisation's
    /// database, so there is no write login. DiscoveryConnectionString is kept only for older clients (SQL Server).
    /// </summary>
    public record CreateDataSourceRequest(
        Guid? OrgUnitId,
        string SourceName,
        DataSourceDbType DbType,
        string? ConnectionMode,
        string? Host = null,
        int? Port = null,
        string? DatabaseName = null,
        bool TrustServerCertificate = false,
        SourceCredentialRequest? Discovery = null,
        string? DiscoveryConnectionString = null,
        string? ApiBridgeEndpointUrl = null);

    /// <summary>Null fields keep the saved value.</summary>
    public record UpdateDataSourceRequest(
        Guid? OrgUnitId,
        string SourceName,
        string? ConnectionMode,
        string? Host = null,
        int? Port = null,
        string? DatabaseName = null,
        bool? TrustServerCertificate = null,
        SourceCredentialRequest? Discovery = null,
        string? DiscoveryConnectionString = null,
        string? ApiBridgeEndpointUrl = null);

    public record DataSourceResponse(
        Guid Id,
        Guid OrganizationId,
        Guid? OrgUnitId,
        string SourceName,
        DataSourceDbType DbType,
        string ConnectionMode,
        bool HasDiscoveryConnection,
        string LastHealthStatus,
        DateTime? LastCheckedAtUtc,
        DateTime CreatedAtUtc,
        string? Host,
        int? Port,
        string? DatabaseName,
        string? DiscoveryUsername,
        bool TrustServerCertificate,
        string? ServerVersion,
        bool? DiscoveryLoginCanWrite,
        DateTime? LastInventoryScanAtUtc,
        string? ApiBridgeEndpointUrl = null,
        bool HasApiBridgeSecret = false);

    public record ConnectionHealthResult(
        Guid DataSourceId,
        bool IsHealthy,
        string Status,
        string Message,
        DateTime CheckedAtUtc,
        string? ServerVersion = null,
        bool? DiscoveryLoginCanWrite = null,
        string? Warning = null);

    /// <summary>
    /// Step 8: list the databases on one server. Either give the server and a login, or FromDataSourceId to reuse the
    /// server, port, certificate setting and read login of a source that is already added ("more from this server").
    /// </summary>
    public record DiscoverDatabasesRequest(
        DataSourceDbType DbType,
        string? Host = null,
        int? Port = null,
        bool TrustServerCertificate = false,
        SourceCredentialRequest? Discovery = null,
        Guid? FromDataSourceId = null);

    /// <param name="AlreadyAddedAs">Name of the data source that already points at this database, or null.</param>
    public record DiscoveredDatabase(string Name, Guid? AlreadyAddedId, string? AlreadyAddedAs);

    public record DiscoverDatabasesResponse(DataSourceDbType DbType, string Host, int Port, List<DiscoveredDatabase> Databases);

    /// <param name="SourceName">Null = "database (host)".</param>
    /// <param name="OrgUnitId">Null = the request's OrgUnitId.</param>
    public record BulkDatabaseItem(string DatabaseName, string? SourceName = null, Guid? OrgUnitId = null);

    /// <summary>
    /// Step 8: add several databases of one server at once: one Direct DB data source per database, all with the
    /// same server, logins and certificate setting. At most 50 per call.
    /// </summary>
    public record BulkCreateDataSourcesRequest(
        DataSourceDbType DbType,
        List<BulkDatabaseItem> Databases,
        string? Host = null,
        int? Port = null,
        bool TrustServerCertificate = false,
        SourceCredentialRequest? Discovery = null,
        Guid? OrgUnitId = null,
        Guid? FromDataSourceId = null);

    public record BulkCreateItemResult(string DatabaseName, bool Success, Guid? DataSourceId, string? SourceName, string? Error);

    public record BulkCreateDataSourcesResponse(int Created, int Failed, List<BulkCreateItemResult> Results);
}
