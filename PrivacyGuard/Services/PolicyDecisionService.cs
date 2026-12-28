using Microsoft.EntityFrameworkCore;
using PrivacyGuard.Data;
using PrivacyGuard.DTOs;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PrivacyGuard.Services;

/// <summary>
/// Purpose-based Policy Decision Engine (Fail-Closed).
/// Evaluates Purpose rules, DataPrincipal lifecycle (Active, Anonymized, Minor/Guardian, LegalHold),
/// Consent validity/expiry, and records tamper-evident audit evidence.
/// </summary>
public sealed class PolicyDecisionService : IPolicyDecisionService
{
    private readonly ApplicationDbContext _db;

    public PolicyDecisionService(ApplicationDbContext db) => _db = db;

    public async Task<PolicyDecisionResponseDto> EvaluateAsync(
        Guid organizationId, PolicyDecisionRequestDto request, CancellationToken cancellationToken = default)
    {
        var evaluatedAt = DateTime.UtcNow;
        var evaluationId = Guid.NewGuid();
        var operation = string.IsNullOrWhiteSpace(request.Operation) ? "Process" : request.Operation.Trim();

        var result = new PolicyDecisionResponseDto
        {
            EvaluationId = evaluationId,
            ConsentPurposeId = request.ConsentPurposeId,
            DataPrincipalId = request.DataPrincipalId,
            EvaluatedAtUtc = evaluatedAt
        };

        if (organizationId == Guid.Empty || request.DataPrincipalId == Guid.Empty || request.ConsentPurposeId == Guid.Empty)
            return await FinalizeAsync(Reject("INVALID_INPUT", "Organization, data principal, and purpose are required."), null);

        // 1. Validate Purpose
        var purpose = await _db.ConsentPurposes.AsNoTracking()
            .FirstOrDefaultAsync(p => p.ConsentPurposeId == request.ConsentPurposeId
                && p.OrganizationId == organizationId, cancellationToken);

        if (purpose is null)
            return await FinalizeAsync(Reject("PURPOSE_NOT_FOUND", "Purpose was not found for this organization."), null);

        result.PurposeCode = purpose.Code;
        result.LegalBasis = purpose.LegalBasis;

        if (!purpose.IsActive)
            return await FinalizeAsync(Reject("PURPOSE_INACTIVE", "The configured purpose is inactive."), null);

        // 2. Validate Data Principal (Lifecycle, Anonymization, Minor/Guardian, Legal Hold)
        var principal = await _db.DataPrincipals.AsNoTracking()
            .FirstOrDefaultAsync(dp => dp.DataPrincipalId == request.DataPrincipalId
                && dp.OrganizationId == organizationId, cancellationToken);

        if (principal is null)
            return await FinalizeAsync(Reject("PRINCIPAL_NOT_FOUND", "Data principal was not found in this organization."), null);

        result.IsOnLegalHold = principal.IsOnLegalHold;

        if (principal.AnonymizedAt.HasValue)
            return await FinalizeAsync(Reject("PRINCIPAL_ANONYMIZED", "Data principal has been erased/anonymized under Right to Erasure."), null);

        if (!principal.IsActive)
            return await FinalizeAsync(Reject("PRINCIPAL_INACTIVE", "Data principal account is inactive."), null);

        // Block erasure/deletion operations if Legal Hold is active (DPDP Sec 8(7))
        if (principal.IsOnLegalHold &&
            (operation.Equals("Erase", StringComparison.OrdinalIgnoreCase) ||
             operation.Equals("Delete", StringComparison.OrdinalIgnoreCase)))
        {
            return await FinalizeAsync(Reject("LEGAL_HOLD_ACTIVE",
                $"Erasure/deletion is blocked due to active legal hold: {principal.LegalHoldReason ?? "Compliance preservation"}"), null);
        }

        // Minor / Child protection rules (DPDP Sec 9)
        bool isMinor = principal.RequiresGuardianConsent ||
                       string.Equals(principal.Class, "minor", StringComparison.OrdinalIgnoreCase) ||
                       string.Equals(principal.Class, "child", StringComparison.OrdinalIgnoreCase) ||
                       (principal.DateOfBirth.HasValue && principal.DateOfBirth.Value.AddYears(18) > evaluatedAt);

        if (isMinor && purpose.IsProhibitedForChildren)
            return await FinalizeAsync(Reject("PROHIBITED_FOR_CHILDREN",
                "Processing for this purpose is prohibited for children/minors."), null);

        // 3. Legal Basis Evaluation
        if (!string.Equals(purpose.LegalBasis?.Trim(), "Consent", StringComparison.OrdinalIgnoreCase))
        {
            return await FinalizeAsync(Review("LEGAL_BASIS_REVIEW_REQUIRED",
                string.IsNullOrWhiteSpace(purpose.LegalBasis)
                    ? "No legal basis is configured for this purpose."
                    : $"Legal basis '{purpose.LegalBasis}' requires an approved non-consent policy rule before processing."), null);
        }

        // 4. Fetch Latest Consent Record & Purpose Detail
        var latest = await _db.ConsentRecords.AsNoTracking()
            .Where(r => r.OrganizationId == organizationId && r.DataPrincipalId == request.DataPrincipalId)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Version)
            .SelectMany(r => r.ConsentDetails
                .Where(d => d.ConsentPurposeId == request.ConsentPurposeId)
                .Select(d => new
                {
                    r.ConsentRecordId,
                    r.ReceiptId,
                    RecordCreatedAt = r.CreatedAt,
                    r.Version,
                    d.Decision,
                    d.Status,
                    d.ExpiryDate
                }))
            .OrderByDescending(d => d.RecordCreatedAt)
            .ThenByDescending(d => d.Version)
            .FirstOrDefaultAsync(cancellationToken);

        if (latest is null)
            return await FinalizeAsync(Reject("CONSENT_NOT_FOUND", "No consent decision exists for this purpose."), null);

        result.ConsentReceiptId = latest.ReceiptId;

        if (string.Equals(latest.Status, "Withdrawn", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(latest.Decision, "Yes", StringComparison.OrdinalIgnoreCase))
            return await FinalizeAsync(Reject("CONSENT_WITHDRAWN_OR_DENIED", "Consent has been withdrawn or denied for this purpose."), latest.ConsentRecordId);

        if (latest.ExpiryDate.HasValue && latest.ExpiryDate.Value <= evaluatedAt)
            return await FinalizeAsync(Reject("CONSENT_EXPIRED", "The recorded consent has expired."), latest.ConsentRecordId);

        if (!string.Equals(latest.Status, "Active", StringComparison.OrdinalIgnoreCase))
            return await FinalizeAsync(Reject("CONSENT_NOT_ACTIVE", "The recorded consent is not in an Active state."), latest.ConsentRecordId);

        return await FinalizeAsync(
            Permit("VALID_CONSENT", "Active, valid consent verified for this purpose."),
            latest.ConsentRecordId);

        PolicyDecisionResponseDto Reject(string code, string reason)
        {
            result.Decision = "RESTRICT";
            result.ReasonCode = code;
            result.Reason = reason;
            return result;
        }

        PolicyDecisionResponseDto Review(string code, string reason)
        {
            result.Decision = "REVIEW";
            result.ReasonCode = code;
            result.Reason = reason;
            return result;
        }

        PolicyDecisionResponseDto Permit(string code, string reason)
        {
            result.Decision = "PERMIT";
            result.ReasonCode = code;
            result.Reason = reason;
            return result;
        }

        async Task<PolicyDecisionResponseDto> FinalizeAsync(PolicyDecisionResponseDto dto, Guid? matchedRecordId)
        {
            var rawEvidence = $"{dto.EvaluationId}|{organizationId}|{dto.DataPrincipalId}|{dto.ConsentPurposeId}|{operation}|{dto.Decision}|{dto.ReasonCode}|{dto.ConsentReceiptId}|{evaluatedAt:O}";
            dto.EvidenceHash = ComputeSha256(rawEvidence);

            if (request.RecordAuditEvidence && organizationId != Guid.Empty)
            {
                _db.PolicyEvaluationLogs.Add(new PolicyEvaluationLog
                {
                    EvaluationId = dto.EvaluationId,
                    OrganizationId = organizationId,
                    DataPrincipalId = dto.DataPrincipalId,
                    ConsentPurposeId = dto.ConsentPurposeId,
                    PurposeCode = dto.PurposeCode,
                    Operation = operation,
                    Decision = dto.Decision,
                    ReasonCode = dto.ReasonCode,
                    Reason = dto.Reason,
                    MatchedConsentRecordId = matchedRecordId,
                    MatchedReceiptId = dto.ConsentReceiptId,
                    RequestedBySystem = request.RequestedBySystem,
                    EvidenceHash = dto.EvidenceHash,
                    EvaluatedAtUtc = evaluatedAt
                });

                await _db.SaveChangesAsync(cancellationToken);
            }

            return dto;
        }
    }

    private static string ComputeSha256(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}