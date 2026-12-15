namespace PrivacyGuard.Models
{
    // Consent ke enums (ConsentRecord inhe use karta hai)
    public enum ConsentStatus
    {
        Granted,
        PartiallyGranted,
        Withdrawn,
        Expired
    }

    public enum ConsentChannel
    {
        Web,
        MobileApp,
        CallCentre
    }
}
