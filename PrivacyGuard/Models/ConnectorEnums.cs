namespace PrivacyGuard.Models
{
    public enum DataSourceDbType
    {
        Internal = 0,
        SqlServer = 1,
        MySql = 2,
        PostgreSql = 3
    }

    /// <summary>
    /// How Kavach reaches a source. Stored as a string in DataSourceConfig.ConnectionMode
    /// so that the agent and API modes can be added later without a schema change.
    /// Only DirectTls is accepted today; the other two are reserved names.
    /// </summary>
    public static class ConnectorModes
    {
        public const string DirectTls = "DirectTls";
        public const string OnPremAgent = "OnPremAgent";
        public const string ApiBridge = "ApiBridge";

        public static readonly string[] Supported = { DirectTls };
        public static readonly string[] Reserved = { OnPremAgent, ApiBridge };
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