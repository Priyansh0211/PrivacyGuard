using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using PrivacyGuard.DTOs;
using PrivacyGuard.Helpers;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace PrivacyGuard.Services
{
    public class TenantService : ITenantService
    {
        private readonly ITenantRepository _tenantRepository;
        private readonly IConfiguration _configuration;
        private readonly IAuditService _auditService;
        private readonly IMemoryCache _cache;
        private readonly IEmailService _emailService;


        private const int MaxFailedAttempts = 5;
        private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

        public TenantService(
            ITenantRepository tenantRepository,
            IConfiguration configuration,
            IAuditService auditService,
            IMemoryCache cache,
            IEmailService emailService)
        {
            _tenantRepository = tenantRepository;
            _configuration = configuration;
            _auditService = auditService;
            _cache = cache;
            _emailService = emailService;
        }

        public async Task<(bool IsSuccess, Guid? OrganizationId, Guid? AdminId, string ErrorMessage)> RegisterTenantAsync(RegisterTenantDto request)
        {
            var currentTime = DateTime.UtcNow;

            var checkEmailandOrg = await _tenantRepository.getCheck(request.AdminEmail, request.OrganizationName);

            if(checkEmailandOrg != null)
            {
                return (false, null, null, "Email and Organization Name already exists.");
            }

            var orgId = Guid.NewGuid();
            var newOrg = new Organization
            {
                OrganizationId = orgId,
                Name = request.OrganizationName,
                IsActive = true,
                CreatedAt = currentTime,
                UpdatedAt = currentTime
            };

            // 🚨 Nayi company ban rahi hai, toh Default SuperAdmin Role set karo
            var superAdminRole = new Role
            {
                Id = Guid.NewGuid(),
                OrganizationId = orgId,
                Name = "SuperAdmin",
                Description = "Full organization access and administration",
                CreatedAt = currentTime
            };

            var dpoRole = new Role
            {
                Id = Guid.NewGuid(),
                OrganizationId = orgId,
                Name = "DPO",
                Description = "Data Protection Officer (DPIA, Breach, Retention, Audit & Consent governance)",
                CreatedAt = currentTime
            };

            // DPO chhutti par ho to SuperAdmin kisi ko ye role deta hai; shuru mein ye kisi ko assigned nahi hota
            var deputyDpoRole = new Role
            {
                Id = Guid.NewGuid(),
                OrganizationId = orgId,
                Name = RoleGuard.DeputyDpoRole,
                Description = "Approves in place of the DPO while the DPO is unavailable. Assign temporarily and remove afterwards.",
                CreatedAt = currentTime
            };

            var staffRole = new Role
            {
                Id = Guid.NewGuid(),
                OrganizationId = orgId,
                Name = "Staff",
                Description = "Operational staff for day-to-day privacy requests, notices, and grievances",
                CreatedAt = currentTime
            };


            var defaultRole = new List<Role> { superAdminRole, dpoRole, deputyDpoRole, staffRole };

            var newAdmin = new User
            {
                OrganizationId = orgId,
                FullName = request.AdminFullName,
                ReferenceId = PrivacyHelper.GenerateUserReferenceId(),
                Email = request.AdminEmail,
                PhoneNumber = request.AdminPhoneNumber,
                PasswordHash = PasswordHelper.Hash(request.AdminPassword),

                RoleId = superAdminRole.Id,
                UserRole = superAdminRole,

                IsActive = true,
                CreatedAt = currentTime,
                UpdatedAt = currentTime,
                LastLoginDate = null,
                LastLoginIP = null
            };

            try
            {
                var result = await _tenantRepository.CreateTenantWithAdminAsync(newOrg, newAdmin , defaultRole);
                return (true, result.org.OrganizationId, result.admin.UserId, string.Empty);
            }
            catch (Exception ex)
            {
                return (false, null, null, "Database error: " + ex.Message);
            }
        }

        public async Task<(bool IsSuccess, string Message)> InitiateTenantRegistrationOtpAsync(RegisterTenantDto request)
        {
            request.AdminEmail = request.AdminEmail.Trim();
            var existingTenant = await _tenantRepository.getCheck(request.AdminEmail, request.OrganizationName);
            if (existingTenant != null)
                return (false, "Email and Organization Name already exists.");

            var normalizedEmail = request.AdminEmail;
            var otp = RandomNumberGenerator.GetInt32(100000, 1_000_000).ToString();
            var otpCacheKey = GetRegistrationOtpCacheKey(normalizedEmail);
            var registrationCacheKey = GetPendingRegistrationCacheKey(normalizedEmail);
            var cacheDuration = TimeSpan.FromMinutes(5);

            _cache.Set(otpCacheKey, otp, cacheDuration);
            _cache.Set(registrationCacheKey, request, cacheDuration);

            try
            {
                await _emailService.SendRegistrationOtpEmailAsync(normalizedEmail, otp);
            }
            catch
            {
                _cache.Remove(otpCacheKey);
                _cache.Remove(registrationCacheKey);
                return (false, "Unable to send the registration OTP. Please try again later.");
            }

            return (true, "Registration OTP sent to your email address. Valid for 5 minutes.");
        }

        public async Task<(bool IsSuccess, Guid? OrganizationId, Guid? AdminId, string ErrorMessage)> VerifyTenantRegistrationOtpAsync(VerifyOtpDto request)
        {
            var normalizedEmail = request.Email.Trim();
            var registrationLockKey = $"registration:{normalizedEmail}";

            if (IsAccountLockedOut(registrationLockKey, out int mins))
                return (false, null, null, $"Too many invalid OTP attempts. Try again in {mins} minute(s).");

            var otpCacheKey = GetRegistrationOtpCacheKey(normalizedEmail);
            var registrationCacheKey = GetPendingRegistrationCacheKey(normalizedEmail);

            if (!_cache.TryGetValue(otpCacheKey, out string? cachedOtp) || cachedOtp != request.Otp.Trim())
            {
                var (isLockedNow, remaining) = RecordFailedAttempt(registrationLockKey);
                if (isLockedNow)
                    return (false, null, null, $"Too many invalid OTP attempts. Try again in {(int)LockoutDuration.TotalMinutes} minutes.");

                return (false, null, null, $"Invalid or expired OTP. {remaining} attempt(s) remaining.");
            }

            if (!_cache.TryGetValue(registrationCacheKey, out RegisterTenantDto? pendingRegistration) || pendingRegistration == null)
                return (false, null, null, "Registration request expired. Please register again.");

            _cache.Remove(otpCacheKey);
            _cache.Remove(registrationCacheKey);
            ClearFailedAttempts(registrationLockKey);

            var result = await RegisterTenantAsync(pendingRegistration);
            return result;
        }

        // Agar purana direct LoginAsync kahin aur call ho raha ho toh compatibility ke liye rakha gaya hai
        public async Task<(bool IsSuccess, string Token, string ErrorMessage)> LoginAsync(LoginDto request, string? loginIp)
        {
            var normalizedEmail = request.Email.Trim();
            if (IsAccountLockedOut(normalizedEmail, out int remainingMinutes))
                return (false, string.Empty, $"Account temporarily locked due to multiple failed attempts. Try again in {remainingMinutes} minute(s).");

            var user = await _tenantRepository.GetUserByEmailAsync(normalizedEmail);

            Guid organizationId;
            string email;
            string roleName;
            string userType;
            User? internalUser = null;
            DataPrincipal? dataPrincipal = null;
            string name;
            string orgName; 

            var isLegacyDataPrincipalUser =
                user?.UserRole?.Name.Equals("DataPrincipal", StringComparison.OrdinalIgnoreCase) == true;

            bool userPasswordOk = false;
            bool userNeedsRehash = false;
            if (user != null && !isLegacyDataPrincipalUser)
            {
                userPasswordOk = PasswordHelper.Verify(user.PasswordHash, request.Password, out userNeedsRehash);
            }

            if (user != null && userPasswordOk)
            {
                if (!user.IsActive) return (false, string.Empty, "Account is disabled");

                if (userNeedsRehash)
                    user.PasswordHash = PasswordHelper.Hash(request.Password);

                internalUser = user;
                organizationId = user.OrganizationId;
                email = user.Email;
                roleName = user.UserRole?.Name ?? "NoRoleAssigned";
                userType = "InternalUser";
                name = user.FullName;
                orgName = user.Organization.Name;
            }
            else
            {
                dataPrincipal = await _tenantRepository.GetDataPrincipalByEmailAsync(normalizedEmail);

                bool dpPasswordOk = false;
                bool dpNeedsRehash = false;
                if (dataPrincipal != null)
                {
                    dpPasswordOk = PasswordHelper.Verify(dataPrincipal.PasswordHash, request.Password, out dpNeedsRehash);
                }

                if (dataPrincipal == null || !dpPasswordOk)
                {
                    var (isLockedNow, remainingAttempts) = RecordFailedAttempt(normalizedEmail);
                    if (isLockedNow)
                        return (false, string.Empty, $"Too many failed attempts. Your account is locked for {(int)LockoutDuration.TotalMinutes} minutes.");

                    return (false, string.Empty, $"Invalid email or password. {remainingAttempts} attempt(s) remaining before account lockout.");
                }

                if (dpNeedsRehash)
                {
                    dataPrincipal.PasswordHash = PasswordHelper.Hash(request.Password);
                    await _tenantRepository.UpdateDataPrincipalAsync(dataPrincipal);
                }

                organizationId = dataPrincipal.OrganizationId;
                email = dataPrincipal.Email!;
                roleName = dataPrincipal.Role?.Name ?? "DataPrincipal";
                userType = "DataPrincipal";
                name = dataPrincipal.FullName;
                orgName = dataPrincipal.Organization.Name;
            }

            ClearFailedAttempts(normalizedEmail);

            if (!await _tenantRepository.IsOrganizationActiveAsync(organizationId))
                return (false, string.Empty, "Organization account is disabled");

            var identityId = internalUser?.UserId ?? dataPrincipal!.DataPrincipalId;

            var issuedAtUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();

            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, identityId.ToString()),
                new Claim(ClaimTypes.Email, email),
                new Claim(ClaimTypes.Role, roleName),
                new Claim("UserType", userType),
                new Claim("OrganizationId", organizationId.ToString()),
                new Claim(ClaimTypes.Name,name),
                new Claim("OrgName", orgName),
                new Claim(JwtRegisteredClaimNames.Iat, issuedAtUnix, ClaimValueTypes.Integer64)
            };


            var permissionsRoleId = internalUser?.RoleId ?? dataPrincipal?.RoleId;
            var userPermissions = await _tenantRepository.GetPermissionsByRoleIdAsync(permissionsRoleId);
            if (userPermissions != null && userPermissions.Any())
            {
                foreach (var systemName in userPermissions)
                {
                    claims.Add(new Claim("Permission", systemName));
                }
            }

            if (internalUser?.OrgUnitId.HasValue == true && internalUser.OrgUnitId.Value != Guid.Empty)
            {
                claims.Add(new Claim("OrgUnitId", internalUser.OrgUnitId.Value.ToString()));
            }

            var securityKey = _configuration["JwtSettings:SecurityKey"];
            if (string.IsNullOrEmpty(securityKey)) return (false, string.Empty, "Server Configuration Error: JWT Key is missing.");

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(securityKey));
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

            double expiryDays = 7;
            if (double.TryParse(_configuration["JwtSettings:ExpiryInDays"], out double parsedExpiry) && parsedExpiry > 0)
            {
                expiryDays = parsedExpiry;
            }
            var expiry = DateTime.UtcNow.AddDays(expiryDays);

            var token = new JwtSecurityToken(
                issuer: _configuration["JwtSettings:Issuer"],
                audience: _configuration["JwtSettings:Audience"],
                claims: claims,
                expires: expiry,
                signingCredentials: creds
            );

            var tokenString = new JwtSecurityTokenHandler().WriteToken(token);

            if (internalUser != null)
            {
                internalUser.LastLoginDate = DateTime.UtcNow;
                internalUser.LastLoginIP = loginIp;
                await _tenantRepository.UpdateUserAsync(internalUser);
            }

            await _auditService.RecordAuthenticationEventAsync(
                identityId,
                organizationId,
                email,
                roleName,
                loginIp,
                "Login");

            return (true, tokenString, string.Empty);
        }

        public async Task<List<RoleDropdownDto>> GetRolesForDropdownAsync(Guid organizationId)
        {
            return await _tenantRepository.GetRolesForDropdownAsync(organizationId);
        }

        private async Task<(bool IsValid, string ErrorMessage)> ValidateCredentialsAsync(string email, string password)
        {
            var user = await _tenantRepository.GetUserByEmailAsync(email);

            var isLegacyDataPrincipalUser =
                user?.UserRole?.Name.Equals("DataPrincipal", StringComparison.OrdinalIgnoreCase) == true;

            bool userPasswordOk = false;
            bool userNeedsRehash = false;
            if (user != null && !isLegacyDataPrincipalUser)
            {
                userPasswordOk = PasswordHelper.Verify(user.PasswordHash, password, out userNeedsRehash);
            }

            if (user != null && userPasswordOk)
            {
                if (!user.IsActive)
                    return (false, "Account is disabled");

                if (!await _tenantRepository.IsOrganizationActiveAsync(user.OrganizationId))
                    return (false, "Organization account is disabled");

                if (userNeedsRehash)
                {
                    user.PasswordHash = PasswordHelper.Hash(password);
                    await _tenantRepository.UpdateUserAsync(user);
                }

                return (true, string.Empty);
            }

            var dataPrincipal = await _tenantRepository.GetDataPrincipalByEmailAsync(email);

            bool dpPasswordOk = false;
            bool dpNeedsRehash = false;
            if (dataPrincipal != null)
            {
                dpPasswordOk = PasswordHelper.Verify(dataPrincipal.PasswordHash, password, out dpNeedsRehash);
            }

            if (dataPrincipal == null || !dpPasswordOk)
                return (false, "Invalid email or password");

            if (!await _tenantRepository.IsOrganizationActiveAsync(dataPrincipal.OrganizationId))
                return (false, "Organization account is disabled");

            if (dpNeedsRehash)
            {
                dataPrincipal.PasswordHash = PasswordHelper.Hash(password);
                await _tenantRepository.UpdateDataPrincipalAsync(dataPrincipal);
            }

            return (true, string.Empty);
        }

        private static string GetRegistrationOtpCacheKey(string email) => $"REGISTRATION_OTP_{email.ToLowerInvariant()}";

        private static string GetPendingRegistrationCacheKey(string email) => $"PENDING_REGISTRATION_{email.ToLowerInvariant()}";

        public async Task<(bool IsSuccess, string Message)> SendForgotPasswordOtpAsync(ForgotPasswordDto request)
        {
            const string genericMessage = "If an active account exists with this email address, a password reset OTP has been sent.";
            var normalizedEmail = request.Email.Trim();

            var user = await _tenantRepository.GetUserByEmailAsync(normalizedEmail);
            var isLegacyDataPrincipalUser =
                user?.UserRole?.Name.Equals("DataPrincipal", StringComparison.OrdinalIgnoreCase) == true;

            Guid? organizationId = null;
            bool isAccountActive = false;

            if (user != null && !isLegacyDataPrincipalUser)
            {
                isAccountActive = user.IsActive;
                organizationId = user.OrganizationId;
            }
            else
            {
                var dp = await _tenantRepository.GetDataPrincipalByEmailAsync(normalizedEmail);
                if (dp != null)
                {
                    isAccountActive = true; 
                    organizationId = dp.OrganizationId;
                }
            }

            if (!isAccountActive || !organizationId.HasValue || !await _tenantRepository.IsOrganizationActiveAsync(organizationId.Value))
            {
                return (true, genericMessage);
            }

            var otp = RandomNumberGenerator.GetInt32(100000, 999999).ToString();
            var cacheKey = GetForgotOtpCacheKey(normalizedEmail);

            _cache.Set(cacheKey, otp, TimeSpan.FromMinutes(10));
            await _emailService.SendPasswordResetOtpEmailAsync(normalizedEmail, otp);

            return (true, genericMessage);
        }


        public async Task<(bool IsSuccess, string Message)> ResetPasswordAsync(ResetPasswordDto request, string? clientIp)
        {
            var normalizedEmail = request.Email.Trim();
            var cacheKey = GetForgotOtpCacheKey(normalizedEmail);

            if (IsForgotOtpLockedOut(normalizedEmail, out int remainingMinutes))
                return (false, $"Too many invalid OTP attempts. Try again in {remainingMinutes} minute(s).");

            if (!_cache.TryGetValue(cacheKey, out string? cachedOtp))
                return (false, "Invalid or expired OTP.");

            if (!string.Equals(cachedOtp, request.Otp.Trim(), StringComparison.Ordinal))
            {
                var (isLockedNow, remainingAttempts) = RecordForgotOtpFailedAttempt(normalizedEmail);
                if (isLockedNow)
                    return (false, $"Too many invalid OTP attempts. Password reset is locked for {(int)LockoutDuration.TotalMinutes} minutes.");

                return (false, $"Invalid or expired OTP. {remainingAttempts} attempt(s) remaining before lockout.");
            }

            _cache.Remove(cacheKey);
            ClearForgotOtpFailedAttempts(normalizedEmail);

            var user = await _tenantRepository.GetUserByEmailAsync(normalizedEmail);
            var isLegacyDataPrincipalUser =
                user?.UserRole?.Name.Equals("DataPrincipal", StringComparison.OrdinalIgnoreCase) == true;

            var newPasswordHash = PasswordHelper.Hash(request.NewPassword);

            if (user != null && !isLegacyDataPrincipalUser)
            {
                if (!user.IsActive)
                    return (false, "Account is disabled.");

                if (!await _tenantRepository.IsOrganizationActiveAsync(user.OrganizationId))
                    return (false, "Organization account is disabled.");

                user.PasswordHash = newPasswordHash;
                user.UpdatedAt = DateTime.UtcNow;
                await _tenantRepository.UpdateUserAsync(user);

                await _auditService.RecordAuthenticationEventAsync(
                    user.UserId,
                    user.OrganizationId,
                    user.Email,
                    user.UserRole?.Name ?? "InternalUser",
                    clientIp,
                    "PasswordReset");

                return (true, "Password reset successful. You can now log in with your new password.");
            }

            var dataPrincipal = await _tenantRepository.GetDataPrincipalByEmailAsync(normalizedEmail);
            if (dataPrincipal == null)
                return (false, "Account not found.");

            if (!await _tenantRepository.IsOrganizationActiveAsync(dataPrincipal.OrganizationId))
                return (false, "Organization account is disabled.");

            dataPrincipal.PasswordHash = newPasswordHash;
            await _tenantRepository.UpdateDataPrincipalAsync(dataPrincipal);

            await _auditService.RecordAuthenticationEventAsync(
                dataPrincipal.DataPrincipalId,
                dataPrincipal.OrganizationId,
                dataPrincipal.Email ?? normalizedEmail,
                dataPrincipal.Role?.Name ?? "DataPrincipal",
                clientIp,
                "PasswordReset");

            return (true, "Password reset successful. You can now log in with your new password.");
        }

        private static string GetForgotOtpCacheKey(string email) => $"FORGOT_OTP_{email.ToLowerInvariant()}";

        private static string GetForgotOtpFailedAttemptsCacheKey(string email) => $"FORGOT_OTP_FAIL_{email.ToLowerInvariant()}";

        private static string GetForgotOtpLockCacheKey(string email) => $"FORGOT_OTP_LOCK_{email.ToLowerInvariant()}";

        private bool IsForgotOtpLockedOut(string normalizedEmail, out int remainingMinutes)
        {
            var lockKey = GetForgotOtpLockCacheKey(normalizedEmail);
            if (_cache.TryGetValue(lockKey, out DateTime lockedUntilUtc) && lockedUntilUtc > DateTime.UtcNow)
            {
                remainingMinutes = Math.Max(1, (int)Math.Ceiling((lockedUntilUtc - DateTime.UtcNow).TotalMinutes));
                return true;
            }

            remainingMinutes = 0;
            return false;
        }

        private (bool IsLockedNow, int RemainingAttempts) RecordForgotOtpFailedAttempt(string normalizedEmail)
        {
            var failKey = GetForgotOtpFailedAttemptsCacheKey(normalizedEmail);
            var lockKey = GetForgotOtpLockCacheKey(normalizedEmail);
            int attempts = _cache.TryGetValue(failKey, out int current) ? current + 1 : 1;

            if (attempts >= MaxFailedAttempts)
            {
                _cache.Set(lockKey, DateTime.UtcNow.Add(LockoutDuration), LockoutDuration);
                _cache.Remove(failKey);
                return (true, 0);
            }

            _cache.Set(failKey, attempts, LockoutDuration);
            return (false, MaxFailedAttempts - attempts);
        }

        private void ClearForgotOtpFailedAttempts(string normalizedEmail)
        {
            _cache.Remove(GetForgotOtpFailedAttemptsCacheKey(normalizedEmail));
            _cache.Remove(GetForgotOtpLockCacheKey(normalizedEmail));
        }


        private bool IsAccountLockedOut(string normalizedEmail, out int remainingMinutes)
        {
            var lockKey = $"AUTH_LOCK_{normalizedEmail.ToLowerInvariant()}";
            if (_cache.TryGetValue(lockKey, out DateTime lockedUntilUtc) && lockedUntilUtc > DateTime.UtcNow)
            {
                remainingMinutes = Math.Max(1, (int)Math.Ceiling((lockedUntilUtc - DateTime.UtcNow).TotalMinutes));
                return true;
            }

            remainingMinutes = 0;
            return false;
        }

        private (bool IsLockedNow, int RemainingAttempts) RecordFailedAttempt(string normalizedEmail)
        {
            var lower = normalizedEmail.ToLowerInvariant();
            var failKey = $"AUTH_FAIL_{lower}";
            var lockKey = $"AUTH_LOCK_{lower}";

            int attempts = _cache.TryGetValue(failKey, out int current) ? current + 1 : 1;

            if (attempts >= MaxFailedAttempts)
            {
                _cache.Set(lockKey, DateTime.UtcNow.Add(LockoutDuration), LockoutDuration);
                _cache.Remove(failKey);
                return (true, 0);
            }

            _cache.Set(failKey, attempts, LockoutDuration);
            return (false, MaxFailedAttempts - attempts);
        }
        private void ClearFailedAttempts(string normalizedEmail)
        {
            var lower = normalizedEmail.ToLowerInvariant();
            _cache.Remove($"AUTH_FAIL_{lower}");
            _cache.Remove($"AUTH_LOCK_{lower}");
        }

    }
}