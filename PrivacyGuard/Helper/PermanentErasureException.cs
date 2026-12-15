namespace PrivacyGuard.Helpers
{
    /// <summary>A setup problem (permission, foreign key, UNIQUE, missing column...). Retrying will not fix it.</summary>
    public sealed class PermanentErasureException : Exception
    {
        public PermanentErasureException(string message) : base(message) { }
    }
}
