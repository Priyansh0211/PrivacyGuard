using PrivacyGuard.Models;
using PrivacyGuard.DTOs;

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
}
