using PrivacyGuard.Models;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PrivacyGuard.Interfaces.Repositories
{
    public interface IGrievanceRepository
    {
        Task<Grievance> CreateGrievanceAsync(Grievance grievance);
        Task<List<Grievance>> GetAllGrievancesAsync(Guid organizationId);
        Task<(List<Grievance> Rows, int TotalCount)> GetGrievancesPageAsync(Guid organizationId, string? search, string? status, string? severity, int page, int pageSize);
        Task<Dictionary<string, int>> GetStatusCountsAsync(Guid organizationId);
        Task<List<Grievance>> GetMyGrievancesAsync(Guid userId, Guid organizationId); // 🚨 Naya
        Task<Grievance?> GetGrievanceByIdAsync(Guid id, Guid organizationId);
        Task AddMessageAsync(GrievanceMessage message);
        Task UpdateGrievanceAsync(Grievance grievance);
    }
}