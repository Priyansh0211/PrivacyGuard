using PrivacyGuard.DTOs;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PrivacyGuard.Interfaces.Services
{
    public interface IGrievanceService
    {
        Task<string> CreateGrievanceAsync(Guid userId, Guid orgId, CreateGrievanceDto dto);
        Task<List<GrievanceDetailDto>> GetAllGrievancesAsync(Guid orgId, BranchScope scope);
        Task<PagedResult<GrievanceDetailDto>> GetGrievancesPageAsync(Guid orgId, string? search, string? status, string? severity, int? page, int? pageSize, BranchScope scope);
        Task<GrievanceStatsDto> GetStatsAsync(Guid orgId, BranchScope scope);
        Task<List<GrievanceDetailDto>> GetMyGrievancesAsync(Guid userId, Guid orgId);
        Task<GrievanceDetailDto?> GetGrievanceDetailsAsync(Guid id,Guid userId , Guid orgId, bool isAdmin);
        Task<bool> AssignTicketAsync(Guid id, Guid orgId, Guid adminId);
        Task<bool> ResolveGrievanceAsync(Guid id, Guid orgId, Guid adminId);
        Task<bool> AddReplyAsync(Guid grievanceId, Guid senderId, bool isDataPrincipal, Guid orgId, AddGrievanceMessageDto dto, bool isAdmin);
    }

}