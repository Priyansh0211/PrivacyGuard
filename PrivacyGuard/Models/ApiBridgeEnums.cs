namespace PrivacyGuard.Models
{
    /// <summary>What Kavach asks an API Bridge source to do for one person.</summary>
    public enum ApiBridgeRequestType
    {
        Erasure = 0,
        DsarExport = 1
    }

    /// <summary>Where one request to an API Bridge source stands.</summary>
    public enum ApiBridgeRequestStatus
    {
        /// <summary>Sent; the source answered 202 and will call back.</summary>
        Sent = 0,
        Completed = 1,
        /// <summary>The source has no record for these keys.</summary>
        NotFound = 2,
        Failed = 3
    }

    /// <summary>What an API Bridge step ended in for this attempt.</summary>
    public enum ApiBridgeStepState
    {
        Completed = 0,
        Waiting = 1,
        Failed = 2
    }
}
