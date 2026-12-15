using System;

namespace PrivacyGuard.Helpers
{
    // 409 Conflict ke liye (duplicate code, delete/deactivate blocked, etc.)
    public class OrgUnitConflictException : InvalidOperationException
    {
        public OrgUnitConflictException(string message) : base(message) { }
    }
}