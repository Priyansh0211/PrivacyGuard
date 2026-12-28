using System.ComponentModel.DataAnnotations;

namespace PrivacyGuard.DTOs;

public sealed class WithdrawConsentRequestDto
{
    /// <summary>
    /// Optional: Specific Purpose IDs to withdraw.
    /// If null or empty, ALL active purposes in the consent record are withdrawn.
    /// </summary>
    public List<Guid>? PurposeIds { get; set; }

    [MaxLength(500)]
    public string? Reason { get; set; }
}

public sealed class WithdrawalOrchestrationResultDto
{
    public bool IsSuccess { get; set; }
    public string Message { get; set; } = string.Empty;
    public Guid? NewConsentRecordId { get; set; }
    public string? NewReceiptId { get; set; }
    public string? ArtifactHash { get; set; }
    public List<string> WithdrawnPurposes { get; set; } = new();
    public int DownstreamNotificationsQueued { get; set; }
}

/// <summary>
/// #6 Level-2 Processing Acknowledgement sent by downstream ERP/CRM/Processor
/// after stopping processing or deleting withdrawn data.
/// </summary>
public sealed class ProcessorAckRequestDto
{
    [Required]
    public string EventId { get; set; } = string.Empty;

    /// <summary>e.g. "Processed" | "Erased" | "Blocked"</summary>
    [Required]
    public string Status { get; set; } = "Processed";

    [MaxLength(150)]
    public string? ProcessorReferenceId { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }
}

public sealed class WithdrawalAuditEvidenceDto
{
    public Guid ConsentRecordId { get; set; }
    public string ReceiptId { get; set; } = string.Empty;
    public string ReferenceNumber { get; set; } = string.Empty;
    public Guid DataPrincipalId { get; set; }
    public string OverallStatus { get; set; } = string.Empty;
    public string ArtifactHash { get; set; } = string.Empty;
    public DateTime WithdrawnAtUtc { get; set; }
    public List<DownstreamDispatchEvidenceDto> DownstreamDispatches { get; set; } = new();
}

public sealed class DownstreamDispatchEvidenceDto
{
    public Guid DispatchId { get; set; }
    public string EventId { get; set; } = string.Empty;
    public string Channel { get; set; } = "Webhook"; // Webhook | DirectDb
    public Guid? DataProcessorId { get; set; }
    public Guid? DataSourceId { get; set; }
    public string ProcessorName { get; set; } = string.Empty;
    public string ProcessorCode { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int AttemptCount { get; set; }
    public int? LastHttpStatusCode { get; set; }
    public DateTime? DeliveredAtUtc { get; set; }
    public DateTime? AcknowledgedAtUtc { get; set; }
    public string? ProcessorAckReference { get; set; }
    public string? ProcessorAckNotes { get; set; }
    public string PayloadSha256 { get; set; } = string.Empty;
    public string? LastErrorMessage { get; set; }
}