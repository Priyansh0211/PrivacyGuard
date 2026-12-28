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
    /// How Kavach reaches a source. Stored as a string in DataSourceConfig.ConnectionMode.
    /// DirectTls: Kavach logs in to the database itself (read login + optional write login).
    /// ApiBridge: Kavach never touches the database; the customer's system pushes people to the signed webhook
    ///            (a webhook key belongs to one ApiBridge source). DbType only records which engine they run.
    /// OnPremAgent: reserved name, not built yet.
    /// </summary>
    public static class ConnectorModes
    {
        public const string DirectTls = "DirectTls";
        public const string OnPremAgent = "OnPremAgent";
        public const string ApiBridge = "ApiBridge";

        public static readonly string[] Supported = { DirectTls, ApiBridge };
        public static readonly string[] Reserved = { OnPremAgent };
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
        Cancelled = 8,
        /// <summary>Kavach has made the erasure task list; the system owners act in their own systems and confirm.</summary>
        AwaitingAction = 9
    }

    public enum ComplianceStepStatus
    {
        Pending = 0,
        Running = 1,
        Completed = 2,
        PartiallyCompleted = 3,
        Failed = 4,
        Blocked = 5,
        /// <summary>API Bridge: the request was sent and the source system will report the result later.</summary>
        WaitingForSource = 6,
        /// <summary>
        /// Direct DB: Kavach found the person's data (read-only) and made a task for the system owner.
        /// Kavach never changes the source database; the owner does the work and confirms, then Kavach re-checks.
        /// </summary>
        AwaitingAction = 7
    }

    /// <summary>What Kavach's classifier thinks a table holds.</summary>
    public enum TableCategory
    {
        Unknown = 0,
        /// <summary>The table itself has personal columns (name, email, phone, DOB, IDs, ...).</summary>
        DirectPersonal = 1,
        /// <summary>No personal columns, but every row belongs to a person (FK or person key), e.g. library loans.</summary>
        LinkedPersonal = 2,
        /// <summary>No personal columns and no link to a person, e.g. a book catalogue or room list.</summary>
        NonPersonal = 3
    }

    public enum TableSensitivity
    {
        Normal = 0,
        /// <summary>Government IDs, financial, health, caste/religion or biometric columns found.</summary>
        High = 1
    }

    /// <summary>The admin's decision. Only InScope tables go on to column mapping.</summary>
    public enum ScopeDecision
    {
        Pending = 0,
        InScope = 1,
        OutOfScope = 2
    }

    public enum SignalStrength
    {
        /// <summary>Personal only in context, e.g. a bare "name" column (could be a book name).</summary>
        Weak = 0,
        Strong = 1
    }

    /// <summary>Kavach's own name for a kind of personal data, the same across every customer's schema.</summary>
    public enum PersonalDataField
    {
        Other = 0,
        PersonIdentifier = 1,
        PersonName = 2,
        GuardianName = 3,
        Email = 4,
        Phone = 5,
        Address = 6,
        DateOfBirth = 7,
        Age = 8,
        Gender = 9,
        Photo = 10,
        Aadhaar = 11,
        Pan = 12,
        Passport = 13,
        VoterId = 14,
        DrivingLicence = 15,
        OtherGovtId = 16,
        BankAccount = 17,
        BankIfsc = 18,
        Upi = 19,
        PaymentCard = 20,
        Health = 21,
        CasteOrReligion = 22,
        Biometric = 23
    }

    public enum DataClassification
    {
        /// <summary>Finds the person's rows (student_id, roll_no, uhid). Used as the lookup key.</summary>
        Identifier = 0,
        Personal = 1,
        /// <summary>IDs, financial, health, caste/religion, biometric: extra care, usually Nullify.</summary>
        Sensitive = 2
    }

    public enum SuggestionStatus
    {
        Open = 0,
        Accepted = 1,
        Rejected = 2
    }

    public enum ConfidenceTier
    {
        Low = 0,     // below 60: shown as "possible"
        Medium = 1,  // 60-89: needs a person to look
        High = 2     // 90 and above: safe to bulk-accept
    }

    public enum MappingVersionStatus
    {
        /// <summary>Submitted by the admin, waiting for the DPO. At most one per data source.</summary>
        PendingApproval = 0,
        /// <summary>The version erasure jobs run on. At most one per data source.</summary>
        Approved = 1,
        Rejected = 2,
        /// <summary>Was approved once; a newer approved version replaced it.</summary>
        Superseded = 3,
        /// <summary>Taken back by the admin before the DPO decided.</summary>
        Withdrawn = 4
    }

    public enum SyncRunStatus
    {
        Running = 0,
        Succeeded = 1,
        Failed = 2
    }

    public enum SyncTrigger
    {
        /// <summary>Started by the background worker.</summary>
        Scheduled = 0,
        /// <summary>Started by a person ("Sync now").</summary>
        Manual = 1
    }

    public enum DriftKind
    {
        /// <summary>A table in the approved mappings is gone from the source.</summary>
        ApprovedTableMissing = 1,
        /// <summary>A column in the approved mappings is gone from its table.</summary>
        ApprovedColumnMissing = 2,
        /// <summary>The column that finds a person's rows no longer exists.</summary>
        LookupKeyMissing = 3,
        /// <summary>A mapped column now has another data type than when it was approved.</summary>
        ColumnTypeChanged = 4,
        /// <summary>The approved snapshot no longer matches its stored hash.</summary>
        ApprovedVersionIntegrity = 5,
        /// <summary>A new table that looks like personal data appeared after the approval.</summary>
        NewPersonalTable = 6,
        /// <summary>New columns that look like personal data appeared after the approval.</summary>
        NewPersonalColumns = 7,
        /// <summary>Kavach now classifies an already-decided table differently.</summary>
        TableNeedsReReview = 8
    }

    public enum DriftSeverity
    {
        /// <summary>A person should look at it; erasure still runs.</summary>
        Warning = 0,
        /// <summary>Erasure on the approved version would fail or miss data until this is fixed.</summary>
        Blocking = 1
    }

    public enum DriftFindingStatus
    {
        Open = 0,
        /// <summary>A person has seen a warning. Never used for blocking findings.</summary>
        Acknowledged = 1,
        /// <summary>The condition is gone (schema fixed, or a newer version replaced the approved one).</summary>
        Resolved = 2
    }

    /// <summary>Where an erasure gate issue came from (Step 6).</summary>
    public enum ErasureGateIssueSource
    {
        /// <summary>An open blocking drift finding stored by the last schema sync (Step 5).</summary>
        SyncFinding = 0,
        /// <summary>Found by reading the source's column list just now, right before the erasure.</summary>
        LiveCheck = 1
    }

    /// <summary>What identity discovery (Step 8) found for one principal in one external source.</summary>
    public enum IdentityDiscoveryOutcome
    {
        /// <summary>The principal is already linked to a key in this source.</summary>
        AlreadyLinked = 0,
        /// <summary>Exactly one key matched the principal's e-mail/phone. A person confirms it.</summary>
        UniqueMatch = 1,
        /// <summary>Several keys matched. A person picks the right one (or none).</summary>
        AmbiguousMatch = 2,
        /// <summary>Nothing matched in the approved e-mail/phone columns.</summary>
        NoMatch = 3,
        /// <summary>No approved column holds e-mail or phone, or the principal has none: nothing to search with.</summary>
        NothingToSearch = 4,
        /// <summary>The source could not be read (login, network, mode). See the notes.</summary>
        Unavailable = 5
    }

    /// <summary>How one sync attempt ended (decides how the source's failure counter changes).</summary>
    public enum SyncOutcome
    {
        Succeeded = 0,
        Failed = 1,
        /// <summary>Shutdown or a closed browser tab: not the source's fault, so the failure count stays.</summary>
        Cancelled = 2
    }
}
