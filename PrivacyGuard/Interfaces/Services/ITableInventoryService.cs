using PrivacyGuard.Models;

namespace PrivacyGuard.Interfaces.Services
{
    public interface ITableInventoryService
    {
        /// <summary>Reads the source's tables, columns and foreign keys, classifies them and stores the result. Keeps earlier decisions.</summary>
        Task<InventoryScanResult> ScanAsync(Guid organizationId, Guid dataSourceId, CancellationToken cancellationToken = default);

        Task<TableInventoryListResponse> GetAsync(Guid organizationId, TableInventoryQuery query, CancellationToken cancellationToken = default);

        Task<TableScopeResponse?> DecideAsync(Guid organizationId, Guid tableScopeId, Guid? userId, TableScopeDecisionRequest request, CancellationToken cancellationToken = default);

        /// <summary>"Accept all suggestions": personal tables go in scope, plain non-personal tables go out of scope. Only touches Pending rows.</summary>
        Task<AcceptSuggestionsResult> AcceptSuggestionsAsync(Guid organizationId, Guid dataSourceId, Guid? userId, CancellationToken cancellationToken = default);
    }

    public record TableInventoryQuery(
        Guid? DataSourceId = null,
        TableCategory? Category = null,
        ScopeDecision? Decision = null,
        string? Search = null,
        bool IncludeMissing = false,
        bool OnlyNeedsReReview = false);

    public record TableScopeResponse(
        Guid Id,
        Guid DataSourceId,
        string DataSourceName,
        Guid? OrgUnitId,
        string SchemaName,
        string TableName,
        string ObjectType,
        long? ApproxRowCount,
        int ColumnCount,
        TableCategory SuggestedCategory,
        TableSensitivity Sensitivity,
        bool IsPossibleBackup,
        List<string> Reasons,
        List<string> PersonalColumns,
        ScopeDecision Decision,
        string? ExclusionReason,
        Guid? DecidedByUserId,
        DateTime? DecidedAtUtc,
        bool NeedsReReview,
        bool IsMissingInLatestScan,
        DateTime LastScannedAtUtc);

    public record TableInventorySummary(
        int Total,
        int DirectPersonal,
        int LinkedPersonal,
        int NonPersonal,
        int Unknown,
        int HighSensitivity,
        int PossibleBackups,
        int InScope,
        int OutOfScope,
        int Pending,
        int NeedsReReview,
        int Missing);

    public record TableInventoryListResponse(
        TableInventorySummary Summary,
        List<TableScopeResponse> Items);

    public record InventoryScanResult(
        Guid DataSourceId,
        int TablesFound,
        int NewTables,
        int MissingTables,
        int FlaggedForReReview,
        TableInventorySummary Summary,
        DateTime ScannedAtUtc);

    public record TableScopeDecisionRequest(
        ScopeDecision Decision,
        string? ExclusionReason);

    public record AcceptSuggestionsResult(
        int MarkedInScope,
        int MarkedOutOfScope,
        int LeftPending);
}
