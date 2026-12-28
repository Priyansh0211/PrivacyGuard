namespace PrivacyGuard.DTOs;

public sealed class PolicyDecisionRequestDto
{
    public Guid DataPrincipalId { get; set; }
    public Guid ConsentPurposeId { get; set; }
    public string Operation { get; set; } = "Process";

    /// <summary>Optional: Calling downstream system identifier (e.g., "College-ERP", "Campaign-Engine")</summary>
    public string? RequestedBySystem { get; set; }

    /// <summary>Optional: If false, skips persisting audit log for high-frequency dry-run checks (default true)</summary>
    public bool RecordAuditEvidence { get; set; } = true;
}

public sealed class PolicyDecisionResponseDto
{
    public Guid EvaluationId { get; set; }
    public bool IsAllowed => string.Equals(Decision, "PERMIT", StringComparison.OrdinalIgnoreCase);
    public string Decision { get; set; } = "REVIEW"; // PERMIT | RESTRICT | REVIEW
    public string ReasonCode { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public Guid ConsentPurposeId { get; set; }
    public Guid DataPrincipalId { get; set; }
    public string PurposeCode { get; set; } = string.Empty;
    public string LegalBasis { get; set; } = string.Empty;
    public string? ConsentReceiptId { get; set; }
    public bool IsOnLegalHold { get; set; }
    public string? EvidenceHash { get; set; }
    public DateTime EvaluatedAtUtc { get; set; } = DateTime.UtcNow;
}