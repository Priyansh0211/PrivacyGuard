using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
{
    /// <summary>Where a source lives and how to log in. Built from the Add data source form.</summary>
    public sealed record ConnectionDetails(
        string Host,
        int Port,
        string DatabaseName,
        string Username,
        string Password,
        bool TrustServerCertificate);

    /// <summary>Result of a successful connection test.</summary>
    public sealed record SourceTestResult(
        string ServerVersion,
        bool? LoginCanWrite);

    /// <summary>One column read from the source's metadata (no row data).</summary>
    public sealed record SourceColumn(
        string SchemaName,
        string TableName,
        string ColumnName,
        string DataType,
        bool IsNullable);

    /// <summary>A table or view with an approximate row count from the engine's statistics (never COUNT(*)).</summary>
    public sealed record SourceTable(
        string SchemaName,
        string TableName,
        string ObjectType,
        long? ApproxRowCount);

    /// <summary>One column pair of a foreign key: Schema.Table.Column references RefSchema.RefTable.RefColumn.</summary>
    public sealed record SourceForeignKey(
        string SchemaName,
        string TableName,
        string ColumnName,
        string RefSchemaName,
        string RefTableName,
        string RefColumnName);

    /// <summary>A source's connector plus its decrypted, validated read-only connection string. Never log or return it.</summary>
    public sealed record ResolvedSourceConnection(
        ISourceConnector Connector,
        string ConnectionString);
}
