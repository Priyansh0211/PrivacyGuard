namespace PrivacyGuard.Helpers
{
    /// <summary>Retrying cannot help (unknown job, bad data shape).</summary>
    public sealed class IngestionPermanentException : Exception
    {
        public IngestionPermanentException(string message) : base(message) { }
    }
}
