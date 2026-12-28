namespace PrivacyGuard.DTOs
{
    // ---- Stored on ComplianceJobStep.ManualTaskJson. Holds no personal data: values are kept only as keyed hashes.

    public sealed class ErasureTaskPlan
    {
        public int Version { get; set; } = 1;
        public List<ErasureTaskTable> Tables { get; set; } = new();
        public List<string> Notes { get; set; } = new();
    }

    public sealed class ErasureTaskTable
    {
        public string Schema { get; set; } = string.Empty;
        public string Table { get; set; } = string.Empty;
        public string KeyColumn { get; set; } = string.Empty;
        public int RowsFound { get; set; }
        public bool Truncated { get; set; }
        public List<ErasureTaskColumn> Columns { get; set; } = new();
        // Columns the DPO marked "keep" (exempt from erasure), with the reason. Nothing to do for these.
        public List<ErasureTaskKeptColumn> Kept { get; set; } = new();
    }

    public sealed class ErasureTaskColumn
    {
        public string Name { get; set; } = string.Empty;
        // "Mask" (replace with a placeholder), "Clear" (empty / NULL) or "RemoveRow" (the mapping says delete).
        public string Action { get; set; } = "Mask";
        public string? Field { get; set; }
        public int ValuesFound { get; set; }
        public List<string> ValueHashes { get; set; } = new();
    }

    public sealed class ErasureTaskKeptColumn
    {
        public string Name { get; set; } = string.Empty;
        public string? Reason { get; set; }
    }

    // ---- API

    public sealed record ErasureTaskListItem(
        Guid StepId,
        Guid JobId,
        string JobType,
        Guid? DataPrincipalId,
        string? PrincipalReference,
        string? PrincipalName,
        Guid? SourceRequestId,
        string? RequestReference,
        DateTime? DueAtUtc,
        Guid DataSourceId,
        string? DataSourceName,
        string Status,
        int RowsFound,
        DateTime? CreatedAtUtc,
        DateTime? DoneAtUtc,
        string? Note);

    public sealed record ErasureTaskColumnView(string Name, string Action, string? Field, int ValuesFound);

    public sealed record ErasureTaskTableView(
        string Schema, string Table, string KeyColumn, int RowsFound, bool Truncated,
        List<ErasureTaskColumnView> Columns, List<ErasureTaskKeptColumn> Kept);

    // Keys are the person's ids in that system (enrollment no ...): the owner needs them to find the records.
    public sealed record ErasureTaskDetail(
        ErasureTaskListItem Task,
        List<string> Keys,
        List<ErasureTaskTableView> Tables,
        List<string> Notes);

    public sealed record ErasureTaskRemaining(string Table, string Column, int Values);

    public sealed record ErasureTaskCheckResult(
        bool Checked,
        bool Verified,
        string Message,
        List<ErasureTaskRemaining> Remaining,
        DateTime CheckedAtUtc);

    // Done = the owner did the work. Kavach re-reads the source (read-only). If the source cannot be read, or the
    // owner kept some values on purpose, ConfirmWithoutCheck + Note records the owner's word instead.
    public sealed record ErasureTaskDoneRequest(string? Note, bool ConfirmWithoutCheck = false);

    public sealed record ErasureTaskDoneResult(bool Completed, ErasureTaskCheckResult Check);

    // Result of making the task while the job runs.
    public sealed record ErasureTaskBuildResult(bool Succeeded, bool Permanent, string? Message, ErasureTaskPlan? Plan, int RowsFound);
}
