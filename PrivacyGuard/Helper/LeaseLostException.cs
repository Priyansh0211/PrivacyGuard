namespace PrivacyGuard.Helpers
{
    /// <summary>The job was cancelled or its lease went to another worker: stop quietly.</summary>
    public sealed class LeaseLostException : Exception
    {
        public LeaseLostException() : base("The job lease was lost or the job was cancelled.") { }
    }
}
