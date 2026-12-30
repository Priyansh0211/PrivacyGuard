using System;
using System.Collections.Generic;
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
    public class DataSharingService : IDataSharingService
    {
        private readonly IDataSharingRepository _repository;
        private readonly IPolicyDecisionService _policyEngine;

        public DataSharingService(IDataSharingRepository repository, IPolicyDecisionService policyEngine)
        {
            _repository = repository;
            _policyEngine = policyEngine;
        }

        public async Task<(List<DataSharingRequestDetailDto> Items, int TotalCount)> GetRequestsAsync(
            Guid organizationId, string? sharingType, string? status, string? search,
            int page = 1, int pageSize = 20, CancellationToken ct = default)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);

            var (entities, totalCount) = await _repository.GetRequestsAsync(
                organizationId, sharingType, status, search, page, pageSize, ct);

            return (entities.Select(MapToDetailDto).ToList(), totalCount);
        }

        public async Task<DataSharingRequestDetailDto?> GetRequestByIdAsync(
            Guid organizationId, Guid requestId, CancellationToken ct = default)
        {
            var entity = await _repository.GetRequestWithDetailsAsync(organizationId, requestId, ct);
            return entity == null ? null : MapToDetailDto(entity);
        }

        public async Task<DataSharingRequestDetailDto> CreateRequestAsync(
            Guid organizationId, Guid requesterUserId, CreateDataSharingRequestDto dto, CancellationToken ct = default)
        {
            var sharingType = string.Equals(dto.SharingType?.Trim(), "Internal", StringComparison.OrdinalIgnoreCase)
                ? "Internal"
                : "External";

            if (dto.RecipientDataProcessorId.HasValue)
            {
                var vendor = await _repository.GetDataProcessorAsync(organizationId, dto.RecipientDataProcessorId.Value, ct)
                    ?? throw new KeyNotFoundException("Linked recipient vendor/processor not found.");

                if (vendor.LifecycleStatus is "Offboarded" or "Suspended" or "Rejected")
                    throw new InvalidOperationException($"Cannot share data with vendor '{vendor.Processor}' because its status is '{vendor.LifecycleStatus}'.");
            }

            var cleanRequestedFields = dto.RequestedFields
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(f => f.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (cleanRequestedFields.Count == 0)
                throw new ArgumentException("At least one requested field is required.");

            var now = DateTime.UtcNow;
            var refNumber = $"SHR-{now.Year}-{RandomNumberGenerator.GetInt32(100000, 999999)}";

            var request = new DataSharingRequest
            {
                DataSharingRequestId = Guid.NewGuid(),
                OrganizationId = organizationId,
                ReferenceNumber = refNumber,
                Title = dto.Title.Trim(),
                SharingType = sharingType,
                RequestedByUserId = requesterUserId,
                SourceDepartment = dto.SourceDepartment?.Trim(),
                RecipientDataProcessorId = dto.RecipientDataProcessorId,
                RecipientName = dto.RecipientName.Trim(),
                RecipientContactEmail = dto.RecipientContactEmail?.Trim(),
                ConsentPurposeId = dto.ConsentPurposeId,
                DataPrincipalId = dto.DataPrincipalId,
                PurposeDescription = dto.PurposeDescription.Trim(),
                ProposedUse = dto.ProposedUse.Trim(),
                DataCategoriesJson = JsonSerializer.Serialize(dto.DataCategories ?? new List<string>()),
                RequestedFieldsJson = JsonSerializer.Serialize(cleanRequestedFields),
                MinimizedFieldsJson = "[]",
                RelevantSystemsJson = JsonSerializer.Serialize(dto.RelevantSystems ?? new List<string>()),
                ValidUntilUtc = dto.ValidUntilUtc,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            await ApplyPolicyValidationAsync(organizationId, request, ct);
            await _repository.AddRequestAsync(request, ct);

            var stages = new[]
            {
                new SharingApproval
                {
                    SharingApprovalId = Guid.NewGuid(),
                    OrganizationId = organizationId,
                    DataSharingRequestId = request.DataSharingRequestId,
                    ApprovalStage = "DataOwner",
                    StageOrder = 1,
                    Decision = "Pending",
                    CreatedAtUtc = now
                },
                new SharingApproval
                {
                    SharingApprovalId = Guid.NewGuid(),
                    OrganizationId = organizationId,
                    DataSharingRequestId = request.DataSharingRequestId,
                    ApprovalStage = "PrivacyLegal",
                    StageOrder = 2,
                    Decision = "Pending",
                    CreatedAtUtc = now
                },
                new SharingApproval
                {
                    SharingApprovalId = Guid.NewGuid(),
                    OrganizationId = organizationId,
                    DataSharingRequestId = request.DataSharingRequestId,
                    ApprovalStage = "AuthorizedApprover",
                    StageOrder = 3,
                    Decision = "Pending",
                    CreatedAtUtc = now
                }
            };

            await _repository.AddApprovalsAsync(stages, ct);
            await _repository.SaveChangesAsync(ct);

            return (await GetRequestByIdAsync(organizationId, request.DataSharingRequestId, ct))!;
        }

        public async Task<(bool Success, string Message, DataSharingRequestDetailDto? Request)> RevalidatePolicyAsync(
            Guid organizationId, Guid requestId, CancellationToken ct = default)
        {
            var request = await _repository.GetRequestForUpdateAsync(organizationId, requestId, includeApprovals: false, ct);
            if (request == null)
                return (false, "Data sharing request not found.", null);

            if (request.Status == "Disclosed")
                return (false, "Cannot revalidate an already disclosed request.", null);

            await ApplyPolicyValidationAsync(organizationId, request, ct);
            request.UpdatedAtUtc = DateTime.UtcNow;
            await _repository.SaveChangesAsync(ct);

            return (true, $"Policy decision updated: {request.PolicyDecision} ({request.PolicyReasonCode}).",
                await GetRequestByIdAsync(organizationId, requestId, ct));
        }

        public async Task<(bool Success, string Message, DataSharingRequestDetailDto? Request)> MinimizeFieldsAsync(
            Guid organizationId, Guid requestId, Guid actorUserId, MinimizeDataSharingDto dto, CancellationToken ct = default)
        {
            var request = await _repository.GetRequestForUpdateAsync(organizationId, requestId, includeApprovals: false, ct);
            if (request == null)
                return (false, "Data sharing request not found.", null);

            if (request.PolicyDecision == "RESTRICT")
                return (false, $"Blocked by Policy Decision Engine ({request.PolicyReasonCode}): {request.PolicyReason}", null);

            if (request.Status is "Approved" or "Disclosed" or "Rejected")
                return (false, $"Cannot modify fields while request is in '{request.Status}' status.", null);

            var requestedFields = DeserializeList<string>(request.RequestedFieldsJson);
            var requestedSet = new HashSet<string>(requestedFields, StringComparer.OrdinalIgnoreCase);

            var minimized = dto.MinimizedFields
                .Where(f => !string.IsNullOrWhiteSpace(f))
                .Select(f => f.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (minimized.Count == 0)
                return (false, "At least one minimized field must be selected.", null);

            var invalidFields = minimized.Where(f => !requestedSet.Contains(f)).ToList();
            if (invalidFields.Count > 0)
                return (false, $"Data minimisation cannot add fields not in original request: {string.Join(", ", invalidFields)}", null);

            request.MinimizedFieldsJson = JsonSerializer.Serialize(minimized);
            request.Status = "PendingApproval";
            request.CurrentApprovalStage = "DataOwner";
            request.UpdatedAtUtc = DateTime.UtcNow;

            await _repository.SaveChangesAsync(ct);
            return (true, $"Data minimisation applied ({minimized.Count} of {requestedFields.Count} fields retained). Submitted for DataOwner approval.",
                await GetRequestByIdAsync(organizationId, requestId, ct));
        }

        public async Task<(bool Success, string Message, DataSharingRequestDetailDto? Request)> ReviewRequestAsync(
            Guid organizationId, Guid requestId, Guid reviewerUserId, ReviewDataSharingDto dto, CancellationToken ct = default)
        {
            var request = await _repository.GetRequestForUpdateAsync(organizationId, requestId, includeApprovals: true, ct);
            if (request == null)
                return (false, "Data sharing request not found.", null);

            if (request.RequestedByUserId == reviewerUserId)
                return (false, "Maker-Checker Violation: Requester cannot review or approve their own data sharing request.", null);

            if (request.PolicyDecision == "RESTRICT")
                return (false, $"Blocked by Policy Decision Engine ({request.PolicyReasonCode}): {request.PolicyReason}", null);

            if (request.Status is not ("PendingApproval" or "Escalated"))
                return (false, $"Request must complete Data Minimisation and be in 'PendingApproval' or 'Escalated' state before review (current: '{request.Status}').", null);

            var decision = dto.Decision?.Trim();
            if (decision is not ("Approved" or "Rejected" or "Returned" or "Escalated"))
                return (false, "Decision must be Approved, Rejected, Returned, or Escalated.", null);

            var currentStage = request.Approvals
                .OrderBy(a => a.StageOrder)
                .FirstOrDefault(a => a.ApprovalStage == request.CurrentApprovalStage && a.Decision is "Pending" or "Escalated");

            if (currentStage == null)
                return (false, "No pending approval stage found for this request.", null);

            var now = DateTime.UtcNow;
            currentStage.ActedByUserId = reviewerUserId;
            currentStage.Decision = decision;
            currentStage.Remarks = dto.Remarks?.Trim();
            currentStage.ActedAtUtc = now;

            if (decision == "Rejected")
            {
                request.Status = "Rejected";
                request.CurrentApprovalStage = "Completed";
            }
            else if (decision == "Returned")
            {
                request.Status = "Returned";
                request.CurrentApprovalStage = "DataOwner";

                foreach (var stage in request.Approvals)
                {
                    stage.Decision = "Pending";
                    stage.ActedByUserId = null;
                    stage.ActedAtUtc = null;
                }
            }
            else if (decision == "Escalated")
            {
                if (!dto.EscalateToUserId.HasValue || dto.EscalateToUserId == Guid.Empty)
                    return (false, "EscalateToUserId is required when escalating a request.", null);

                currentStage.EscalatedToUserId = dto.EscalateToUserId;
                currentStage.AssignedApproverUserId = dto.EscalateToUserId;
                request.Status = "Escalated";
            }
            else if (decision == "Approved")
            {
                var nextStage = request.Approvals
                    .Where(a => a.StageOrder > currentStage.StageOrder && a.Decision == "Pending")
                    .OrderBy(a => a.StageOrder)
                    .FirstOrDefault();

                if (nextStage != null)
                {
                    request.Status = "PendingApproval";
                    request.CurrentApprovalStage = nextStage.ApprovalStage;
                }
                else
                {
                    request.Status = "Approved";
                    request.CurrentApprovalStage = "Completed";
                }
            }

            request.UpdatedAtUtc = now;
            await _repository.SaveChangesAsync(ct);

            return (true, $"Approval stage '{currentStage.ApprovalStage}' marked as '{decision}'.",
                await GetRequestByIdAsync(organizationId, requestId, ct));
        }

        public async Task<(bool Success, string Message, DisclosureRecordDto? Disclosure)> RecordDisclosureAsync(
            Guid organizationId, Guid requestId, Guid actorUserId, ExecuteDisclosureDto dto, CancellationToken ct = default)
        {
            var request = await _repository.GetRequestForUpdateAsync(organizationId, requestId, includeApprovals: true, ct);
            if (request == null)
                return (false, "Data sharing request not found.", null);

            if (request.Status != "Approved")
                return (false, $"Only 'Approved' requests can be disclosed (current status: '{request.Status}').", null);

            if (request.PolicyDecision == "RESTRICT")
                return (false, $"Policy Decision Engine restricted this disclosure ({request.PolicyReasonCode}).", null);

            if (request.ValidUntilUtc.HasValue && request.ValidUntilUtc.Value <= DateTime.UtcNow)
                return (false, "Approval validity window (ValidUntilUtc) has expired.", null);

            var fieldsToShare = DeserializeList<string>(request.MinimizedFieldsJson);
            if (fieldsToShare.Count == 0)
                return (false, "Minimized fields are empty; complete data minimisation before disclosure.", null);

            var now = DateTime.UtcNow;
            var disclosureRef = $"DISC-{now.Year}-{RandomNumberGenerator.GetInt32(100000, 999999)}";

            var disclosure = new DisclosureRecord
            {
                DisclosureRecordId = Guid.NewGuid(),
                OrganizationId = organizationId,
                DataSharingRequestId = request.DataSharingRequestId,
                DisclosureReference = disclosureRef,
                SharingType = request.SharingType,
                SourceDepartment = request.SourceDepartment,
                RecipientDataProcessorId = request.RecipientDataProcessorId,
                RecipientName = request.RecipientName,
                FieldsDisclosedJson = JsonSerializer.Serialize(fieldsToShare),
                EstimatedRecordCount = dto.EstimatedRecordCount,
                TransmissionChannel = dto.TransmissionChannel.Trim(),
                DisclosedByUserId = actorUserId,
                DisclosedAtUtc = now
            };

            var approvalChainSnapshot = JsonSerializer.Serialize(
                request.Approvals.OrderBy(a => a.StageOrder).Select(a => new
                {
                    a.StageOrder,
                    a.ApprovalStage,
                    a.Decision,
                    a.ActedByUserId,
                    a.ActedAtUtc,
                    a.Remarks
                }));

            var rawEvidencePayload = $"{disclosure.DisclosureRecordId}|{request.DataSharingRequestId}|{request.PolicyEvaluationId}|{approvalChainSnapshot}|{disclosure.FieldsDisclosedJson}|{now:O}";

            var evidence = new DisclosureEvidence
            {
                DisclosureEvidenceId = Guid.NewGuid(),
                OrganizationId = organizationId,
                DataSharingRequestId = request.DataSharingRequestId,
                DisclosureRecordId = disclosure.DisclosureRecordId,
                PolicyEvaluationId = request.PolicyEvaluationId,
                FinalDecision = "ApprovedAndDisclosed",
                ApprovalChainSnapshotJson = approvalChainSnapshot,
                FieldsSharedSnapshotJson = disclosure.FieldsDisclosedJson,
                DisclosedAtUtc = now,
                IsAcknowledgedByRecipient = false,
                EvidenceSha256Hash = ComputeSha256(rawEvidencePayload),
                CreatedAtUtc = now
            };

            disclosure.Evidence = evidence;
            request.Status = "Disclosed";
            request.UpdatedAtUtc = now;

            await _repository.AddDisclosureAsync(disclosure, ct);
            await _repository.AddEvidenceAsync(evidence, ct);
            await _repository.SaveChangesAsync(ct);

            return (true, "Disclosure recorded and tamper-evident audit evidence generated.", MapDisclosureToDto(disclosure));
        }

        public async Task<(bool Success, string Message, DisclosureRecordDto? Disclosure)> AcknowledgeDisclosureAsync(
    Guid organizationId, Guid disclosureId, AcknowledgeDisclosureDto dto, CancellationToken ct = default)
        {
            var disclosure = await _repository.GetDisclosureWithEvidenceForUpdateAsync(organizationId, disclosureId, ct);
            if (disclosure == null || disclosure.Evidence == null)
                return (false, "Disclosure record or evidence not found.", null);

            var now = DateTime.UtcNow;
            disclosure.Evidence.IsAcknowledgedByRecipient = true;
            disclosure.Evidence.RecipientAckReference = string.IsNullOrWhiteSpace(dto.RecipientAckReference)
                ? $"ACK-{now.Year}-{RandomNumberGenerator.GetInt32(100000, 999999)}"
                : dto.RecipientAckReference.Trim();
            disclosure.Evidence.RecipientAckNotes = dto.RecipientAckNotes?.Trim();
            disclosure.Evidence.RecipientAcknowledgedAtUtc = now;

            await _repository.SaveChangesAsync(ct);
            return (true, "Recipient acknowledgement recorded in disclosure evidence.", MapDisclosureToDto(disclosure));
        }

        public async Task<(List<DisclosureRecordDto> Items, int TotalCount)> GetSharingRegisterAsync(
            Guid organizationId, string? sharingType, string? search,
            int page = 1, int pageSize = 20, CancellationToken ct = default)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);

            var (records, totalCount) = await _repository.GetSharingRegisterAsync(
                organizationId, sharingType, search, page, pageSize, ct);

            return (records.Select(MapDisclosureToDto).ToList(), totalCount);
        }

        private async Task ApplyPolicyValidationAsync(
            Guid organizationId, DataSharingRequest request, CancellationToken ct)
        {
            if (request.DataPrincipalId.HasValue && request.DataPrincipalId.Value != Guid.Empty)
            {
                var policyResult = await _policyEngine.EvaluateAsync(organizationId, new PolicyDecisionRequestDto
                {
                    DataPrincipalId = request.DataPrincipalId.Value,
                    ConsentPurposeId = request.ConsentPurposeId,
                    Operation = "Share",
                    RequestedBySystem = $"DataSharing:{request.SharingType}",
                    RecordAuditEvidence = true
                }, ct);

                request.PolicyEvaluationId = policyResult.EvaluationId;
                request.PolicyDecision = policyResult.Decision;
                request.PolicyReasonCode = policyResult.ReasonCode;
                request.PolicyReason = policyResult.Reason;
                request.Status = policyResult.Decision == "RESTRICT" ? "Draft" : "PolicyValidated";
                return;
            }

            var purpose = await _repository.GetConsentPurposeAsync(organizationId, request.ConsentPurposeId, ct);

            if (purpose == null)
            {
                request.PolicyDecision = "RESTRICT";
                request.PolicyReasonCode = "PURPOSE_NOT_FOUND";
                request.PolicyReason = "Specified ConsentPurposeId does not exist in this organization.";
                request.Status = "Draft";
            }
            else if (!purpose.IsActive)
            {
                request.PolicyDecision = "RESTRICT";
                request.PolicyReasonCode = "PURPOSE_INACTIVE";
                request.PolicyReason = "Specified purpose is currently inactive.";
                request.Status = "Draft";
            }
            else
            {
                request.PolicyDecision = "PERMIT";
                request.PolicyReasonCode = "COHORT_PURPOSE_VERIFIED";
                request.PolicyReason = $"Active purpose '{purpose.ShortName}' (Legal Basis: {purpose.LegalBasis}) validated for cohort sharing; subject-level consent filtering required at execution.";
                request.Status = "PolicyValidated";
            }
        }

        private static DataSharingRequestDetailDto MapToDetailDto(DataSharingRequest r) => new()
        {
            DataSharingRequestId = r.DataSharingRequestId,
            ReferenceNumber = r.ReferenceNumber,
            Title = r.Title,
            SharingType = r.SharingType,
            RequestedByUserId = r.RequestedByUserId,
            RequestedByName = r.RequestedByUser?.FullName,
            SourceDepartment = r.SourceDepartment,
            RecipientDataProcessorId = r.RecipientDataProcessorId,
            RecipientName = r.RecipientName,
            RecipientContactEmail = r.RecipientContactEmail,
            ConsentPurposeId = r.ConsentPurposeId,
            DataPrincipalId = r.DataPrincipalId,
            PurposeDescription = r.PurposeDescription,
            ProposedUse = r.ProposedUse,
            DataCategories = DeserializeList<string>(r.DataCategoriesJson),
            RequestedFields = DeserializeList<string>(r.RequestedFieldsJson),
            MinimizedFields = DeserializeList<string>(r.MinimizedFieldsJson),
            RelevantSystems = DeserializeList<string>(r.RelevantSystemsJson),
            PolicyEvaluationId = r.PolicyEvaluationId,
            PolicyDecision = r.PolicyDecision,
            PolicyReasonCode = r.PolicyReasonCode,
            PolicyReason = r.PolicyReason,
            Status = r.Status,
            CurrentApprovalStage = r.CurrentApprovalStage,
            ValidUntilUtc = r.ValidUntilUtc,
            CreatedAtUtc = r.CreatedAtUtc,
            UpdatedAtUtc = r.UpdatedAtUtc,
            Approvals = r.Approvals
                .OrderBy(a => a.StageOrder)
                .Select(a => new SharingApprovalDto
                {
                    SharingApprovalId = a.SharingApprovalId,
                    ApprovalStage = a.ApprovalStage,
                    StageOrder = a.StageOrder,
                    AssignedApproverUserId = a.AssignedApproverUserId,
                    ActedByUserId = a.ActedByUserId,
                    Decision = a.Decision,
                    Remarks = a.Remarks,
                    EscalatedToUserId = a.EscalatedToUserId,
                    ActedAtUtc = a.ActedAtUtc
                })
                .ToList(),
            Disclosures = r.Disclosures
                .OrderByDescending(d => d.DisclosedAtUtc)
                .Select(MapDisclosureToDto)
                .ToList()
        };

        private static DisclosureRecordDto MapDisclosureToDto(DisclosureRecord d) => new()
        {
            DisclosureRecordId = d.DisclosureRecordId,
            DataSharingRequestId = d.DataSharingRequestId,
            DisclosureReference = d.DisclosureReference,
            SharingType = d.SharingType,
            SourceDepartment = d.SourceDepartment,
            RecipientDataProcessorId = d.RecipientDataProcessorId,
            RecipientName = d.RecipientName,
            FieldsDisclosed = DeserializeList<string>(d.FieldsDisclosedJson),
            EstimatedRecordCount = d.EstimatedRecordCount,
            TransmissionChannel = d.TransmissionChannel,
            DisclosedByUserId = d.DisclosedByUserId,
            DisclosedAtUtc = d.DisclosedAtUtc,
            Evidence = d.Evidence == null ? null : new DisclosureEvidenceDto
            {
                DisclosureEvidenceId = d.Evidence.DisclosureEvidenceId,
                PolicyEvaluationId = d.Evidence.PolicyEvaluationId,
                FinalDecision = d.Evidence.FinalDecision,
                FieldsSharedSnapshot = DeserializeList<string>(d.Evidence.FieldsSharedSnapshotJson),
                DisclosedAtUtc = d.Evidence.DisclosedAtUtc,
                IsAcknowledgedByRecipient = d.Evidence.IsAcknowledgedByRecipient,
                RecipientAckReference = d.Evidence.RecipientAckReference,
                RecipientAckNotes = d.Evidence.RecipientAckNotes,
                RecipientAcknowledgedAtUtc = d.Evidence.RecipientAcknowledgedAtUtc,
                EvidenceSha256Hash = d.Evidence.EvidenceSha256Hash
            }
        };

        private static List<T> DeserializeList<T>(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new List<T>();
            try { return JsonSerializer.Deserialize<List<T>>(json) ?? new List<T>(); }
            catch { return new List<T>(); }
        }

        private static string ComputeSha256(string input)
        {
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }
    }
}