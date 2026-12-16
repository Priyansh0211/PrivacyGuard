using System;

namespace PrivacyGuard.Helpers
{
    public class OrgUnitRuleException : Exception
    {
        public OrgUnitRuleException(string message) : base(message) { }
    }
}