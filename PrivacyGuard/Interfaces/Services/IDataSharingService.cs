using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PrivacyGuard.DTOs;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IDataSharingService
    {
        Task<(List<DataSharingRequestDetailDto> Items, int TotalCount)> GetRequestsAsync(
            Guid organizationId, string? sharingType, string? status, string? search,
            int page = 1, int pageSize = 20, CancellationToken ct = default);

        Task<DataSharingRequestDetailDto?> GetRequestByIdAsync(
            Guid organizationId, Guid requestId, CancellationToken ct = default);

        Task<DataSharingRequestDetailDto> CreateRequestAsync(
            Guid organizationId, Guid requesterUserId, CreateDataSharingRequestDto dto, CancellationToken ct = default);

        Task<(bool Success, string Message, DataSharingRequestDetailDto? Request)> RevalidatePolicyAsync(
            Guid organizationId, Guid requestId, CancellationToken ct = default);

        Task<(bool Success, string Message, DataSharingRequestDetailDto? Request)> MinimizeFieldsAsync(
            Guid organizationId, Guid requestId, Guid actorUserId, MinimizeDataSharingDto dto, CancellationToken ct = default);

        Task<(bool Success, string Message, DataSharingRequestDetailDto? Request)> ReviewRequestAsync(
            Guid organizationId, Guid requestId, Guid reviewerUserId, ReviewDataSharingDto dto, CancellationToken ct = default);

        Task<(bool Success, string Message, DisclosureRecordDto? Disclosure)> RecordDisclosureAsync(
            Guid organizationId, Guid requestId, Guid actorUserId, ExecuteDisclosureDto dto, CancellationToken ct = default);

        Task<(bool Success, string Message, DisclosureRecordDto? Disclosure)> AcknowledgeDisclosureAsync(
            Guid organizationId, Guid disclosureId, AcknowledgeDisclosureDto dto, CancellationToken ct = default);

        Task<(List<DisclosureRecordDto> Items, int TotalCount)> GetSharingRegisterAsync(
            Guid organizationId, string? sharingType, string? search,
            int page = 1, int pageSize = 20, CancellationToken ct = default);
    }
}