namespace PrivacyGuard.Helpers
{
    /// <summary>Another sync of the same data source holds the lease (worker or a person). Maps to HTTP 409.</summary>
    public class SyncAlreadyRunningException : InvalidOperationException
    {
        public SyncAlreadyRunningException()
            : base("A sync of this data source is already running. Try again in a few minutes.") { }
    }
}
