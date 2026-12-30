using PrivacyGuard.Helpers;
using PrivacyGuard.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PrivacyGuard.Data
{
    public static class DataSeeder
    {
        public static void Initialize(ApplicationDbContext context)
        {
            // 1. 🟢 SEED PERMISSIONS
            if (!context.Permissions.Any())
            {
                var permissions = new List<Permission>
                {
                    // Module 1: User & Role Management (Settings)
                    new Permission { ModuleName = "User & Role Management", ActionName = "View Users", SystemName = "Users.View" },
                    new Permission { ModuleName = "User & Role Management", ActionName = "Add New User", SystemName = "Users.Create" },
                    new Permission { ModuleName = "User & Role Management", ActionName = "Edit User Status", SystemName = "Users.Edit" },
                    new Permission { ModuleName = "User & Role Management", ActionName = "Manage Roles & Permissions", SystemName = "Roles.Manage" },

                    // Module 2: DPIA Management
                    new Permission { ModuleName = "DPIA Management", ActionName = "View DPIA Records", SystemName = "DPIA.View" },
                    new Permission { ModuleName = "DPIA Management", ActionName = "Create New DPIA", SystemName = "DPIA.Create" },
                    new Permission { ModuleName = "DPIA Management", ActionName = "Approve / Reject DPIA", SystemName = "DPIA.Approve" },

                    // Module 3 & 14 & 15: Privacy & Grievance Requests
                    new Permission { ModuleName = "Privacy Requests", ActionName = "View Requests", SystemName = "PrivacyRequest.View" },
                    new Permission { ModuleName = "Privacy Requests", ActionName = "Resolve Requests", SystemName = "PrivacyRequest.Resolve" },
                    new Permission { ModuleName = "Privacy Requests", ActionName = "Manage Requests", SystemName = "PrivacyRequest.Manage" },
                    new Permission { ModuleName = "Privacy Requests", ActionName = "Create Own Requests", SystemName = "PrivacyRequest.CreatePublic" },
                    new Permission { ModuleName = "Privacy Requests", ActionName = "Read Own Requests", SystemName = "PrivacyRequest.ReadPublic" },

                    // Module 4: Consent Management
                    new Permission { ModuleName = "Consent Management", ActionName = "View Consent Records", SystemName = "Consent.View" },
                    new Permission { ModuleName = "Consent Management", ActionName = "Manage Consent Records", SystemName = "Consent.Manage" },
                    new Permission { ModuleName = "Consent Management", ActionName = "Read Own Consents", SystemName = "Consent.ReadPublic" },
                    new Permission { ModuleName = "Consent Management", ActionName = "Give or Withdraw Consent", SystemName = "Consent.CreatePublic" },
                    
                    // Module 5: Data Inventory
                    new Permission { ModuleName = "Data Inventory", ActionName = "View Inventory", SystemName = "DataInventory.View" },
                    new Permission { ModuleName = "Data Inventory", ActionName = "Manage Inventory", SystemName = "DataInventory.Manage" },

                    // Module 6: Grievance Management
                    new Permission { ModuleName = "Grievance Management", ActionName = "View Grievances", SystemName = "Grievances.View" },
                    new Permission { ModuleName = "Grievance Management", ActionName = "Manage Grievances", SystemName = "Grievances.Manage" },

                    // Module 7: Breach Management
                    new Permission { ModuleName = "Breach Management", ActionName = "View Breaches", SystemName = "Breaches.View" },
                    new Permission { ModuleName = "Breach Management", ActionName = "Manage Breaches", SystemName = "Breaches.Manage" },

                    // Module 8: Campaign Management
                    new Permission { ModuleName = "Campaign Management", ActionName = "View Campaigns", SystemName = "Campaigns.View" },
                    new Permission { ModuleName = "Campaign Management", ActionName = "Create Campaigns", SystemName = "Campaigns.Create" },

                    // Audit & Notice Templates
                    new Permission { ModuleName = "Audit Management", ActionName = "Audit View", SystemName = "Audit.View" },
                    new Permission { ModuleName = "Audit Management", ActionName = "Audit Manage", SystemName = "Audit.Manage" },
                    new Permission { ModuleName = "Notice Template", ActionName = "Notice Template View", SystemName = "NoticeTemplates.View" },
                    new Permission { ModuleName = "Notice Template", ActionName = "Notice Template Manage", SystemName = "NoticeTemplates.Manage" },
                    new Permission { ModuleName = "Notice Template", ActionName = "Read Public Notices", SystemName = "Notice.ReadPublic" },
                    
                    // Module 9: Organization & OrgUnit Management
                    new Permission { ModuleName = "Organization", ActionName = "Organization View", SystemName = "OrgUnit.View" },
                    new Permission { ModuleName = "Organization", ActionName = "Organization Manage", SystemName = "OrgUnit.Manage" },
                    
                    // Module 10: Retention Policy Management
                    new Permission { ModuleName = "Retention Policy Management", ActionName = "View Retention Policies", SystemName = "RetentionPolicy.View" },
                    new Permission { ModuleName = "Retention Policy Management", ActionName = "Manage Retention Policies", SystemName = "RetentionPolicy.Manage" },

                    // Module 11: Data Principal Management
                    new Permission { ModuleName = "Data Principal", ActionName = "View Data Principals", SystemName = "DataPrincipal.View" },
                    new Permission { ModuleName = "Data Principal", ActionName = "Manage Data Principals", SystemName = "DataPrincipal.Manage" },


                    new Permission { ModuleName = "Rules and Acts", ActionName = "Manage Rules", SystemName = "Rules.Manage"},

                    new Permission { ModuleName = "Notices", ActionName = "View Notices", SystemName = "Notices.View" },
                    new Permission { ModuleName = "Notices", ActionName = "Create Notices", SystemName = "Notices.Create" },
                    new Permission { ModuleName = "Notices", ActionName = "Update Notices", SystemName = "Notices.Update" },
                    new Permission { ModuleName = "Notices", ActionName = "Publish Notices", SystemName = "Notices.Publish" }
                };

                context.Permissions.AddRange(permissions);
                context.SaveChanges();
            }

            // Existing DBs par bhi naye Multi-DB Connector permissions ensure karo
            EnsureConnectorPermissions(context);
            EnsureVendorPermissions(context);
            EnsureTrainingPermissions(context);
            EnsureDataSharingPermissions(context);


            // Agar organization pehle se hai, toh aage ka data seed mat karo
            if (context.Organizations.Any()) return;

            // 2. 🟢 SEED ORGANIZATION
            var orgId = Guid.NewGuid();
            var org = new Organization
            {
                OrganizationId = orgId,
                Name = "Mahavitaran",
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            context.Organizations.Add(org);

            // 3. 🟢 SEED ROLES
            var adminRoleId = Guid.NewGuid();
            var staffRoleId = Guid.NewGuid();
            var userRoleId = Guid.NewGuid();

            context.Roles.AddRange(
                new Role { Id = adminRoleId, OrganizationId = orgId, Name = "SystemAdmin", Description = "Full System Access", CreatedAt = DateTime.UtcNow },
                new Role { Id = staffRoleId, OrganizationId = orgId, Name = "Staff", Description = "Handles Grievances and Breaches", CreatedAt = DateTime.UtcNow },
                new Role { Id = userRoleId, OrganizationId = orgId, Name = "DataPrincipal", Description = "Normal Users / Citizens", CreatedAt = DateTime.UtcNow }
            );

            // 4. 🟢 SEED 10 USERS
            var adminId = Guid.NewGuid();
            var staff1Id = Guid.NewGuid();
            var user1Id = Guid.NewGuid();
            var dummyHash = "dummyhash";

            context.Users.AddRange(
                new User { UserId = adminId, OrganizationId = orgId, ReferenceId = "EMP-ADMIN01", FullName = "Smt. Anjali Deshpande", Email = "anjali@mahavitaran.in", Department = "DPO", RoleId = adminRoleId, PasswordHash = dummyHash, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
                new User { UserId = staff1Id, OrganizationId = orgId, ReferenceId = "EMP-STAFF01", FullName = "Rahul Kulkarni", Email = "rahul@mahavitaran.in", Department = "Support", RoleId = staffRoleId, PasswordHash = dummyHash, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
                new User { UserId = Guid.NewGuid(), OrganizationId = orgId, ReferenceId = "EMP-STAFF02", FullName = "Sneha Jadhav", Email = "sneha@mahavitaran.in", Department = "Compliance", RoleId = staffRoleId, PasswordHash = dummyHash, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
                new User { UserId = user1Id, OrganizationId = orgId, ReferenceId = "MSD-7GADEHTJ", FullName = "Amit Sharma", Email = "amit@user.com", RoleId = userRoleId, PasswordHash = dummyHash, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
                new User { UserId = Guid.NewGuid(), OrganizationId = orgId, ReferenceId = "MSD-3S99X4MF", FullName = "Priya Singh", Email = "priya@user.com", RoleId = userRoleId, PasswordHash = dummyHash, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
                new User { UserId = Guid.NewGuid(), OrganizationId = orgId, ReferenceId = "MSD-CAMSVD2E", FullName = "Karan Patel", Email = "karan@user.com", RoleId = userRoleId, PasswordHash = dummyHash, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
                new User { UserId = Guid.NewGuid(), OrganizationId = orgId, ReferenceId = "MSD-2SB98FFH", FullName = "Ravi Kumar", Email = "ravi@user.com", RoleId = userRoleId, PasswordHash = dummyHash, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
                new User { UserId = Guid.NewGuid(), OrganizationId = orgId, ReferenceId = "MSD-BBSH64GS", FullName = "Neha Verma", Email = "neha@user.com", RoleId = userRoleId, PasswordHash = dummyHash, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
                new User { UserId = Guid.NewGuid(), OrganizationId = orgId, ReferenceId = "MSD-A5F9R25M", FullName = "Vikas Gupta", Email = "vikas@user.com", RoleId = userRoleId, PasswordHash = dummyHash, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow },
                new User { UserId = Guid.NewGuid(), OrganizationId = orgId, ReferenceId = "MSD-H5M6SHA", FullName = "Pooja Joshi", Email = "pooja@user.com", RoleId = userRoleId, PasswordHash = dummyHash, IsActive = true, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow }
            );
            context.SaveChanges();

            // 5. 🟢 SEED ROLE PERMISSIONS (Fixed Order)
            var allPermissionsList = context.Permissions.ToList();

            // A. Admin ko saari permissions
            foreach (var perm in allPermissionsList)
            {
                context.RolePermissions.Add(new RolePermission { Id = Guid.NewGuid(), RoleId = adminRoleId, PermissionId = perm.Id });
            }

            // B. Staff ko specific permissions (Grievances & Breaches)
            var staffPerms = allPermissionsList.Where(p => p.SystemName.StartsWith("Grievances") || p.SystemName.StartsWith("Breaches")).ToList();
            foreach (var perm in staffPerms)
            {
                context.RolePermissions.Add(new RolePermission { Id = Guid.NewGuid(), RoleId = staffRoleId, PermissionId = perm.Id });
            }

            // C. Data Principal ko sirf Public permissions
            var publicPermissionNames = new List<string> { "Notice.ReadPublic", "PrivacyRequest.CreatePublic", "PrivacyRequest.ReadPublic", "Consent.ReadPublic", "Consent.CreatePublic" };
            var publicPermissions = allPermissionsList.Where(p => publicPermissionNames.Contains(p.SystemName)).ToList();
            foreach (var perm in publicPermissions)
            {
                context.RolePermissions.Add(new RolePermission { Id = Guid.NewGuid(), RoleId = userRoleId, PermissionId = perm.Id });
            }

            context.SaveChanges();

            // 6. 🟢 DUMMY GRIEVANCE TICKET & MESSAGES
            var grievanceId = Guid.NewGuid();
            var grievance = new Grievance
            {
                Id = grievanceId,
                OrganizationId = orgId,
                DataPrincipalId = user1Id,
                ReferenceId = "GRV-20261026-1234",
                Subject = "My medical data was shared without consent",
                Description = "I found out my data is visible to an unauthorized portal.",
                Category = "Data Leak",
                Status = "Open",
                Severity = "High",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            context.Grievances.Add(grievance);

            context.GrievanceMessages.AddRange(
                new GrievanceMessage { Id = Guid.NewGuid(), GrievanceId = grievanceId, SenderId = user1Id, MessageText = "Please help, my data is leaked.", IsInternal = false, CreatedAt = DateTime.UtcNow.AddHours(-2) },
                new GrievanceMessage { Id = Guid.NewGuid(), GrievanceId = grievanceId, SenderId = staff1Id, MessageText = "We are looking into this urgently.", IsInternal = false, CreatedAt = DateTime.UtcNow.AddHours(-1) },
                new GrievanceMessage { Id = Guid.NewGuid(), GrievanceId = grievanceId, SenderId = adminId, MessageText = "Internal Note: Escalate this to DPO immediately. Possible breach.", IsInternal = true, CreatedAt = DateTime.UtcNow }
            );

            // 7. 🟢 BAAKI PURANA DUMMY DATA
            var inventoryId = Guid.NewGuid();
            context.DataInventories.Add(new DataInventory { DataInventoryId = inventoryId, OrganizationId = orgId, Name = "Patient Medical Records", DataCategory = "Health Data", Purpose = "Treatment & Diagnosis", Status = "Active", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow });

            context.Campaigns.Add(new Campaign { CampaignId = Guid.NewGuid(), OrganizationId = orgId, Title = "New Health Data Policy 2026", CampaignType = "Awareness", TargetRole = "All", Status = "Active", StartDate = DateTime.UtcNow.AddDays(-5), EndDate = DateTime.UtcNow.AddDays(15), CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, DataInventoryId = inventoryId });

            var dummyPrincipalId = Guid.NewGuid();
            if (!context.DataPrincipals.Any())
            {
                context.DataPrincipals.Add(new DataPrincipal
                {
                    DataPrincipalId = dummyPrincipalId,
                    OrganizationId = orgId,
                    ReferenceId = "PSD-DUMMY-001",
                    FullName = "Amit Dummy",
                    Email = "amit@dummy.com",
                    Mobile = "9999999999",
                    Class = "adult",
                    PreferredLocale = "en-IN",
                    CreatedAt = DateTime.UtcNow
                });
                context.SaveChanges();
            }
            else
            {
                dummyPrincipalId = context.DataPrincipals.First().DataPrincipalId;
            }

            context.ConsentRecords.Add(new ConsentRecord
            {
                ConsentRecordId = Guid.NewGuid(),
                OrganizationId = orgId,
                DataPrincipalId = dummyPrincipalId,
                OverallStatus = ConsentStatus.Granted,
                CreatedAt = DateTime.UtcNow
            });

            context.PrivacyRequests.AddRange(
                new PrivacyRequest { RequestId = Guid.NewGuid(), OrganizationId = orgId, DataPrincipalId = dummyPrincipalId, ReferenceId = "DSR-2026-0001", RequestType = PrivacyRequestType.Erasure, RequestDetails = "Please delete my old X-Ray reports", Status = PrivacyRequestStatus.Submitted, CreatedAt = DateTime.UtcNow.AddDays(-2) },
                new PrivacyRequest { RequestId = Guid.NewGuid(), OrganizationId = orgId, DataPrincipalId = dummyPrincipalId, ReferenceId = "DSR-2026-0002", RequestType = PrivacyRequestType.Access, RequestDetails = "I need my complete medical history", Status = PrivacyRequestStatus.Submitted, CreatedAt = DateTime.UtcNow.AddDays(-28) }
            );

            context.DataBreachIncidents.Add(new DataBreachIncident { Id = Guid.NewGuid(), OrganizationId = orgId, Title = "Unauthorized Access to Lab Results", Description = "An intern accessed reports without permission.", Severity = "High", IncidentDate = DateTime.UtcNow.AddDays(-3), DiscoveryDate = DateTime.UtcNow.AddDays(-2), EstimatedAffectedRecords = 150, Status = "Open", CreatedAt = DateTime.UtcNow });
            context.SaveChanges();

            // 8. 🟢 SEED RETENTION POLICY & METRICS DATA
            if (!context.RetentionPolicies.Any())
            {
                var policyId = Guid.NewGuid();
                context.RetentionPolicies.Add(new RetentionPolicy
                {
                    PolicyId = policyId,
                    OrganizationId = orgId,
                    PolicyName = "Standard Inactive User Policy",
                    Description = "Anonymize users older than 30 days",
                    RetentionPeriodInDays = 30,
                    TriggerEvent = "DataCreatedDate",
                    ActionType = "Anonymize",
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                });

                context.DataPrincipals.AddRange(
                    new DataPrincipal { DataPrincipalId = Guid.NewGuid(), OrganizationId = orgId, ReferenceId = "PSD-OVERDUE-01", FullName = "Overdue User", Email = "overdue@test.com", Mobile = "1111111111", Class = "adult", PreferredLocale = "en-IN", CreatedAt = DateTime.UtcNow.AddDays(-35) },
                    new DataPrincipal { DataPrincipalId = Guid.NewGuid(), OrganizationId = orgId, ReferenceId = "PSD-QUEUE-01", FullName = "Queue User", Email = "queue@test.com", Mobile = "2222222222", Class = "adult", PreferredLocale = "en-IN", CreatedAt = DateTime.UtcNow.AddDays(-25) }
                );

                context.SaveChanges();
            }

            // 9. 🟢 SEED NOTICE TEMPLATE & PUBLISHED NOTICE
            if (!context.Notices.Any())
            {
                var templateId = Guid.NewGuid();
                var noticeId = Guid.NewGuid();

                context.NoticeTemplates.Add(new NoticeTemplate
                {
                    Id = templateId,
                    OrganizationId = orgId,
                    Code = "PRIV-2026",
                    Name = "Standard DPDP Privacy Policy",
                    Description = "Default privacy notice for all new users.",
                    PurposesJson = "[\"Service Delivery\", \"Analytics\"]",
                    LogoUrl = "/images/default-logo.png",
                    PrimaryColor = "#0F62FE",
                    Layout = "Standard",
                    CreatedAt = DateTime.UtcNow
                });

                context.Notices.Add(new Notice
                {
                    Id = noticeId,
                    OrganizationId = orgId,
                    NoticeTemplateId = templateId,
                    Code = "PRIV-2026",
                    Status = "Published",
                    Version = 1,
                    Sha256Hash = "dummy-hash-1234567890abcdef",
                    PurposesJson = "[\"Service Delivery\", \"Analytics\"]",
                    Layout = "Standard",
                    PrimaryColor = "#0F62FE",
                    LogoUrl = "/images/default-logo.png",
                    CreatedAt = DateTime.UtcNow,
                    PublishedAt = DateTime.UtcNow
                });

                context.NoticeTranslations.AddRange(
                    new NoticeTranslation { Id = Guid.NewGuid(), NoticeId = noticeId, LanguageCode = "en", Title = "Privacy Notice", Summary = "We collect your data to provide better services.", IsTranslated = true },
                    new NoticeTranslation { Id = Guid.NewGuid(), NoticeId = noticeId, LanguageCode = "hi", Title = "गोपनीयता सूचना", Summary = "हम बेहतर सेवाएं प्रदान करने के लिए आपका डेटा एकत्र करते हैं।", IsTranslated = true }
                );

                context.SaveChanges();
            }
        }

        // Purane plain text passwords ko ek baar me hash karta hai (hashed ho chuke ko chhoda jata hai)
        public static void HashLegacyPasswords(ApplicationDbContext context)
        {
            var legacyUsers = context.Users
                .Where(u => u.PasswordHash != null && u.PasswordHash != "" && !u.PasswordHash.StartsWith("PBKDF2$"))
                .ToList();
            foreach (var u in legacyUsers)
                u.PasswordHash = PrivacyGuard.Helpers.PasswordHelper.Hash(u.PasswordHash);

            var legacyPrincipals = context.DataPrincipals
                .Where(dp => dp.PasswordHash != null && dp.PasswordHash != "" && !dp.PasswordHash.StartsWith("PBKDF2$"))
                .ToList();
            foreach (var dp in legacyPrincipals)
                dp.PasswordHash = PrivacyGuard.Helpers.PasswordHelper.Hash(dp.PasswordHash!);

            if (legacyUsers.Count + legacyPrincipals.Count > 0)
                context.SaveChanges();
        }

        public static void EnsureConnectorPermissions(ApplicationDbContext context)
        {
            var wanted = new List<Permission>
            {
                new() { ModuleName = "Multi-DB Connector", ActionName = "View Data Sources",       SystemName = "DataSource.View" },
                new() { ModuleName = "Multi-DB Connector", ActionName = "Manage Data Sources",     SystemName = "DataSource.Manage" },
                new() { ModuleName = "Multi-DB Connector", ActionName = "Manage Schema Mappings",  SystemName = "Mapping.Manage" },
                new() { ModuleName = "Multi-DB Connector", ActionName = "Approve Mapping Versions", SystemName = "Mapping.Approve" },
                new() { ModuleName = "Multi-DB Connector", ActionName = "Manage Identity Links",   SystemName = "IdentityMap.Manage" },
                new() { ModuleName = "Multi-DB Connector", ActionName = "View Compliance Jobs",    SystemName = "ComplianceJob.View" },
                new() { ModuleName = "Multi-DB Connector", ActionName = "Run Compliance Jobs",     SystemName = "ComplianceJob.Run" },
                new() { ModuleName = "Multi-DB Connector", ActionName = "Approve Compliance Jobs", SystemName = "ComplianceJob.Approve" },
                new() { ModuleName = "Data Ingestion",     ActionName = "View Ingestion Jobs",     SystemName = "Ingestion.View" },
                new() { ModuleName = "Data Ingestion",     ActionName = "Manage Ingestion",        SystemName = "Ingestion.Manage" },
            };

            var wantedNames = wanted.Select(w => w.SystemName).ToList();
            var existing = context.Permissions
                .Where(p => wantedNames.Contains(p.SystemName))
                .Select(p => p.SystemName)
                .ToHashSet();

            var toAdd = wanted.Where(w => !existing.Contains(w.SystemName)).ToList();
            if (toAdd.Count > 0)
            {
                context.Permissions.AddRange(toAdd);
                context.SaveChanges();
            }

            // Existing SuperAdmin / SystemAdmin roles ko bhi naye permissions do, approval wali chhod kar
            // (default off). SuperAdmin ne khud on ki ho to yahan se hatti nahi: ye method sirf jodta hai.
            var superWanted = wantedNames.Where(n => !RoleGuard.IsApprovalPermission(n)).ToList();
            var permIds = context.Permissions
                .Where(p => superWanted.Contains(p.SystemName))
                .Select(p => p.Id)
                .ToList();

            var superRoleIds = context.Roles
                .Where(r => r.Name == "SuperAdmin" || r.Name == "SystemAdmin")
                .Select(r => r.Id)
                .ToList();

            foreach (var roleId in superRoleIds)
            {
                var have = context.RolePermissions
                    .Where(rp => rp.RoleId == roleId && permIds.Contains(rp.PermissionId))
                    .Select(rp => rp.PermissionId)
                    .ToHashSet();

                foreach (var pid in permIds.Where(id => !have.Contains(id)))
                {
                    context.RolePermissions.Add(new RolePermission
                    {
                        Id = Guid.NewGuid(),
                        RoleId = roleId,
                        PermissionId = pid
                    });
                }
            }

            context.SaveChanges();
        }

        /// <summary>
        /// DeputyDPO role ab nahi hai. Pichhle version ne har organization mein ek "DeputyDPO" role banaya tha:
        /// jis DeputyDPO role par koi user nahi hai, use (uski permissions ke saath) hata do.
        /// Kisi user ko wo role mila hua hai to role nahi hatta: SuperAdmin pehle us user ko doosra role de.
        /// Har startup par chalta hai; kuch na mile to kuch nahi karta.
        /// </summary>
        public static void RemoveUnusedDeputyDpoRoles(ApplicationDbContext context)
        {
            var deputyRoleIds = context.Roles
                .Where(r => r.Name == "DeputyDPO")
                .Select(r => r.Id)
                .ToList();
            if (deputyRoleIds.Count == 0) return;

            var inUse = context.Users
                .Where(u => u.RoleId != null && deputyRoleIds.Contains(u.RoleId.Value))
                .Select(u => u.RoleId!.Value)
                .Distinct()
                .ToHashSet();
            inUse.UnionWith(context.DataPrincipals
                .Where(p => p.RoleId != null && deputyRoleIds.Contains(p.RoleId.Value))
                .Select(p => p.RoleId!.Value)
                .Distinct());

            var removable = deputyRoleIds.Where(id => !inUse.Contains(id)).ToList();
            if (removable.Count == 0) return;

            context.RolePermissions.RemoveRange(context.RolePermissions.Where(rp => removable.Contains(rp.RoleId)));
            context.Roles.RemoveRange(context.Roles.Where(r => removable.Contains(r.Id)));
            context.SaveChanges();
        }

        /// <summary>
        /// Bulk Import was replaced by CSV upload inside Data Ingestion (permissions Ingestion.View / Ingestion.Manage).
        /// Its two permissions no longer guard anything, so they are taken off every role and deleted.
        /// </summary>
        public static void RemoveBulkImportPermissions(ApplicationDbContext context)
        {
            var old = new[] { "Import.View", "Import.Manage" };
            var ids = context.Permissions.Where(p => old.Contains(p.SystemName)).Select(p => p.Id).ToList();
            if (ids.Count == 0) return;

            context.RolePermissions.RemoveRange(context.RolePermissions.Where(rp => ids.Contains(rp.PermissionId)));
            context.Permissions.RemoveRange(context.Permissions.Where(p => ids.Contains(p.Id)));
            context.SaveChanges();
        }

        /// <summary>
        /// Kavach only reads organisation databases. Saved write logins are deleted. A source that had only a
        /// write login keeps it as its read login, and its test shows "this login can change data" until the
        /// admin enters a read-only login.
        /// </summary>
        public static void RemoveWriteLogins(ApplicationDbContext context)
        {
            var sources = context.DataSourceConfigs
                .Where(d => d.EncryptedExecutionConnStr != null || d.ExecutionUsername != null)
                .ToList();
            if (sources.Count == 0) return;

            foreach (var d in sources)
            {
                if (string.IsNullOrWhiteSpace(d.EncryptedDiscoveryConnStr) && !string.IsNullOrWhiteSpace(d.EncryptedExecutionConnStr))
                {
                    d.EncryptedDiscoveryConnStr = d.EncryptedExecutionConnStr;
                    d.DiscoveryUsername ??= d.ExecutionUsername;
                    d.DiscoveryLoginCanWrite = true;
                }
                d.EncryptedExecutionConnStr = null;
                d.ExecutionUsername = null;
            }
            context.SaveChanges();
        }

        public static void EnsureConsentPublicPermissions(ApplicationDbContext context)
        {
            var wanted = new List<Permission>
        {
            new() { ModuleName = "Consent Management", ActionName = "Read Own Consents",        SystemName = "Consent.ReadPublic" },
            new() { ModuleName = "Consent Management", ActionName = "Give or Withdraw Consent", SystemName = "Consent.CreatePublic" }
        };

            var wantedNames = wanted.Select(w => w.SystemName).ToList();
            var existing = context.Permissions
                .Where(p => wantedNames.Contains(p.SystemName))
                .Select(p => p.SystemName)
                .ToHashSet();

            var toAdd = wanted.Where(w => !existing.Contains(w.SystemName)).ToList();
            if (toAdd.Count > 0)
            {
                context.Permissions.AddRange(toAdd);
                context.SaveChanges();
            }

            var permIds = context.Permissions
                .Where(p => wantedNames.Contains(p.SystemName))
                .Select(p => p.Id)
                .ToList();

            if (permIds.Count == 0) return;

            // Har organization ke DataPrincipal (aur SuperAdmin / SystemAdmin) roles ko map karo
            var targetRoleIds = context.Roles
                .Where(r => r.Name == "DataPrincipal" || r.Name == "SuperAdmin" || r.Name == "SystemAdmin")
                .Select(r => r.Id)
                .ToList();

            foreach (var roleId in targetRoleIds)
            {
                var have = context.RolePermissions
                    .Where(rp => rp.RoleId == roleId && permIds.Contains(rp.PermissionId))
                    .Select(rp => rp.PermissionId)
                    .ToHashSet();

                foreach (var pid in permIds.Where(id => !have.Contains(id)))
                {
                    context.RolePermissions.Add(new RolePermission
                    {
                        Id = Guid.NewGuid(),
                        RoleId = roleId,
                        PermissionId = pid
                    });
                }
            }

            context.SaveChanges();
        }
        public static void EnsureVendorPermissions(ApplicationDbContext context)
        {
            var wanted = new List<Permission>
        {
            new() { ModuleName = "Vendor Governance", ActionName = "View Vendors",            SystemName = "Vendor.View" },
            new() { ModuleName = "Vendor Governance", ActionName = "Manage Vendors",          SystemName = "Vendor.Manage" },
            new() { ModuleName = "Vendor Governance", ActionName = "Approve Vendors & Risks", SystemName = "Vendor.Approve" },
            new() { ModuleName = "Vendor Governance", ActionName = "Offboard Vendors",        SystemName = "Vendor.Offboard" },
        };

            var wantedNames = wanted.Select(w => w.SystemName).ToList();
            var existing = context.Permissions
                .Where(p => wantedNames.Contains(p.SystemName))
                .Select(p => p.SystemName)
                .ToHashSet();

            var toAdd = wanted.Where(w => !existing.Contains(w.SystemName)).ToList();
            if (toAdd.Count > 0)
            {
                context.Permissions.AddRange(toAdd);
                context.SaveChanges();
            }

            var permIds = context.Permissions
                .Where(p => wantedNames.Contains(p.SystemName))
                .Select(p => p.Id)
                .ToList();

            var adminRoleIds = context.Roles
                .Where(r => r.Name == "SuperAdmin" || r.Name == "SystemAdmin" || r.Name == "DPO")
                .Select(r => r.Id)
                .ToList();

            foreach (var roleId in adminRoleIds)
            {
                var have = context.RolePermissions
                    .Where(rp => rp.RoleId == roleId && permIds.Contains(rp.PermissionId))
                    .Select(rp => rp.PermissionId)
                    .ToHashSet();

                foreach (var pid in permIds.Where(id => !have.Contains(id)))
                {
                    context.RolePermissions.Add(new RolePermission
                    {
                        Id = Guid.NewGuid(),
                        RoleId = roleId,
                        PermissionId = pid
                    });
                }
            }
            context.SaveChanges();
        }
        // ========================================
        // PRIVACY TRAINING & AWARENESS PERMISSIONS
        // ========================================

        public static void EnsureTrainingPermissions(ApplicationDbContext context)
        {
            var wanted = new List<Permission>
    {
        new()
        {
            ModuleName = "Privacy Training & Awareness",
            ActionName = "View Training Courses",
            SystemName = "Training.View"
        },
        new()
        {
            ModuleName = "Privacy Training & Awareness",
            ActionName = "Manage Training Courses",
            SystemName = "Training.Manage"
        }
    };

            // 1. Check existing permissions
            var wantedNames = wanted
                .Select(w => w.SystemName)
                .ToList();

            var existing = context.Permissions
                .Where(p => wantedNames.Contains(p.SystemName))
                .Select(p => p.SystemName)
                .ToHashSet();

            // 2. Add missing permissions
            var toAdd = wanted
                .Where(w => !existing.Contains(w.SystemName))
                .ToList();

            if (toAdd.Count > 0)
            {
                context.Permissions.AddRange(toAdd);
                context.SaveChanges();
            }

            // 3. Get permission IDs
            var permIds = context.Permissions
                .Where(p => wantedNames.Contains(p.SystemName))
                .Select(p => p.Id)
                .ToList();

            if (permIds.Count == 0)
                return;

            // 4. Get Admin and DPO roles
            var adminRoleIds = context.Roles
                .Where(r =>
                    r.Name == "SuperAdmin" ||
                    r.Name == "SystemAdmin" ||
                    r.Name == "DPO")
                .Select(r => r.Id)
                .ToList();

            // 5. Assign permissions without duplicates
            foreach (var roleId in adminRoleIds)
            {
                var have = context.RolePermissions
                    .Where(rp =>
                        rp.RoleId == roleId &&
                        permIds.Contains(rp.PermissionId))
                    .Select(rp => rp.PermissionId)
                    .ToHashSet();

                foreach (var pid in permIds.Where(id => !have.Contains(id)))
                {
                    context.RolePermissions.Add(new RolePermission
                    {
                        Id = Guid.NewGuid(),
                        RoleId = roleId,
                        PermissionId = pid
                    });
                }
            }

            context.SaveChanges();
        }

        public static void EnsureDataSharingPermissions(ApplicationDbContext context)
        {
            var wanted = new List<Permission>
    {
        new() { ModuleName = "Data Sharing & Disclosure", ActionName = "View Sharing Requests & Register", SystemName = "DataSharing.View" },
        new() { ModuleName = "Data Sharing & Disclosure", ActionName = "Create & Minimize Sharing Requests", SystemName = "DataSharing.Manage" },
        new() { ModuleName = "Data Sharing & Disclosure", ActionName = "Approve / Reject Sharing Requests", SystemName = "DataSharing.Approve" },
        new() { ModuleName = "Data Sharing & Disclosure", ActionName = "Execute Disclosure & Record Evidence", SystemName = "DataSharing.Disclose" }
    };

            var wantedNames = wanted.Select(w => w.SystemName).ToList();
            var existing = context.Permissions
                .Where(p => wantedNames.Contains(p.SystemName))
                .Select(p => p.SystemName)
                .ToHashSet();

            var toAdd = wanted.Where(w => !existing.Contains(w.SystemName)).ToList();
            if (toAdd.Count > 0)
            {
                context.Permissions.AddRange(toAdd);
                context.SaveChanges();
            }

            var permIds = context.Permissions
                .Where(p => wantedNames.Contains(p.SystemName))
                .Select(p => p.Id)
                .ToList();

            var adminRoleIds = context.Roles
                .Where(r => r.Name == "SuperAdmin" || r.Name == "SystemAdmin")
                .Select(r => r.Id)
                .ToList();

            foreach (var roleId in adminRoleIds)
            {
                var have = context.RolePermissions
                    .Where(rp => rp.RoleId == roleId && permIds.Contains(rp.PermissionId))
                    .Select(rp => rp.PermissionId)
                    .ToHashSet();

                foreach (var pid in permIds.Where(id => !have.Contains(id)))
                {
                    context.RolePermissions.Add(new RolePermission
                    {
                        Id = Guid.NewGuid(),
                        RoleId = roleId,
                        PermissionId = pid
                    });
                }
            }

            context.SaveChanges();
        }
    }
}