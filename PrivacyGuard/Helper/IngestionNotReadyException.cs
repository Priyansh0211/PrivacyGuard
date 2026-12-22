namespace PrivacyGuard.Helpers
{
    /// <summary>The pipeline cannot take data right now (disabled, or database not prepared). Maps to HTTP 503.</summary>
    public sealed class IngestionNotReadyException : Exception
    {
        public IngestionNotReadyException(string message) : base(message) { }
    }
}
