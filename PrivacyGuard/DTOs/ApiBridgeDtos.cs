using PrivacyGuard.Models;

namespace PrivacyGuard.DTOs
{
    /// <summary>What Kavach POSTs to an API Bridge source (signed with the source's outbound secret).</summary>
    public sealed record ApiBridgeOutboundRequest(
        Guid RequestId,
        string Type,
        Guid DataSourceId,
        Guid JobId,
        List<string> ExternalKeys,
        string? CallbackUrl,
        DateTime SentAtUtc);

    /// <summary>One table of a person's data, as the source returns it for a DSAR.</summary>
    public sealed class ApiBridgeResultTable
    {
        public string Title { get; set; } = string.Empty;
        public List<Dictionary<string, string?>> Rows { get; set; } = new();
    }

    public sealed class ApiBridgeResultData
    {
        public List<ApiBridgeResultTable> Tables { get; set; } = new();
    }

    /// <summary>The source's answer: in the 200 response body, or later in the results webhook.</summary>
    public sealed class ApiBridgeResultPayload
    {
        public Guid RequestId { get; set; }

        /// <summary>"completed", "not_found" or "failed".</summary>
        public string? Status { get; set; }

        public int AffectedRecords { get; set; }
        public string? Message { get; set; }

        /// <summary>DSAR only: the person's data.</summary>
        public ApiBridgeResultData? Data { get; set; }
    }

    /// <summary>Result of one HTTP call to the source.</summary>
    public sealed record ApiBridgeCallResult(int? HttpStatus, ApiBridgeResultPayload? Payload, string? Error, bool Transient);

    /// <summary>What the compliance worker should do with the step.</summary>
    public sealed record ApiBridgeStepOutcome(ApiBridgeStepState State, bool Permanent, int AffectedRows, string? Message);

    public sealed record ApiBridgeSecretResponse(Guid DataSourceId, string SigningSecret, string Note);
}
