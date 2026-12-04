namespace PrivacyGuard.Models
{
    public enum DataSourceDbType
    {
        Internal = 0,
        SqlServer = 1
    }

    public enum ErasureActionType
    {
        Mask = 0,
        Delete = 1,
        Nullify = 2
    }

    public enum MaskStrategyType
    {
        None = 0,
        Null = 1,
        TypeSafeConstant = 2,
        RowUniqueToken = 3,
        PartialMask = 4
    }

    public enum ComplianceJobType
    {
        Erasure = 0,
        Correction = 1,
        DsarExport = 2,
        RetentionSweep = 3
    }

    public enum ComplianceJobStatus
    {
        PendingDryRun = 0,
        AwaitingApproval = 1,
        Queued = 2,
        Running = 3,
        PartiallyCompleted = 4,
        Completed = 5,
        Failed = 6,
        Blocked = 7,
        Cancelled = 8
    }

    public enum ComplianceStepStatus
    {
        Pending = 0,
        Running = 1,
        Completed = 2,
        PartiallyCompleted = 3,
        Failed = 4,
        Blocked = 5
    }
}