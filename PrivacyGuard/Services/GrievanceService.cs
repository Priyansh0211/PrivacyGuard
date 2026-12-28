using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PrivacyGuard.Services
{
    public class GrievanceService : IGrievanceService
    {
        private readonly IGrievanceRepository _grievanceRepo;
        public GrievanceService(IGrievanceRepository grievanceRepo) { _grievanceRepo = grievanceRepo; }

        public async Task<string> CreateGrievanceAsync(Guid userId, Guid orgId, CreateGrievanceDto dto)
        {
            var newGrievance = new Grievance
            {
                OrganizationId = orgId,
                DataPrincipalId = userId,
                // Assume PrivacyHelper is a utility you made to generate IDs
                ReferenceId = $"GRV-{DateTime.UtcNow:yyyyMMdd}-{new Random().Next(1000, 9999)}",
                Subject = dto.Subject,
                Description = dto.Description,
                Category = dto.Category,
                Status = "Open",
                Severity = "Medium"
            };
            await _grievanceRepo.CreateGrievanceAsync(newGrievance);
            return newGrievance.ReferenceId;
        }

        public async Task<List<GrievanceDetailDto>> GetAllGrievancesAsync(Guid orgId, BranchScope scope)
        {
            var grievances = await _grievanceRepo.GetAllGrievancesAsync(orgId, scope);
            return MapToDtoList(grievances);
        }

        public async Task<PagedResult<GrievanceDetailDto>> GetGrievancesPageAsync(Guid orgId, string? search, string? status, string? severity, int? page, int? pageSize, BranchScope scope)
        {
            var (p, s) = Paging.Normalize(page, pageSize, defaultPageSize: 10);
            var (rows, total) = await _grievanceRepo.GetGrievancesPageAsync(orgId, search, status, severity, p, s, scope);
            return new PagedResult<GrievanceDetailDto> { Items = MapToDtoList(rows), TotalCount = total, Page = p, PageSize = s };
        }

        // Same buckets as the screens: "Open" exactly, "...progress...", "resolved/closed", "escalat...".
        public async Task<GrievanceStatsDto> GetStatsAsync(Guid orgId, BranchScope scope)
        {
            var byStatus = await _grievanceRepo.GetStatusCountsAsync(orgId, scope);
            var stats = new GrievanceStatsDto { ByStatus = byStatus, Total = byStatus.Values.Sum() };
            foreach (var (status, count) in byStatus)
            {
                var s = (status ?? string.Empty).Trim().ToLowerInvariant();
                if (s == "open") stats.Open += count;
                if (s.Contains("progress")) stats.InProgress += count;
                if (s.Contains("resolved") || s.Contains("closed")) stats.Resolved += count;
                if (s.Contains("escalat")) stats.Escalated += count;
            }
            return stats;
        }

        public async Task<List<GrievanceDetailDto>> GetMyGrievancesAsync(Guid userId, Guid orgId)
        {
            var grievances = await _grievanceRepo.GetMyGrievancesAsync(userId, orgId);
            return MapToDtoList(grievances);
        }

        public async Task<GrievanceDetailDto?> GetGrievanceDetailsAsync(Guid id, Guid userId ,Guid orgId, bool isAdmin)
        {
            var grievance = await _grievanceRepo.GetGrievanceByIdAsync(id, orgId);
            if (grievance == null) return null;

            if(!isAdmin && grievance.DataPrincipalId != userId)
            {
                return null;
            }

            var filteredMessages = grievance.Messages.AsEnumerable();
            if (!isAdmin) filteredMessages = filteredMessages.Where(m => m.IsInternal == false);

            return new GrievanceDetailDto
            {
                Id = grievance.Id,
                ReferenceId = grievance.ReferenceId,
                Subject = grievance.Subject,
                Category = grievance.Category,
                Severity = grievance.Severity,
                Status = grievance.Status,
                RaisedByReferenceId = grievance.DataPrincipal?.ReferenceId ?? "Unknown",
                CreatedAt = grievance.CreatedAt,
                Messages = filteredMessages.Select(m => new GrievanceMessageDto
                {
                    MessageText = m.MessageText,
                    IsInternal = m.IsInternal,
                    SenderType = m.SenderDataPrincipalId != null
             ? "User"
             : (m.SenderId != null ? "Support" : "System"),
                    CreatedAt = m.CreatedAt
                }).OrderBy(m => m.CreatedAt).ToList()
            };
        }

        public async Task<bool> AssignTicketAsync(Guid id, Guid orgId, Guid adminId)
        {
            var grievance = await _grievanceRepo.GetGrievanceByIdAsync(id, orgId);
            if (grievance == null) return false;

            grievance.AssignedToId = adminId;
            grievance.Status = "In Progress";
            grievance.UpdatedAt = DateTime.UtcNow;
            await _grievanceRepo.UpdateGrievanceAsync(grievance);
            return true;
        }

       
        public async Task<bool> ResolveGrievanceAsync(Guid id, Guid orgId, Guid adminId)
        {
            var grievance = await _grievanceRepo.GetGrievanceByIdAsync(id, orgId);
            if (grievance == null) return false;

            // Optional check: Sirf wahi resolve kare jisko assign hui hai
            if (grievance.AssignedToId != adminId) throw new Exception("You are not assigned to this ticket.");

            grievance.Status = "Resolved";
            grievance.UpdatedAt = DateTime.UtcNow;
            await _grievanceRepo.UpdateGrievanceAsync(grievance);
            return true;
        }

        public async Task<bool> AddReplyAsync(Guid grievanceId, Guid senderId, bool isDataPrincipal, Guid orgId, AddGrievanceMessageDto dto, bool isAdmin)
        {
            var grievance = await _grievanceRepo.GetGrievanceByIdAsync(grievanceId, orgId);
            if (grievance == null) return false;

            if (!isAdmin && grievance.DataPrincipalId != senderId)
                return false;

            var newMessage = new GrievanceMessage
            {
                GrievanceId = grievanceId,
                SenderId = isDataPrincipal ? null : senderId,
                SenderDataPrincipalId = isDataPrincipal ? senderId : null,
                MessageText = dto.MessageText,
                IsInternal = isAdmin ? dto.IsInternal : false,
                CreatedAt = DateTime.UtcNow
            };
            await _grievanceRepo.AddMessageAsync(newMessage);
            return true;
        }

        private List<GrievanceDetailDto> MapToDtoList(List<Grievance> grievances)
        {
            return grievances.Select(g => new GrievanceDetailDto
            {
                Id = g.Id,
                ReferenceId = g.ReferenceId,
                Subject = g.Subject,
                Category = g.Category,
                Severity = g.Severity,
                Status = g.Status,
                RaisedByReferenceId = g.DataPrincipal?.ReferenceId ?? "Unknown",
                CreatedAt = g.CreatedAt
            }).ToList();
        }
    }
}