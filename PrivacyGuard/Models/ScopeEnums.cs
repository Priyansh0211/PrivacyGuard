namespace PrivacyGuard.Models
{
    // Records whose branch is the branch of the data principal they belong to.
    public enum ScopedRecordKind
    {
        DataPrincipal = 0,
        ConsentRecord = 1,
        Grievance = 2,
        PrivacyRequest = 3,
        ComplianceJob = 4,
        ErasureTask = 5
    }
}
