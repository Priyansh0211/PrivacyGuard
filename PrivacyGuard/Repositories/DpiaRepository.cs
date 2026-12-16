using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Models;

namespace PrivacyGuard.Repositories
{
    public class DpiaRepository : IDpiaRepository
    {
        private readonly ApplicationDbContext _context;

        public DpiaRepository(ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<List<DpiaListDto>> GetAllDpiaAsync(Guid orgId)
        {
            return await _context.DpiaRecords
                .Where(d => d.OrganizationId == orgId)
                .OrderByDescending(d => d.CreatedAt)
                .Select(d => new DpiaListDto
                {
                    Id = d.Id,
                    ReferenceId = d.ReferenceId,
                    Title = d.Title,
                    PurposesCount = d.PurposesCount,
                    ResidualRisk = d.ResidualRisk,
                    Status = d.Status
                })
                .ToListAsync();
        }

        public async Task<DpiaRecord?> GetDpiaByIdAsync(Guid id, Guid orgId)
        {
            return await _context.DpiaRecords
                .FirstOrDefaultAsync(d => d.Id == id && d.OrganizationId == orgId);
        }

        public async Task<DpiaRecord> CreateDpiaAsync(CreateDpiaDto dto, string createdByUserId, Guid orgId)
        {
            int count = await _context.DpiaRecords.Where(d => d.OrganizationId == orgId).CountAsync() + 1;
            string newReference = $"DPI-{DateTime.UtcNow.Year}-{count:D6}";

            var record = new DpiaRecord
            {
                OrganizationId = orgId,
                ReferenceId = newReference,
                Title = dto.Title,
                PurposesCount = dto.PurposesCount,
                ResidualRisk = dto.ResidualRisk,
                AssessmentDetails = dto.AssessmentDetails,
                Status = "In Review",
                CreatedByUserId = createdByUserId,
                NextReviewDate = DateTime.UtcNow.AddYears(1)
            };

            _context.DpiaRecords.Add(record);
            await _context.SaveChangesAsync();
            return record;
        }

        public async Task<(bool IsSuccess, string ErrorMessage)> ReviewDpiaAsync(Guid id,Guid orgId,ReviewDpiaDto dto,string reviewedByUserId)
        {
            var record = await _context.DpiaRecords
                .FirstOrDefaultAsync(d => d.Id == id && d.OrganizationId == orgId);

            if (record == null)
                return (false, "DPIA record not found.");

            // 1. Maker khud apna DPIA review/approve nahi kar sakta
            if (string.Equals(record.CreatedByUserId, reviewedByUserId, StringComparison.OrdinalIgnoreCase))
                return (false, "Maker cannot review or approve their own DPIA.");

            // 2. Sirf "In Review" status par hi review allowed hai (purana DPO decision overwrite na ho)
            if (!string.Equals(record.Status, "In Review", StringComparison.OrdinalIgnoreCase))
                return (false, $"DPIA cannot be reviewed in '{record.Status}' status.");

            // 3. Action sirf "Approve" ya "SendBack" hona chahiye
            var action = dto.Action?.Trim();
            if (action != "Approve" && action != "SendBack")
                return (false, "Invalid action. Action must be 'Approve' or 'SendBack'.");

            // 4. SendBack par kam se kam 10 characters ke notes zaroori hain
            if (action == "SendBack" && (string.IsNullOrWhiteSpace(dto.ReviewNotes) || dto.ReviewNotes.Trim().Length < 10))
                return (false, "Review notes must be at least 10 characters long when sending back.");

            record.ReviewNotes = dto.ReviewNotes?.Trim();
            record.ReviewedByUserId = reviewedByUserId;
            record.ReviewedAt = DateTime.UtcNow;

            record.Status = action == "Approve" ? "Approved" : "Needs Changes";

            await _context.SaveChangesAsync();
            return (true, string.Empty);
        }

       
    }
}