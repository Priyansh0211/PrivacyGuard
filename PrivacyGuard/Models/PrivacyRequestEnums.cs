namespace PrivacyGuard.Models
{
    // Enum for Dropdown:
    public enum PrivacyRequestType
    {
        Access,
        Correction,
        Completion,
        Update,
        Erasure,
        Portability,
        ProcessingSummary
    }

    // Enum for Dropdown Status
    public enum PrivacyRequestStatus
    {
        Submitted,
        IdentityPending,
        Verified,
        InProgress,
        AwaitingPrincipal,
        PartiallyFulfilled,
        Fulfilled,
        Rejected,
        Withdrawn,
        Expired
    }
}
