using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;

namespace PrivacyGuard.Services
{
    public class VendorGovernanceService : IVendorGovernanceService
    {
        private readonly IVendorGovernanceRepository _repository;

        // Strict Lifecycle Transition Matrix
        private static readonly Dictionary<string, HashSet<string>> AllowedTransitions =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["Requested"] = new(StringComparer.OrdinalIgnoreCase) { "DataAssessment", "Rejected" },
                ["DataAssessment"] = new(StringComparer.OrdinalIgnoreCase) { "PrivacyQuestionnaire", "RiskAssessment", "Rejected" },
                ["PrivacyQuestionnaire"] = new(StringComparer.OrdinalIgnoreCase) { "RiskAssessment", "Rejected" },
                ["RiskAssessment"] = new(StringComparer.OrdinalIgnoreCase) { "LegalReview", "Rejected" },
                ["LegalReview"] = new(StringComparer.OrdinalIgnoreCase) { "Approved", "RiskAssessment", "Rejected" },
                ["Approved"] = new(StringComparer.OrdinalIgnoreCase) { "Active", "Suspended", "Rejected" },
                ["Active"] = new(StringComparer.OrdinalIgnoreCase) { "Suspended", "Offboarding" },
                ["Suspended"] = new(StringComparer.OrdinalIgnoreCase) { "Active", "Offboarding" },
                ["Offboarding"] = new(StringComparer.OrdinalIgnoreCase) { "Offboarded" },
                ["Offboarded"] = new(StringComparer.OrdinalIgnoreCase) { },
                ["Rejected"] = new(StringComparer.OrdinalIgnoreCase) { "Requested" }
            };

        public VendorGovernanceService(IVendorGovernanceRepository repository)
        {
            _repository = repository;
        }

        public async Task<(List<VendorSummaryDto> Items, int TotalCount)> GetVendorsAsync(
            Guid organizationId, string? search, string? lifecycleStatus, string? riskLevel,
            int page = 1, int pageSize = 20, CancellationToken ct = default)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);

            var (entities, totalCount) = await _repository.GetVendorsAsync(
                organizationId, search, lifecycleStatus, riskLevel, page, pageSize, ct);

            var items = entities.Select(v => new VendorSummaryDto
            {
                DataProcessorId = v.DataProcessorId,
                ProcessorName = v.Processor,
                Code = v.Code,
                LegalName = v.LegalName,
                Relationship = v.Relationship,
                Country = v.Country,
                DataLeavesIndia = v.DataLeavesIndia,
                LifecycleStatus = v.LifecycleStatus,
                CurrentRiskLevel = v.CurrentRiskLevel,
                LatestRiskScore = v.LatestRiskScore,
                BusinessOwnerUserId = v.BusinessOwnerUserId,
                BusinessOwnerName = v.BusinessOwner?.FullName,
                NextPeriodicReviewDateUtc = v.NextPeriodicReviewDateUtc,
                ActiveContractsCount = v.Contracts.Count(c => c.Status == "Active" || c.Status == "ExpiringSoon"),
                SubProcessorsCount = v.SubProcessors.Count(sp => sp.ApprovalStatus == "Approved"),
                UpdatedAtUtc = v.UpdatedAtUtc
            }).ToList();

            return (items, totalCount);
        }

        public async Task<VendorDetailDto?> GetVendorByIdAsync(Guid organizationId, Guid vendorId, CancellationToken ct = default)
        {
            var vendor = await _repository.GetVendorWithDetailsAsync(organizationId, vendorId, ct);
            return vendor == null ? null : MapVendorToDetailDto(vendor);
        }

        public async Task<VendorDetailDto> CreateVendorRequestAsync(
            Guid organizationId, Guid actorUserId, CreateVendorRequestDto dto, CancellationToken ct = default)
        {
            var normalizedCode = dto.Code.Trim().ToUpperInvariant();
            if (await _repository.VendorCodeExistsAsync(organizationId, normalizedCode, ct))
                throw new InvalidOperationException($"A vendor/processor with code '{normalizedCode}' already exists.");

            // 1. Validate Business Owner belongs to this Organization
            var ownerId = dto.BusinessOwnerUserId ?? actorUserId;
            if (!await _repository.UserBelongsToOrgAsync(organizationId, ownerId, ct))
                throw new InvalidOperationException("BusinessOwnerUserId does not belong to this organization.");

            // 2. Validate Connected System IDs against DataSourceConfigs / DataInventories
            var requestedSystems = dto.ConnectedSystemIds?.Distinct().ToList() ?? new List<Guid>();
            var validSystems = await _repository.FilterValidSystemIdsAsync(organizationId, requestedSystems, ct);
            if (requestedSystems.Count != validSystems.Count)
                throw new InvalidOperationException("One or more ConnectedSystemIds do not exist in this organization's Data Sources or Data Inventory.");

            var now = DateTime.UtcNow;
            var country = string.IsNullOrWhiteSpace(dto.Country) ? "IN" : dto.Country.Trim().ToUpperInvariant();

            var vendor = new DataProcessor
            {
                DataProcessorId = Guid.NewGuid(),
                OrganizationId = organizationId,
                Processor = dto.ProcessorName.Trim(),
                Code = normalizedCode,
                Relationship = string.IsNullOrWhiteSpace(dto.Relationship) ? "Processor" : dto.Relationship.Trim(),
                LegalName = string.IsNullOrWhiteSpace(dto.LegalName) ? dto.ProcessorName.Trim() : dto.LegalName.Trim(),
                Country = country,
                Location = country,
                DataLeavesIndia = dto.DataLeavesIndia || !string.Equals(country, "IN", StringComparison.OrdinalIgnoreCase),
                ServiceDescription = dto.ServiceDescription?.Trim(),
                ProcessingPurposeSummary = dto.ProcessingPurposeSummary?.Trim(),
                SharedDataCategoriesJson = JsonSerializer.Serialize(dto.SharedDataCategories ?? new List<string>()),
                ConnectedSystemsJson = JsonSerializer.Serialize(validSystems),
                PrimaryContactName = dto.PrimaryContactName?.Trim(),
                PrimaryContactEmail = dto.PrimaryContactEmail?.Trim(),
                BusinessOwnerUserId = ownerId,
                WebhookUrl = dto.WebhookUrl?.Trim(),
                IsWebhookActive = dto.IsWebhookActive,
                TimeoutSeconds = Math.Clamp(dto.TimeoutSeconds, 3, 60),
                LifecycleStatus = "Requested",
                CurrentRiskLevel = "Unassessed",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            await _repository.AddVendorAsync(vendor, ct);
            await _repository.SaveChangesAsync(ct);

            return (await GetVendorByIdAsync(organizationId, vendor.DataProcessorId, ct))!;
        }

        public async Task<VendorDetailDto?> UpdateVendorRegistryAsync(
            Guid organizationId, Guid vendorId, UpdateVendorRegistryDto dto, CancellationToken ct = default)
        {
            var vendor = await _repository.GetVendorForUpdateAsync(organizationId, vendorId, includeRelations: false, ct);
            if (vendor == null) return null;

            if (dto.BusinessOwnerUserId.HasValue &&
                !await _repository.UserBelongsToOrgAsync(organizationId, dto.BusinessOwnerUserId.Value, ct))
            {
                throw new InvalidOperationException("BusinessOwnerUserId does not belong to this organization.");
            }

            var requestedSystems = dto.ConnectedSystemIds?.Distinct().ToList() ?? new List<Guid>();
            var validSystems = await _repository.FilterValidSystemIdsAsync(organizationId, requestedSystems, ct);
            if (requestedSystems.Count != validSystems.Count)
                throw new InvalidOperationException("One or more ConnectedSystemIds do not exist in this organization's Data Sources or Data Inventory.");

            vendor.Processor = dto.ProcessorName.Trim();
            vendor.Relationship = dto.Relationship.Trim();
            vendor.LegalName = dto.LegalName.Trim();
            vendor.Country = dto.Country.Trim().ToUpperInvariant();
            vendor.Location = vendor.Country;
            vendor.DataLeavesIndia = dto.DataLeavesIndia || !string.Equals(vendor.Country, "IN", StringComparison.OrdinalIgnoreCase);
            vendor.ServiceDescription = dto.ServiceDescription?.Trim();
            vendor.ProcessingPurposeSummary = dto.ProcessingPurposeSummary?.Trim();
            vendor.SharedDataCategoriesJson = JsonSerializer.Serialize(dto.SharedDataCategories ?? new List<string>());
            vendor.ConnectedSystemsJson = JsonSerializer.Serialize(validSystems);
            vendor.PrimaryContactName = dto.PrimaryContactName?.Trim();
            vendor.PrimaryContactEmail = dto.PrimaryContactEmail?.Trim();
            vendor.BusinessOwnerUserId = dto.BusinessOwnerUserId ?? vendor.BusinessOwnerUserId;
            vendor.WebhookUrl = dto.WebhookUrl?.Trim();
            vendor.IsWebhookActive = dto.IsWebhookActive;
            vendor.TimeoutSeconds = Math.Clamp(dto.TimeoutSeconds, 3, 60);
            vendor.NextPeriodicReviewDateUtc = dto.NextPeriodicReviewDateUtc ?? vendor.NextPeriodicReviewDateUtc;
            vendor.UpdatedAtUtc = DateTime.UtcNow;

            await _repository.SaveChangesAsync(ct);
            return await GetVendorByIdAsync(organizationId, vendorId, ct);
        }

        public async Task<(bool Success, string Message, VendorDetailDto? Vendor)> TransitionLifecycleAsync(
            Guid organizationId, Guid vendorId, Guid actorUserId, TransitionVendorLifecycleDto dto, CancellationToken ct = default)
        {
            var vendor = await _repository.GetVendorForUpdateAsync(organizationId, vendorId, includeRelations: true, ct);
            if (vendor == null)
                return (false, "Vendor not found.", null);

            var requestedTarget = dto.TargetStatus?.Trim() ?? string.Empty;
            if (!AllowedTransitions.TryGetValue(vendor.LifecycleStatus, out var validTargets))
                return (false, $"Current status '{vendor.LifecycleStatus}' cannot be transitioned.", null);

            var canonicalTarget = validTargets.FirstOrDefault(t =>
                string.Equals(t, requestedTarget, StringComparison.OrdinalIgnoreCase));

            if (canonicalTarget == null)
            {
                var allowedList = validTargets.Count > 0 ? string.Join(", ", validTargets) : "None (Terminal State)";
                return (false, $"Invalid lifecycle transition from '{vendor.LifecycleStatus}' to '{requestedTarget}'. Allowed next states: {allowedList}.", null);
            }

            if (canonicalTarget == "Active")
            {
                if (!vendor.RiskAssessments.Any(r => r.Status == "Approved"))
                    return (false, "Governance Gate: At least one approved Vendor Risk Assessment is required before activation.", null);

                if (!vendor.Contracts.Any(c => c.HasDpaExecuted && (c.Status == "Active" || c.Status == "ExpiringSoon") && c.ExpiryDateUtc > DateTime.UtcNow))
                    return (false, "Governance Gate: An active executed DPA/Contract with future expiry date is required before activation.", null);

                vendor.NextPeriodicReviewDateUtc ??= DateTime.UtcNow.AddYears(1);
            }

            vendor.LifecycleStatus = canonicalTarget;
            vendor.UpdatedAtUtc = DateTime.UtcNow;
            await _repository.SaveChangesAsync(ct);

            return (true, $"Vendor lifecycle transitioned to '{canonicalTarget}'.", await GetVendorByIdAsync(organizationId, vendorId, ct));
        }

        public async Task<RiskAssessmentResponseDto> SubmitRiskAssessmentAsync(
            Guid organizationId, Guid vendorId, Guid submitterUserId, SubmitVendorRiskAssessmentDto dto, CancellationToken ct = default)
        {
            var vendor = await _repository.GetVendorForUpdateAsync(organizationId, vendorId, includeRelations: false, ct)
                ?? throw new KeyNotFoundException("Vendor not found.");

            // Validate Assigned Reviewer belongs to Organization
            if (dto.AssignedReviewerUserId.HasValue)
            {
                if (dto.AssignedReviewerUserId.Value == submitterUserId)
                    throw new InvalidOperationException("Submitter cannot assign themselves as the risk reviewer (Maker-Checker policy).");

                if (!await _repository.UserBelongsToOrgAsync(organizationId, dto.AssignedReviewerUserId.Value, ct))
                    throw new InvalidOperationException("AssignedReviewerUserId does not belong to this organization.");
            }

            int totalWeight = dto.Questionnaire.Sum(q => Math.Max(1, q.Weight));
            double weightedSum = dto.Questionnaire.Sum(q => Math.Max(1, q.Weight) * Math.Clamp(q.ItemRiskScore, 0, 100));
            int calculatedScore = (int)Math.Round(weightedSum / totalWeight);

            string riskLevel = calculatedScore switch
            {
                >= 75 => "Critical",
                >= 50 => "High",
                >= 25 => "Medium",
                _ => "Low"
            };

            if (vendor.DataLeavesIndia && riskLevel == "Low")
            {
                riskLevel = "Medium";
                calculatedScore = Math.Max(calculatedScore, 25);
            }

            var now = DateTime.UtcNow;
            var assessment = new VendorRiskAssessment
            {
                VendorRiskAssessmentId = Guid.NewGuid(),
                OrganizationId = organizationId,
                DataProcessorId = vendorId,
                AssessmentTitle = dto.AssessmentTitle.Trim(),
                QuestionnaireJson = JsonSerializer.Serialize(dto.Questionnaire),
                RiskScore = calculatedScore,
                RiskLevel = riskLevel,
                SupportingEvidenceJson = JsonSerializer.Serialize(dto.SupportingEvidence ?? new List<EvidenceItemDto>()),
                Status = "Submitted",
                SubmittedByUserId = submitterUserId,
                AssignedReviewerUserId = dto.AssignedReviewerUserId,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            await _repository.AddRiskAssessmentAsync(assessment, ct);

            if (vendor.LifecycleStatus is "Requested" or "DataAssessment" or "PrivacyQuestionnaire")
                vendor.LifecycleStatus = "RiskAssessment";

            vendor.UpdatedAtUtc = now;
            await _repository.SaveChangesAsync(ct);

            return MapAssessmentToDto(assessment);
        }

        public async Task<(bool Success, string Message, RiskAssessmentResponseDto? Assessment)> ReviewRiskAssessmentAsync(
            Guid organizationId, Guid vendorId, Guid assessmentId, Guid reviewerUserId, ReviewRiskAssessmentDto dto, CancellationToken ct = default)
        {
            var assessment = await _repository.GetRiskAssessmentAsync(organizationId, vendorId, assessmentId, ct);
            if (assessment == null)
                return (false, "Risk assessment not found.", null);

            if (assessment.SubmittedByUserId == reviewerUserId)
                return (false, "Maker-Checker Violation: Submitter cannot review/approve their own risk assessment.", null);

            if (dto.Decision is not ("Approved" or "Rejected" or "RemediationRequired"))
                return (false, "Decision must be Approved, Rejected, or RemediationRequired.", null);

            var now = DateTime.UtcNow;
            assessment.Status = dto.Decision;
            assessment.AssignedReviewerUserId = reviewerUserId;
            assessment.ReviewerComments = dto.ReviewerComments?.Trim();
            assessment.ReviewedAtUtc = now;
            assessment.UpdatedAtUtc = now;

            if (dto.Decision == "Approved" && assessment.DataProcessor != null)
            {
                assessment.DataProcessor.LatestRiskScore = assessment.RiskScore;
                assessment.DataProcessor.CurrentRiskLevel = assessment.RiskLevel;
                if (assessment.DataProcessor.LifecycleStatus == "RiskAssessment")
                    assessment.DataProcessor.LifecycleStatus = "LegalReview";
                assessment.DataProcessor.UpdatedAtUtc = now;
            }

            await _repository.SaveChangesAsync(ct);
            return (true, $"Risk assessment marked as '{dto.Decision}'.", MapAssessmentToDto(assessment));
        }

        public async Task<SubProcessorResponseDto> AddSubProcessorAsync(
            Guid organizationId, Guid parentVendorId, CreateSubProcessorDto dto, CancellationToken ct = default)
        {
            var parent = await _repository.GetVendorForUpdateAsync(organizationId, parentVendorId, includeRelations: false, ct)
                ?? throw new KeyNotFoundException("Parent vendor not found.");

            var now = DateTime.UtcNow;
            var country = dto.Country.Trim().ToUpperInvariant();
            var sub = new SubProcessor
            {
                SubProcessorId = Guid.NewGuid(),
                OrganizationId = organizationId,
                ParentDataProcessorId = parent.DataProcessorId,
                Name = dto.Name.Trim(),
                LegalName = string.IsNullOrWhiteSpace(dto.LegalName) ? dto.Name.Trim() : dto.LegalName.Trim(),
                Country = country,
                DataLeavesIndia = dto.DataLeavesIndia || !string.Equals(country, "IN", StringComparison.OrdinalIgnoreCase),
                ServiceProvided = dto.ServiceProvided.Trim(),
                DataAccessDetails = dto.DataAccessDetails.Trim(),
                ApprovalStatus = "PendingApproval",
                ReviewHistoryJson = JsonSerializer.Serialize(new[]
                {
                    new { ReviewedAtUtc = now, Action = "Registered", Notes = "Sub-processor added to register." }
                }),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            await _repository.AddSubProcessorAsync(sub, ct);
            await _repository.SaveChangesAsync(ct);
            return MapSubProcessorToDto(sub);
        }

        public async Task<(bool Success, string Message, SubProcessorResponseDto? SubProcessor)> ReviewSubProcessorAsync(
            Guid organizationId, Guid parentVendorId, Guid subProcessorId, Guid reviewerUserId, ReviewSubProcessorDto dto, CancellationToken ct = default)
        {
            var sub = await _repository.GetSubProcessorAsync(organizationId, parentVendorId, subProcessorId, ct);
            if (sub == null)
                return (false, "Sub-processor not found.", null);

            if (dto.ApprovalStatus is not ("Approved" or "Rejected" or "Revoked"))
                return (false, "ApprovalStatus must be Approved, Rejected, or Revoked.", null);

            var now = DateTime.UtcNow;
            var history = new List<object>();
            if (!string.IsNullOrWhiteSpace(sub.ReviewHistoryJson))
            {
                try
                {
                    var existing = JsonSerializer.Deserialize<List<object>>(sub.ReviewHistoryJson);
                    if (existing != null) history.AddRange(existing);
                }
                catch { }
            }

            history.Add(new
            {
                ReviewedAtUtc = now,
                ReviewerUserId = reviewerUserId,
                Action = dto.ApprovalStatus,
                Notes = dto.ReviewNote ?? string.Empty
            });

            sub.ApprovalStatus = dto.ApprovalStatus;
            sub.LastReviewedAtUtc = now;
            sub.ReviewHistoryJson = JsonSerializer.Serialize(history);
            sub.UpdatedAtUtc = now;

            await _repository.SaveChangesAsync(ct);
            return (true, $"Sub-processor status updated to '{dto.ApprovalStatus}'.", MapSubProcessorToDto(sub));
        }

        public async Task<VendorContractResponseDto> AddContractAsync(
            Guid organizationId, Guid vendorId, CreateVendorContractDto dto, CancellationToken ct = default)
        {
            if (dto.ExpiryDateUtc <= dto.EffectiveDateUtc)
                throw new ArgumentException("ExpiryDateUtc must be after EffectiveDateUtc.");

            var vendor = await _repository.GetVendorForUpdateAsync(organizationId, vendorId, includeRelations: false, ct)
                ?? throw new KeyNotFoundException("Vendor not found.");

            var now = DateTime.UtcNow;
            var daysLeft = (int)(dto.ExpiryDateUtc - now).TotalDays;
            var status = daysLeft <= 0
                ? "Expired"
                : (daysLeft <= dto.RenewalNoticeDays ? "ExpiringSoon" : "Active");

            var contract = new VendorContract
            {
                VendorContractId = Guid.NewGuid(),
                OrganizationId = organizationId,
                DataProcessorId = vendorId,
                ContractNumber = dto.ContractNumber.Trim(),
                Title = dto.Title.Trim(),
                ContractType = dto.ContractType.Trim(),
                HasDpaExecuted = dto.HasDpaExecuted,
                EffectiveDateUtc = dto.EffectiveDateUtc,
                ExpiryDateUtc = dto.ExpiryDateUtc,
                AutoRenew = dto.AutoRenew,
                RenewalNoticeDays = Math.Clamp(dto.RenewalNoticeDays, 1, 365),
                ObligationsJson = JsonSerializer.Serialize(dto.Obligations ?? new List<string>()),
                DocumentReferenceUrl = dto.DocumentReferenceUrl?.Trim(),
                Status = status,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            await _repository.AddContractAsync(contract, ct);

            if (dto.HasDpaExecuted && status is "Active" or "ExpiringSoon" && vendor.LifecycleStatus == "LegalReview")
            {
                vendor.LifecycleStatus = "Approved";
                vendor.UpdatedAtUtc = now;
            }

            await _repository.SaveChangesAsync(ct);
            return MapContractToDto(contract);
        }

        public async Task<int> ProcessContractRenewalAlertsAsync(CancellationToken ct = default)
        {
            var (contractAlerts, _) = await RunScheduledGovernanceChecksAsync(ct);
            return contractAlerts;
        }

        public async Task<(int ContractAlerts, int OverdueReviewAlerts)> RunScheduledGovernanceChecksAsync(CancellationToken ct = default)
        {
            var now = DateTime.UtcNow;
            int contractAlerts = 0;
            int overdueReviewAlerts = 0;

            // 1. Contract Renewal & Expiry Alerts
            var candidates = await _repository.GetActiveOrExpiringContractsAsync(ct);
            foreach (var contract in candidates)
            {
                if (contract.ExpiryDateUtc <= now)
                {
                    contract.Status = "Expired";
                    contract.UpdatedAtUtc = now;
                    continue;
                }

                var alertThreshold = contract.ExpiryDateUtc.AddDays(-contract.RenewalNoticeDays);
                if (now >= alertThreshold)
                {
                    contract.Status = "ExpiringSoon";

                    if (contract.LastRenewalAlertSentAtUtc == null || contract.LastRenewalAlertSentAtUtc < now.AddDays(-7))
                    {
                        var recipientId = contract.DataProcessor?.BusinessOwnerUserId;
                        if (recipientId.HasValue)
                        {
                            _repository.AddNotification(new Notification
                            {
                                Id = Guid.NewGuid(),
                                OrganizationId = contract.OrganizationId,
                                RecipientUserId = recipientId.Value,
                                Title = $"Vendor Contract Expiring Soon: {contract.ContractNumber}",
                                Message = $"{contract.ContractType} '{contract.Title}' for vendor '{contract.DataProcessor?.Processor}' expires on {contract.ExpiryDateUtc:yyyy-MM-dd}.",
                                RelatedEntityType = "VendorContract",
                                RelatedEntityId = contract.VendorContractId,
                                IsRead = false,
                                CreatedAtUtc = now
                            });
                            contractAlerts++;
                        }

                        contract.LastRenewalAlertSentAtUtc = now;
                    }

                    contract.UpdatedAtUtc = now;
                }
            }

            // 2. Overdue Periodic Reviews Check & Reminder Notifications
            var overdueReviews = await _repository.GetOverdueScheduledReviewsAsync(now, ct);
            foreach (var review in overdueReviews)
            {
                bool newlyOverdue = review.Status != "Overdue";
                review.Status = "Overdue";
                review.UpdatedAtUtc = now;

                if (newlyOverdue)
                {
                    var recipientId = review.ReviewerUserId ?? review.DataProcessor?.BusinessOwnerUserId;
                    if (recipientId.HasValue)
                    {
                        _repository.AddNotification(new Notification
                        {
                            Id = Guid.NewGuid(),
                            OrganizationId = review.OrganizationId,
                            RecipientUserId = recipientId.Value,
                            Title = $"Overdue Vendor Periodic Review: {review.DataProcessor?.Processor}",
                            Message = $"The {review.ReviewType} review for vendor '{review.DataProcessor?.Processor}' was due on {review.ScheduledDateUtc:yyyy-MM-dd} and is now Overdue.",
                            RelatedEntityType = "VendorReview",
                            RelatedEntityId = review.VendorReviewId,
                            IsRead = false,
                            CreatedAtUtc = now
                        });
                        overdueReviewAlerts++;
                    }
                }
            }

            if (candidates.Count > 0 || overdueReviews.Count > 0)
                await _repository.SaveChangesAsync(ct);

            return (contractAlerts, overdueReviewAlerts);
        }

        public async Task<VendorReviewResponseDto> ScheduleReviewAsync(
            Guid organizationId, Guid vendorId, ScheduleVendorReviewDto dto, CancellationToken ct = default)
        {
            var vendor = await _repository.GetVendorForUpdateAsync(organizationId, vendorId, includeRelations: false, ct)
                ?? throw new KeyNotFoundException("Vendor not found.");

            if (dto.ReviewerUserId.HasValue &&
                !await _repository.UserBelongsToOrgAsync(organizationId, dto.ReviewerUserId.Value, ct))
            {
                throw new InvalidOperationException("ReviewerUserId does not belong to this organization.");
            }

            var now = DateTime.UtcNow;
            var review = new VendorReview
            {
                VendorReviewId = Guid.NewGuid(),
                OrganizationId = organizationId,
                DataProcessorId = vendorId,
                ReviewType = dto.ReviewType.Trim(),
                ScheduledDateUtc = dto.ScheduledDateUtc,
                ReviewerUserId = dto.ReviewerUserId,
                Status = "Scheduled",
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            await _repository.AddReviewAsync(review, ct);
            vendor.NextPeriodicReviewDateUtc = dto.ScheduledDateUtc;
            vendor.UpdatedAtUtc = now;

            await _repository.SaveChangesAsync(ct);
            return MapReviewToDto(review);
        }

        public async Task<(bool Success, string Message, VendorReviewResponseDto? Review)> CompleteReviewAsync(
            Guid organizationId, Guid vendorId, Guid reviewId, Guid reviewerUserId, CompleteVendorReviewDto dto, CancellationToken ct = default)
        {
            var review = await _repository.GetReviewAsync(organizationId, vendorId, reviewId, ct);
            if (review == null)
                return (false, "Periodic review not found.", null);

            if (dto.Outcome is not ("Pass" or "PassWithObservations" or "ActionRequired" or "Fail"))
                return (false, "Outcome must be Pass, PassWithObservations, ActionRequired, or Fail.", null);

            var now = DateTime.UtcNow;
            review.Status = "Completed";
            review.Outcome = dto.Outcome;
            review.ReviewerUserId = reviewerUserId;
            review.CompletedDateUtc = now;
            review.TrackedIssuesJson = JsonSerializer.Serialize(dto.TrackedIssues ?? new List<string>());
            review.SummaryNotes = dto.SummaryNotes?.Trim();
            review.UpdatedAtUtc = now;

            if (review.DataProcessor != null)
            {
                if (dto.Outcome == "Fail")
                    review.DataProcessor.LifecycleStatus = "Suspended";

                review.DataProcessor.NextPeriodicReviewDateUtc = dto.NextScheduledReviewDateUtc ?? now.AddYears(1);
                review.DataProcessor.UpdatedAtUtc = now;
            }

            await _repository.SaveChangesAsync(ct);
            return (true, "Periodic vendor review completed.", MapReviewToDto(review));
        }

        public async Task<(bool Success, string Message, VendorOffboardingResponseDto? Offboarding)> InitiateOffboardingAsync(
            Guid organizationId, Guid vendorId, Guid initiatedByUserId, InitiateVendorOffboardingDto dto, CancellationToken ct = default)
        {
            var vendor = await _repository.GetVendorForUpdateAsync(organizationId, vendorId, includeRelations: false, ct);
            if (vendor == null)
                return (false, "Vendor not found.", null);

            if (vendor.LifecycleStatus == "Offboarded")
                return (false, "Vendor is already offboarded.", null);

            var now = DateTime.UtcNow;
            var offboarding = new VendorOffboarding
            {
                VendorOffboardingId = Guid.NewGuid(),
                OrganizationId = organizationId,
                DataProcessorId = vendorId,
                Reason = dto.Reason.Trim(),
                InitiatedByUserId = initiatedByUserId,
                Status = "Initiated",
                DataDispositionAction = string.IsNullOrWhiteSpace(dto.DataDispositionAction) ? "Deleted" : dto.DataDispositionAction.Trim(),
                CreatedAtUtc = now
            };

            await _repository.AddOffboardingAsync(offboarding, ct);
            vendor.LifecycleStatus = "Offboarding";
            vendor.UpdatedAtUtc = now;

            await _repository.SaveChangesAsync(ct);
            return (true, "Vendor offboarding initiated.", MapOffboardingToDto(offboarding));
        }

        public async Task<(bool Success, string Message, VendorOffboardingResponseDto? Offboarding)> CompleteOffboardingAsync(
            Guid organizationId, Guid vendorId, Guid offboardingId, Guid verifiedByUserId, CompleteVendorOffboardingDto dto, CancellationToken ct = default)
        {
            return await FinalizeOffboardingCoreAsync(
                organizationId, vendorId, offboardingId, verifiedByUserId,
                dto.ApiKeysAndWebhooksRevoked, dto.SystemAccessClosed,
                dto.DeletionEvidenceUrl, dto.DeletionCertificateSha256,
                dto.ClosureNotes, ct);
        }

        public async Task<(bool Success, string Message, VendorOffboardingResponseDto? Offboarding)> CompleteOffboardingWithFileAsync(
            Guid organizationId, Guid vendorId, Guid offboardingId, Guid verifiedByUserId,
            bool apiKeysAndWebhooksRevoked, bool systemAccessClosed, Stream? certificateStream,
            string? certificateFileName, string? closureNotes, CancellationToken ct = default)
        {
            string? computedFileHash = null;
            string? evidenceRef = null;

            if (certificateStream != null)
            {
                using var sha = SHA256.Create();
                var hashBytes = await sha.ComputeHashAsync(certificateStream, ct);
                computedFileHash = Convert.ToHexString(hashBytes).ToLowerInvariant();
                evidenceRef = $"uploaded://{offboardingId:N}/{Path.GetFileName(certificateFileName ?? "deletion-certificate.pdf")}";
            }

            return await FinalizeOffboardingCoreAsync(
                organizationId, vendorId, offboardingId, verifiedByUserId,
                apiKeysAndWebhooksRevoked, systemAccessClosed,
                evidenceRef, computedFileHash, closureNotes, ct);
        }

        private async Task<(bool Success, string Message, VendorOffboardingResponseDto? Offboarding)> FinalizeOffboardingCoreAsync(
            Guid organizationId, Guid vendorId, Guid offboardingId, Guid verifiedByUserId,
            bool apiKeysAndWebhooksRevoked, bool systemAccessClosed,
            string? deletionEvidenceUrl, string? deletionCertificateSha256,
            string? closureNotes, CancellationToken ct)
        {
            var offboarding = await _repository.GetOffboardingAsync(organizationId, vendorId, offboardingId, ct);
            if (offboarding == null)
                return (false, "Offboarding record not found.", null);

            if (!apiKeysAndWebhooksRevoked || !systemAccessClosed)
                return (false, "Both API/webhook revocation and system access closure must be confirmed.", null);

            if (offboarding.DataDispositionAction != "NotApplicable" && string.IsNullOrWhiteSpace(deletionEvidenceUrl))
                return (false, "Deletion certificate file or DeletionEvidenceUrl is required.", null);

            if (offboarding.DataDispositionAction != "NotApplicable" && string.IsNullOrWhiteSpace(deletionCertificateSha256))
                return (false, "Actual SHA-256 hash of the deletion certificate file is required.", null);

            var now = DateTime.UtcNow;
            offboarding.ApiKeysAndWebhooksRevoked = true;
            offboarding.SystemAccessClosed = true;
            offboarding.AccessClosedAtUtc = now;
            offboarding.DeletionEvidenceUrl = deletionEvidenceUrl?.Trim();
            offboarding.DeletionCertificateSha256 = deletionCertificateSha256?.Trim().ToLowerInvariant();
            offboarding.DataDeletionVerifiedAtUtc = now;
            offboarding.VerifiedByUserId = verifiedByUserId;
            offboarding.ClosureNotes = closureNotes?.Trim();
            offboarding.Status = "VerifiedAndClosed";
            offboarding.CompletedAtUtc = now;

            int revokedCredentialsCount = 0;
            if (offboarding.DataProcessor != null)
            {
                offboarding.DataProcessor.IsWebhookActive = false;
                offboarding.DataProcessor.LifecycleStatus = "Offboarded";
                offboarding.DataProcessor.UpdatedAtUtc = now;

                var connectedIds = DeserializeList<Guid>(offboarding.DataProcessor.ConnectedSystemsJson);
                revokedCredentialsCount = await _repository.RevokeVendorConnectedCredentialsAsync(organizationId, connectedIds, ct);
            }

            var activeContracts = await _repository.GetVendorActiveContractsAsync(organizationId, vendorId, ct);
            foreach (var c in activeContracts)
            {
                c.Status = "Terminated";
                c.UpdatedAtUtc = now;
            }

            await _repository.SaveChangesAsync(ct);
            return (true, $"Vendor offboarding verified and closed (Revoked {revokedCredentialsCount} linked API credentials).", MapOffboardingToDto(offboarding));
        }

        private static VendorDetailDto MapVendorToDetailDto(DataProcessor v) => new()
        {
            DataProcessorId = v.DataProcessorId,
            ProcessorName = v.Processor,
            Code = v.Code,
            LegalName = v.LegalName,
            Relationship = v.Relationship,
            Location = v.Location,
            Country = v.Country,
            DataLeavesIndia = v.DataLeavesIndia,
            ServiceDescription = v.ServiceDescription,
            ProcessingPurposeSummary = v.ProcessingPurposeSummary,
            SharedDataCategories = DeserializeList<string>(v.SharedDataCategoriesJson),
            ConnectedSystemIds = DeserializeList<Guid>(v.ConnectedSystemsJson),
            PrimaryContactName = v.PrimaryContactName,
            PrimaryContactEmail = v.PrimaryContactEmail,
            BusinessOwnerUserId = v.BusinessOwnerUserId,
            BusinessOwnerName = v.BusinessOwner?.FullName,
            WebhookUrl = v.WebhookUrl,
            IsWebhookActive = v.IsWebhookActive,
            TimeoutSeconds = v.TimeoutSeconds,
            LifecycleStatus = v.LifecycleStatus,
            CurrentRiskLevel = v.CurrentRiskLevel,
            LatestRiskScore = v.LatestRiskScore,
            NextPeriodicReviewDateUtc = v.NextPeriodicReviewDateUtc,
            ActiveContractsCount = v.Contracts.Count(c => c.Status == "Active" || c.Status == "ExpiringSoon"),
            SubProcessorsCount = v.SubProcessors.Count(sp => sp.ApprovalStatus == "Approved"),
            CreatedAtUtc = v.CreatedAtUtc,
            UpdatedAtUtc = v.UpdatedAtUtc,
            RiskAssessments = v.RiskAssessments.OrderByDescending(a => a.CreatedAtUtc).Select(MapAssessmentToDto).ToList(),
            SubProcessors = v.SubProcessors.OrderByDescending(s => s.CreatedAtUtc).Select(MapSubProcessorToDto).ToList(),
            Contracts = v.Contracts.OrderByDescending(c => c.ExpiryDateUtc).Select(MapContractToDto).ToList(),
            Reviews = v.Reviews.OrderByDescending(r => r.ScheduledDateUtc).Select(MapReviewToDto).ToList(),
            Offboardings = v.Offboardings.OrderByDescending(o => o.CreatedAtUtc).Select(MapOffboardingToDto).ToList()
        };

        private static RiskAssessmentResponseDto MapAssessmentToDto(VendorRiskAssessment a) => new()
        {
            VendorRiskAssessmentId = a.VendorRiskAssessmentId,
            DataProcessorId = a.DataProcessorId,
            AssessmentTitle = a.AssessmentTitle,
            Questionnaire = DeserializeList<QuestionnaireItemDto>(a.QuestionnaireJson),
            RiskScore = a.RiskScore,
            RiskLevel = a.RiskLevel,
            SupportingEvidence = DeserializeList<EvidenceItemDto>(a.SupportingEvidenceJson),
            Status = a.Status,
            SubmittedByUserId = a.SubmittedByUserId,
            AssignedReviewerUserId = a.AssignedReviewerUserId,
            ReviewerComments = a.ReviewerComments,
            ReviewedAtUtc = a.ReviewedAtUtc,
            CreatedAtUtc = a.CreatedAtUtc
        };

        private static SubProcessorResponseDto MapSubProcessorToDto(SubProcessor s) => new()
        {
            SubProcessorId = s.SubProcessorId,
            ParentDataProcessorId = s.ParentDataProcessorId,
            Name = s.Name,
            LegalName = s.LegalName,
            Country = s.Country,
            DataLeavesIndia = s.DataLeavesIndia,
            ServiceProvided = s.ServiceProvided,
            DataAccessDetails = s.DataAccessDetails,
            ApprovalStatus = s.ApprovalStatus,
            ReviewHistoryJson = s.ReviewHistoryJson,
            LastReviewedAtUtc = s.LastReviewedAtUtc,
            CreatedAtUtc = s.CreatedAtUtc
        };

        private static VendorContractResponseDto MapContractToDto(VendorContract c) => new()
        {
            VendorContractId = c.VendorContractId,
            DataProcessorId = c.DataProcessorId,
            ContractNumber = c.ContractNumber,
            Title = c.Title,
            ContractType = c.ContractType,
            HasDpaExecuted = c.HasDpaExecuted,
            EffectiveDateUtc = c.EffectiveDateUtc,
            ExpiryDateUtc = c.ExpiryDateUtc,
            DaysUntilExpiry = Math.Max(0, (int)(c.ExpiryDateUtc - DateTime.UtcNow).TotalDays),
            AutoRenew = c.AutoRenew,
            RenewalNoticeDays = c.RenewalNoticeDays,
            Obligations = DeserializeList<string>(c.ObligationsJson),
            DocumentReferenceUrl = c.DocumentReferenceUrl,
            Status = c.Status,
            LastRenewalAlertSentAtUtc = c.LastRenewalAlertSentAtUtc
        };

        private static VendorReviewResponseDto MapReviewToDto(VendorReview r) => new()
        {
            VendorReviewId = r.VendorReviewId,
            DataProcessorId = r.DataProcessorId,
            ReviewType = r.ReviewType,
            ScheduledDateUtc = r.ScheduledDateUtc,
            CompletedDateUtc = r.CompletedDateUtc,
            ReviewerUserId = r.ReviewerUserId,
            Status = r.Status,
            Outcome = r.Outcome,
            TrackedIssues = DeserializeList<string>(r.TrackedIssuesJson),
            SummaryNotes = r.SummaryNotes
        };

        private static VendorOffboardingResponseDto MapOffboardingToDto(VendorOffboarding o) => new()
        {
            VendorOffboardingId = o.VendorOffboardingId,
            DataProcessorId = o.DataProcessorId,
            Reason = o.Reason,
            InitiatedByUserId = o.InitiatedByUserId,
            Status = o.Status,
            ApiKeysAndWebhooksRevoked = o.ApiKeysAndWebhooksRevoked,
            SystemAccessClosed = o.SystemAccessClosed,
            AccessClosedAtUtc = o.AccessClosedAtUtc,
            DataDispositionAction = o.DataDispositionAction,
            DeletionEvidenceUrl = o.DeletionEvidenceUrl,
            DeletionCertificateSha256 = o.DeletionCertificateSha256,
            DataDeletionVerifiedAtUtc = o.DataDeletionVerifiedAtUtc,
            VerifiedByUserId = o.VerifiedByUserId,
            ClosureNotes = o.ClosureNotes,
            CreatedAtUtc = o.CreatedAtUtc,
            CompletedAtUtc = o.CompletedAtUtc
        };

        private static List<T> DeserializeList<T>(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new List<T>();
            try { return JsonSerializer.Deserialize<List<T>>(json) ?? new List<T>(); }
            catch { return new List<T>(); }
        }
    }
}