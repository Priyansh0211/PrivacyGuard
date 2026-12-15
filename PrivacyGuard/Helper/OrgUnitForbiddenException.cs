using System;

namespace PrivacyGuard.Helpers
{
    // 403 Forbidden ke liye (branch ke bahar ki unit)
    public class OrgUnitForbiddenException : InvalidOperationException
    {
        public OrgUnitForbiddenException(string message) : base(message) { }
    }
}
