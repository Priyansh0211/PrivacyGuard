namespace PrivacyGuard.DTOs
{
    /// <summary>One source line of an erasure certificate (Step 10).</summary>
    public sealed record ErasureCertificateSourceLine(
        Guid DataSourceId,
        string SourceName,
        string DbType,
        int? MappingVersion,
        string Status,
        int MatchedRows,
        int AffectedRows,
        bool Verified,
        DateTime? CompletedAtUtc,
        string Outcome,
        string? Note);

    /// <summary>
    /// Everything printed on an erasure certificate. No personal data: the person appears only as the
    /// Kavach DataPrincipalId (and the request id).
    /// </summary>
    public sealed record ErasureCertificateData(
        string CertificateNumber,
        string OrganizationName,
        Guid JobId,
        string JobType,
        Guid? DataPrincipalId,
        Guid? SourceRequestId,
        DateTime CreatedAtUtc,
        DateTime? ApprovedAtUtc,
        string ApprovedBy,
        DateTime? CompletedAtUtc,
        bool IsComplete,
        string OverallStatement,
        List<ErasureCertificateSourceLine> Sources,
        string ContentHash,
        DateTime GeneratedAtUtc);

    public sealed record ErasureCertificateFile(string FileName, byte[] Content, string ContentHash);
}
