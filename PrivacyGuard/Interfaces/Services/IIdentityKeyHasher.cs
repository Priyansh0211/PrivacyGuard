namespace PrivacyGuard.Interfaces.Services
{
    /// <summary>
    /// The one place that turns an external key (student id, UHID...) into the HMAC stored in
    /// PrincipalIdentityMap.ExternalKeyHmacHash. The key is matched case-insensitively.
    /// </summary>
    public interface IIdentityKeyHasher
    {
        string ComputeHash(Guid organizationId, Guid dataSourceId, string externalKey);

        /// <summary>True when no secret is configured and the old built-in default is used (Development only).</summary>
        bool UsingLegacyDefaultSecret { get; }
    }
}
