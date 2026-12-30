using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using PrivacyGuard.Helpers;
using PrivacyGuard.Models;
using System.Data;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PrivacyGuard.Data
{
    public class ApplicationDbContext : DbContext
    {
        private readonly IHttpContextAccessor _httpContextAccessor;

        private static readonly HashSet<string> SensitiveAuditProperties = new(StringComparer.OrdinalIgnoreCase)
        {
            nameof(DataPrincipal.FullName),
            nameof(DataPrincipal.DisplayName),
            nameof(DataPrincipal.Email),
            nameof(DataPrincipal.Mobile),
            nameof(DataPrincipal.ConsumerNo),
            nameof(ProviderCredential.EncryptedSecret),
            nameof(DataSourceConfig.EncryptedApiBridgeSecret),
            nameof(ApiBridgeRequest.EncryptedResultData),
            nameof(DataPrincipal.DateOfBirth),
            nameof(DataPrincipal.PasswordHash),
            nameof(PrincipalIdentifier.Value),
            nameof(PrincipalIdentityMap.EncryptedExternalKey),
            nameof(DataSourceConfig.EncryptedDiscoveryConnStr),
            nameof(DataSourceConfig.EncryptedExecutionConnStr)
        };

        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options, IHttpContextAccessor httpContextAccessor) : base(options)
        {
            _httpContextAccessor = httpContextAccessor;
        }

        public async Task RecordAuthenticationEventAsync(
            Guid userId,
            Guid organizationId,
            string actorEmail,
            string actorRole,
            string? ipAddress,
            string action,
            CancellationToken cancellationToken = default)
        {
            if (action is not ("Login" or "Logout" or "PasswordReset"))
            {
                throw new ArgumentException("Authentication audit action must be Login, Logout, or PasswordReset.", nameof(action));
            }

            var transaction = Database.CurrentTransaction;
            var ownsTransaction = transaction == null;

            if (ownsTransaction)
            {
                transaction = await Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            }

            try
            {
                var timestamp = DateTime.UtcNow;
                var auditLog = new AuditLog
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    OrganizationId = organizationId,
                    ActorEmail = actorEmail,
                    ActorRole = actorRole,
                    IpAddress = ipAddress ?? "Unknown",
                    TableName = "Authentication",
                    ActionType = $"authentication.{action.ToLowerInvariant()}",
                    PrimaryKey = JsonSerializer.Serialize(new { UserId = userId }),
                    NewValues = JsonSerializer.Serialize(new
                    {
                        UserId = userId,
                        ActorEmail = actorEmail,
                        ActorRole = actorRole,
                        IpAddress = ipAddress ?? "Unknown",
                        Timestamp = timestamp
                    }),
                    Outcome = "Success",
                    Timestamp = timestamp
                };

                ApplyHashChaining(auditLog, new Dictionary<Guid, AuditLog>());
                AuditLogs.Add(auditLog);
                await base.SaveChangesAsync(cancellationToken);

                if (ownsTransaction)
                {
                    await transaction!.CommitAsync(cancellationToken);
                }
            }
            catch
            {
                if (ownsTransaction)
                {
                    await transaction!.RollbackAsync(cancellationToken);
                }

                throw;
            }
            finally
            {
                if (ownsTransaction)
                {
                    await transaction!.DisposeAsync();
                }
            }
        }

        private static readonly HashSet<string> ImportAuditActions = new(StringComparer.Ordinal)
        {
            "Started", "Staged", "Executing", "Completed", "CompletedWithErrors", "Failed"
        };

        public async Task RecordImportEventAsync(
            Guid? userId,
            Guid organizationId,
            string action,
            Guid importId,
            object details,
            string outcome,
            CancellationToken cancellationToken = default)
        {
            if (!ImportAuditActions.Contains(action))
                throw new ArgumentException("Unsupported import audit action.", nameof(action));
            if (outcome is not ("Success" or "Partial" or "Failure"))
                throw new ArgumentException("Import audit outcome must be Success, Partial, or Failure.", nameof(outcome));

            var transaction = Database.CurrentTransaction;
            var ownsTransaction = transaction == null;

            if (ownsTransaction)
                transaction = await Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

            try
            {
                var user = _httpContextAccessor.HttpContext?.User;
                var log = new AuditLog
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    OrganizationId = organizationId,
                    ActorEmail = user?.FindFirst(ClaimTypes.Email)?.Value ?? "System",
                    ActorRole = user?.FindFirst(ClaimTypes.Role)?.Value ?? "System",
                    IpAddress = _httpContextAccessor.HttpContext?.Connection?.RemoteIpAddress?.ToString() ?? "System",
                    TableName = "DataImports",
                    ActionType = $"data_import.{action.ToLowerInvariant()}",
                    PrimaryKey = JsonSerializer.Serialize(new { ImportId = importId }),
                    NewValues = JsonSerializer.Serialize(details),
                    Outcome = outcome,
                    Timestamp = DateTime.UtcNow
                };

                ApplyHashChaining(log, new Dictionary<Guid, AuditLog>());
                AuditLogs.Add(log);
                await base.SaveChangesAsync(cancellationToken);

                if (ownsTransaction)
                    await transaction!.CommitAsync(cancellationToken);
            }
            catch
            {
                if (ownsTransaction)
                    await transaction!.RollbackAsync(cancellationToken);
                throw;
            }
            finally
            {
                if (ownsTransaction)
                    await transaction!.DisposeAsync();
            }
        }

        // Personal data ya legal evidence ki file kisne, kab download ki: hash chain mein ek entry.
        private static readonly HashSet<string> ComplianceAuditActions = new(StringComparer.Ordinal)
        {
            "DsarExportDownloaded",
            "ErasureCertificateDownloaded"
        };

        public async Task RecordComplianceEventAsync(
            Guid? userId,
            Guid organizationId,
            string actorEmail,
            string actorRole,
            string? ipAddress,
            string action,
            Guid complianceJobId,
            object details,
            CancellationToken cancellationToken = default)
        {
            if (!ComplianceAuditActions.Contains(action))
            {
                throw new ArgumentException("Compliance audit action must be DsarExportDownloaded or ErasureCertificateDownloaded.", nameof(action));
            }

            var transaction = Database.CurrentTransaction;
            var ownsTransaction = transaction == null;

            if (ownsTransaction)
            {
                transaction = await Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            }

            try
            {
                var timestamp = DateTime.UtcNow;
                var auditLog = new AuditLog
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    OrganizationId = organizationId,
                    ActorEmail = actorEmail,
                    ActorRole = actorRole,
                    IpAddress = ipAddress ?? "Unknown",
                    TableName = "ComplianceJobs",
                    ActionType = action == "DsarExportDownloaded"
                        ? "compliance.dsar_export_downloaded"
                        : "compliance.erasure_certificate_downloaded",
                    PrimaryKey = JsonSerializer.Serialize(new { Id = complianceJobId }),
                    NewValues = JsonSerializer.Serialize(details),
                    Outcome = "Success",
                    Timestamp = timestamp
                };

                ApplyHashChaining(auditLog, new Dictionary<Guid, AuditLog>());
                AuditLogs.Add(auditLog);
                await base.SaveChangesAsync(cancellationToken);

                if (ownsTransaction)
                {
                    await transaction!.CommitAsync(cancellationToken);
                }
            }
            catch
            {
                if (ownsTransaction)
                {
                    await transaction!.RollbackAsync(cancellationToken);
                }

                throw;
            }
            finally
            {
                if (ownsTransaction)
                {
                    await transaction!.DisposeAsync();
                }
            }
        }

        public DbSet<Organization> Organizations { get; set; }
        public DbSet<User> Users { get; set; }
        public DbSet<PrivacyRequest> PrivacyRequests { get; set; }
        public DbSet<AuditLog> AuditLogs { get; set; }
        public DbSet<DataInventory> DataInventories { get; set; }
        public DbSet<DataBreachIncident> DataBreachIncidents { get; set; }
        public DbSet<CampaignResponse> CampaignResponses { get; set; }
        public DbSet<Campaign> Campaigns { get; set; }
        public DbSet<DpiaRecord> DpiaRecords { get; set; }
        public DbSet<OrgUnit> OrgUnits { get; set; }
        public DbSet<Role> Roles { get; set; }
        public DbSet<Permission> Permissions { get; set; }
        public DbSet<RolePermission> RolePermissions { get; set; }
        public DbSet<Grievance> Grievances { get; set; }
        public DbSet<GrievanceMessage> GrievanceMessages { get; set; }
        public DbSet<DataPrincipal> DataPrincipals { get; set; }
        public DbSet<PrincipalIdentifier> PrincipalIdentifiers { get; set; }
        public DbSet<ConsentPurpose> ConsentPurposes { get; set; }
        public DbSet<ConsentRecord> ConsentRecords { get; set; }
        public DbSet<ConsentDetail> ConsentDetails { get; set; }
        public DbSet<DataCategory> DataCategories { get; set; }
        public DbSet<DataProcessor> DataProcessors { get; set; }
        public DbSet<ConsentPurposeDataCategory> ConsentPurposeDataCategories { get; set; }
        public DbSet<ConsentPurposeDataProcessor> ConsentPurposeDataProcessors { get; set; }
        public DbSet<NoticeTemplate> NoticeTemplates { get; set; }
        public DbSet<Notice> Notices { get; set; }
        public DbSet<NoticeTranslation> NoticeTranslations { get; set; }
        public DbSet<CampaignAudienceMapping> CampaignAudienceMappings { get; set; }
        public DbSet<CampaignAudienceGroup> CampaignAudienceGroups { get; set; }
        public DbSet<CampaignAudienceGroupMember> CampaignAudienceGroupMembers { get; set; }
        public DbSet<RetentionPolicy> RetentionPolicies { get; set; }
        public DbSet<ReportJob> ReportJobs { get; set; }
        public DbSet<GeneratedReport> GeneratedReports { get; set; }
        public DbSet<RuleAndAct> RulesAndActs { get; set; }

        // Multi-DB Connector & DPDP Compliance Execution DbSets
        public DbSet<DataSourceConfig> DataSourceConfigs { get; set; }
        public DbSet<SchemaFieldMapping> SchemaFieldMappings { get; set; }
        public DbSet<TableScope> TableScopes { get; set; }
        public DbSet<ColumnSuggestion> ColumnSuggestions { get; set; }
        public DbSet<MappingVersion> MappingVersions { get; set; }
        public DbSet<SyncRun> SyncRuns { get; set; }
        public DbSet<Notification> Notifications { get; set; }
        public DbSet<SchemaDriftFinding> SchemaDriftFindings { get; set; }
        public DbSet<PrincipalIdentityMap> PrincipalIdentityMaps { get; set; }
        public DbSet<ApiBridgeRequest> ApiBridgeRequests { get; set; }
        public DbSet<LegalHoldRecord> LegalHoldRecords { get; set; }
        public DbSet<ComplianceJob> ComplianceJobs { get; set; }
        public DbSet<ComplianceJobStep> ComplianceJobSteps { get; set; }

        // High-volume ingestion (staging pipeline, webhook, on-prem agent)
        public DbSet<ProviderCredential> ProviderCredentials { get; set; }
        public DbSet<IngestionJobRecord> IngestionJobRecords { get; set; }
        public DbSet<PolicyEvaluationLog> PolicyEvaluationLogs { get; set; }
        public DbSet<ConsentWithdrawalDispatch> ConsentWithdrawalDispatches { get; set; }

        // Vendor and Third-Party Processor Governance
        public DbSet<VendorRiskAssessment> VendorRiskAssessments { get; set; }
        public DbSet<SubProcessor> SubProcessors { get; set; }
        public DbSet<VendorContract> VendorContracts { get; set; }
        public DbSet<VendorReview> VendorReviews { get; set; }
        public DbSet<VendorOffboarding> VendorOffboardings { get; set; }
        // Privacy Training & Awareness Management
        public DbSet<TrainingCourse> TrainingCourses { get; set; }
        public DbSet<TrainingAssignment> TrainingAssignments { get; set; }
        public DbSet<TrainingProgress> TrainingProgresses { get; set; }
        public DbSet<TrainingQuiz> TrainingQuizzes { get; set; }
        public DbSet<TrainingAttempt> TrainingAttempts { get; set; }
        public DbSet<TrainingCertificate> TrainingCertificates { get; set; }

        // Data Sharing and Disclosure Management
        public DbSet<DataSharingRequest> DataSharingRequests { get; set; }
        public DbSet<SharingApproval> SharingApprovals { get; set; }
        public DbSet<DisclosureRecord> DisclosureRecords { get; set; }
        public DbSet<DisclosureEvidence> DisclosureEvidences { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<ConsentWithdrawalDispatch>()
            .HasOne(d => d.DataSource)
            .WithMany()
            .HasForeignKey(d => d.DataSourceId)
            .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<RuleAndAct>()
                .HasIndex(r => r.OrganizationId);

            modelBuilder.Entity<DataInventory>()
                .HasOne(d => d.Organization)
                .WithMany()
                .HasForeignKey(d => d.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<OrgUnit>()
                .HasOne<OrgUnit>()
                .WithMany()
                .HasForeignKey(o => o.ParentId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            foreach (var relationship in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetForeignKeys()))
            {
                relationship.DeleteBehavior = DeleteBehavior.Restrict;
            }

            modelBuilder.Entity<NoticeTranslation>()
                .HasOne(nt => nt.Notice)
                .WithMany(n => n.Translations)
                .HasForeignKey(nt => nt.NoticeId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<GrievanceMessage>()
                .HasOne(message => message.Grievance)
                .WithMany(grievance => grievance.Messages)
                .HasForeignKey(message => message.GrievanceId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<GrievanceMessage>()
                .HasOne(message => message.Sender)
                .WithMany()
                .HasForeignKey(message => message.SenderId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<GrievanceMessage>()
                .HasOne(message => message.SenderDataPrincipal)
                .WithMany()
                .HasForeignKey(message => message.SenderDataPrincipalId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<GrievanceMessage>()
                .ToTable(table => table.HasCheckConstraint(
                    "CK_GrievanceMessages_ExactlyOneSender",
                    "([SenderId] IS NOT NULL AND [SenderDataPrincipalId] IS NULL) OR ([SenderId] IS NULL AND [SenderDataPrincipalId] IS NOT NULL)"));

            // Unique database index on OrganizationId + UnitCode
            modelBuilder.Entity<PrivacyGuard.Models.OrgUnit>()
                .HasIndex(o => new { o.OrganizationId, o.UnitCode })
                .IsUnique();

            modelBuilder.Entity<ConsentPurposeDataCategory>()
                .HasKey(pc => new { pc.ConsentPurposeId, pc.DataCategoryId });

            modelBuilder.Entity<ConsentPurposeDataProcessor>()
                .HasKey(pp => new { pp.ConsentPurposeId, pp.DataProcessorId });

            modelBuilder.Entity<CampaignAudienceGroupMember>()
                .HasOne(member => member.Group)
                .WithMany(group => group.Members)
                .HasForeignKey(member => member.GroupId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<CampaignAudienceGroup>()
                .HasIndex(group => new { group.OrganizationId, group.Name })
                .IsUnique();

            modelBuilder.Entity<CampaignAudienceGroupMember>()
                .HasIndex(member => new { member.GroupId, member.MemberId, member.UserType })
                .IsUnique();

            modelBuilder.Entity<AuditLog>()
                .HasIndex(log => new { log.OrganizationId, log.SequenceNumber })
                .HasFilter("[OrganizationId] IS NOT NULL")
                .IsUnique();

            modelBuilder.Entity<AuditLog>()
                .HasIndex(log => log.SequenceNumber)
                .HasFilter("[OrganizationId] IS NULL")
                .IsUnique();

            // Multi-DB Connector configurations & indexes
            modelBuilder.Entity<DataSourceConfig>()
                .HasIndex(ds => new { ds.OrganizationId, ds.SourceName });

            modelBuilder.Entity<DataSourceConfig>()
                .HasIndex(ds => new { ds.OrganizationId, ds.OrgUnitId });

            modelBuilder.Entity<SchemaFieldMapping>()
                .HasIndex(m => new { m.OrganizationId, m.DataSourceId, m.IsActive });

            // Step 2: table inventory. One row per table per source; decisions survive re-scans.
            modelBuilder.Entity<TableScope>()
                .HasIndex(t => new { t.DataSourceId, t.SchemaName, t.TableName })
                .IsUnique();

            modelBuilder.Entity<TableScope>()
                .HasIndex(t => new { t.OrganizationId, t.DataSourceId, t.Decision });

            modelBuilder.Entity<TableScope>()
                .HasOne(t => t.DataSource)
                .WithMany()
                .HasForeignKey(t => t.DataSourceId)
                .OnDelete(DeleteBehavior.Cascade);

            // Step 3: column suggestions. One row per column per source.
            modelBuilder.Entity<ColumnSuggestion>()
                .HasIndex(s => new { s.DataSourceId, s.SchemaName, s.TableName, s.ColumnName })
                .IsUnique();

            modelBuilder.Entity<ColumnSuggestion>()
                .HasIndex(s => new { s.OrganizationId, s.DataSourceId, s.Status, s.Tier });

            modelBuilder.Entity<ColumnSuggestion>()
                .HasOne(s => s.TableScope)
                .WithMany()
                .HasForeignKey(s => s.TableScopeId)
                .OnDelete(DeleteBehavior.Cascade);

            // Step 4: mapping versions. Numbers are unique per source; at most one Approved and one
            // PendingApproval version per source (Status 1 = Approved, 0 = PendingApproval).
            modelBuilder.Entity<MappingVersion>()
                .HasIndex(v => new { v.DataSourceId, v.VersionNumber })
                .IsUnique();

            modelBuilder.Entity<MappingVersion>()
                .HasIndex(v => new { v.OrganizationId, v.DataSourceId, v.Status });

            // Named indexes: two indexes on the same column need their own names in EF Core.
            modelBuilder.Entity<MappingVersion>()
                .HasIndex(v => v.DataSourceId, "IX_MappingVersions_OneApprovedPerSource")
                .HasFilter("[Status] = 1")
                .IsUnique();

            modelBuilder.Entity<MappingVersion>()
                .HasIndex(v => v.DataSourceId, "IX_MappingVersions_OnePendingPerSource")
                .HasFilter("[Status] = 0")
                .IsUnique();

            // Approval history must outlive any change to the source, so no cascade.
            modelBuilder.Entity<MappingVersion>()
                .HasOne(v => v.DataSource)
                .WithMany()
                .HasForeignKey(v => v.DataSourceId)
                .OnDelete(DeleteBehavior.Restrict);

            // In-app notifications: a person's inbox is read by recipient, newest first.
            modelBuilder.Entity<Notification>()
                .HasIndex(n => new { n.RecipientUserId, n.IsRead, n.CreatedAtUtc });

            modelBuilder.Entity<Notification>()
                .HasIndex(n => new { n.OrganizationId, n.RelatedEntityType, n.RelatedEntityId });

            // Step 5: sync history and drift findings. A finding is one row per difference (its fingerprint
            // includes the approved version), so a sync updates it instead of adding a duplicate.
            modelBuilder.Entity<SyncRun>()
                .HasIndex(r => new { r.DataSourceId, r.StartedAtUtc });

            modelBuilder.Entity<SyncRun>()
                .HasOne<DataSourceConfig>()
                .WithMany()
                .HasForeignKey(r => r.DataSourceId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<SchemaDriftFinding>()
                .HasIndex(f => new { f.DataSourceId, f.Fingerprint })
                .IsUnique();

            modelBuilder.Entity<SchemaDriftFinding>()
                .HasIndex(f => new { f.OrganizationId, f.DataSourceId, f.Status, f.Severity });

            modelBuilder.Entity<SchemaDriftFinding>()
                .HasOne<DataSourceConfig>()
                .WithMany()
                .HasForeignKey(f => f.DataSourceId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<SchemaFieldMapping>()
                .HasIndex(m => new { m.DataSourceId, m.SchemaName, m.TableName, m.ColumnName })
                .IsUnique();

            modelBuilder.Entity<PrincipalIdentityMap>()
                .HasIndex(p => new { p.OrganizationId, p.DataSourceId, p.ExternalKeyHmacHash })
                .IsUnique();

            modelBuilder.Entity<PrincipalIdentityMap>()
                .HasIndex(p => new { p.OrganizationId, p.DataPrincipalId });

            modelBuilder.Entity<LegalHoldRecord>()
                .HasIndex(h => new { h.OrganizationId, h.DataPrincipalId, h.IsActive });

            modelBuilder.Entity<ComplianceJob>()
                .HasIndex(j => j.IdempotencyKey)
                .IsUnique();

            modelBuilder.Entity<ComplianceJob>()
                .HasIndex(j => new { j.Status, j.NextAttemptAtUtc, j.LockedUntilUtc });

            modelBuilder.Entity<ComplianceJobStep>()
                .HasIndex(s => new { s.ComplianceJobId, s.DataSourceId })
                .IsUnique();

            // Ingestion: a source key is found through PrincipalIdentityMaps (per data source); a person from another
            // source is found by (organisation, e-mail) or (organisation, mobile).
            // Not unique on purpose: two people may share an e-mail or a phone (siblings, a parent's number).
            modelBuilder.Entity<DataPrincipal>()
                .HasIndex(p => new { p.OrganizationId, p.Mobile })
                .HasDatabaseName("IX_DataPrincipals_Org_Mobile");

            modelBuilder.Entity<DataPrincipal>()
                .HasIndex(p => new { p.OrganizationId, p.Email })
                .HasDatabaseName("IX_DataPrincipals_Org_Email");

            modelBuilder.Entity<ProviderCredential>()
                .HasIndex(c => c.KeyId)
                .IsUnique();

            modelBuilder.Entity<ProviderCredential>()
                .HasIndex(c => c.OrganizationId);

            // Data sources are only switched off, never deleted: Restrict keeps a key from losing its source.
            modelBuilder.Entity<ProviderCredential>()
                .HasOne(c => c.DataSource)
                .WithMany()
                .HasForeignKey(c => c.DataSourceId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<IngestionJobRecord>()
                .HasIndex(r => new { r.OrganizationId, r.CreatedAtUtc });

            // Lists are shown newest first per organisation; without these SQL Server sorts the whole table.
            modelBuilder.Entity<DataPrincipal>()
                .HasIndex(p => new { p.OrganizationId, p.CreatedAt })
                .HasDatabaseName("IX_DataPrincipals_Org_CreatedAt");

            modelBuilder.Entity<DataPrincipal>()
                .HasIndex(p => new { p.OrganizationId, p.ReferenceId })
                .HasDatabaseName("IX_DataPrincipals_Org_ReferenceId");

            modelBuilder.Entity<ConsentRecord>()
                .HasIndex(c => new { c.OrganizationId, c.CreatedAt })
                .HasDatabaseName("IX_ConsentRecords_Org_CreatedAt");

            modelBuilder.Entity<Grievance>()
                .HasIndex(g => new { g.OrganizationId, g.CreatedAt })
                .HasDatabaseName("IX_Grievances_Org_CreatedAt");

            modelBuilder.Entity<PrivacyRequest>()
                .HasIndex(r => new { r.OrganizationId, r.CreatedAt })
                .HasDatabaseName("IX_PrivacyRequests_Org_CreatedAt");

            modelBuilder.Entity<DataBreachIncident>()
                .HasIndex(b => new { b.OrganizationId, b.CreatedAt })
                .HasDatabaseName("IX_DataBreachIncidents_Org_CreatedAt");

            modelBuilder.Entity<ComplianceJob>()
                .HasIndex(j => new { j.OrganizationId, j.CreatedAtUtc })
                .HasDatabaseName("IX_ComplianceJobs_Org_CreatedAt");

            // A privacy request's page lists the jobs started from it.
            modelBuilder.Entity<ComplianceJob>()
                .HasIndex(j => new { j.OrganizationId, j.SourceRequestId })
                .HasDatabaseName("IX_ComplianceJobs_Org_SourceRequest");

            // Ingestion looks people up by (Kind, Value) for every batch; without this it scans the whole table.
            modelBuilder.Entity<PrincipalIdentifier>()
                .HasIndex(i => new { i.Kind, i.Value })
                .IncludeProperties(i => i.DataPrincipalId)
                .HasDatabaseName("IX_PrincipalIdentifiers_Kind_Value");

            modelBuilder.Entity<ApiBridgeRequest>()
                .HasIndex(r => new { r.ComplianceJobStepId, r.SentAtUtc });

            modelBuilder.Entity<PolicyEvaluationLog>()
                .HasIndex(e => new { e.OrganizationId, e.DataPrincipalId, e.EvaluatedAtUtc });

            modelBuilder.Entity<ConsentWithdrawalDispatch>()
                .HasIndex(d => d.EventId)
                .IsUnique();

            modelBuilder.Entity<ConsentWithdrawalDispatch>()
                .HasIndex(d => new { d.Status, d.NextAttemptAtUtc });

            modelBuilder.Entity<ConsentWithdrawalDispatch>()
                .HasIndex(d => new { d.OrganizationId, d.ConsentRecordId });

            // Vendor & Third-Party Processor Governance indexes
            modelBuilder.Entity<DataProcessor>()
                .HasIndex(p => new { p.OrganizationId, p.LifecycleStatus });

            modelBuilder.Entity<VendorRiskAssessment>()
                .HasIndex(a => new { a.OrganizationId, a.DataProcessorId, a.Status });

            modelBuilder.Entity<SubProcessor>()
                .HasIndex(sp => new { sp.OrganizationId, sp.ParentDataProcessorId });

            modelBuilder.Entity<VendorContract>()
                .HasIndex(vc => new { vc.OrganizationId, vc.Status, vc.ExpiryDateUtc });

            modelBuilder.Entity<VendorReview>()
                .HasIndex(vr => new { vr.OrganizationId, vr.Status, vr.ScheduledDateUtc });

            modelBuilder.Entity<VendorOffboarding>()
                .HasIndex(vo => new { vo.OrganizationId, vo.DataProcessorId, vo.Status });

            // ========================================
            // PRIVACY TRAINING & AWARENESS MANAGEMENT
            // ========================================

            // 1. Training Course
            modelBuilder.Entity<TrainingCourse>()
                .HasOne<Organization>()
                .WithMany()
                .HasForeignKey(c => c.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingCourse>()
                .HasOne(c => c.TargetRole)
                .WithMany()
                .HasForeignKey(c => c.TargetRoleId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingCourse>()
                .HasOne(c => c.CreatedByUser)
                .WithMany()
                .HasForeignKey(c => c.CreatedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingCourse>()
                .HasIndex(c => new
                {
                    c.OrganizationId,
                    c.Title,
                    c.Version
                })
                .IsUnique();

            modelBuilder.Entity<TrainingCourse>()
                .HasIndex(c => new
                {
                    c.OrganizationId,
                    c.Status,
                    c.IsMandatory
                });


            // 2. Training Assignment
            modelBuilder.Entity<TrainingAssignment>()
                .HasOne<Organization>()
                .WithMany()
                .HasForeignKey(a => a.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingAssignment>()
                .HasOne(a => a.TrainingCourse)
                .WithMany(c => c.Assignments)
                .HasForeignKey(a => a.TrainingCourseId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingAssignment>()
                .HasOne(a => a.AssignedUser)
                .WithMany()
                .HasForeignKey(a => a.AssignedUserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingAssignment>()
                .HasOne(a => a.AssignedByUser)
                .WithMany()
                .HasForeignKey(a => a.AssignedByUserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingAssignment>()
                .HasIndex(a => new
                {
                    a.OrganizationId,
                    a.TrainingCourseId,
                    a.AssignedUserId
                })
                .IsUnique();

            modelBuilder.Entity<TrainingAssignment>()
                .HasIndex(a => new
                {
                    a.OrganizationId,
                    a.AssignedUserId,
                    a.Status,
                    a.DueDateUtc
                });


            // 3. Training Progress
            modelBuilder.Entity<TrainingProgress>()
                .HasOne<Organization>()
                .WithMany()
                .HasForeignKey(p => p.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingProgress>()
                .HasOne(p => p.TrainingAssignment)
                .WithOne(a => a.Progress)
                .HasForeignKey<TrainingProgress>(p => p.TrainingAssignmentId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingProgress>()
                .HasIndex(p => new
                {
                    p.OrganizationId,
                    p.TrainingAssignmentId
                })
                .IsUnique();


            // 4. Training Quiz
            modelBuilder.Entity<TrainingQuiz>()
                .HasOne<Organization>()
                .WithMany()
                .HasForeignKey(q => q.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingQuiz>()
                .HasOne(q => q.TrainingCourse)
                .WithMany(c => c.Quizzes)
                .HasForeignKey(q => q.TrainingCourseId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingQuiz>()
                .HasIndex(q => new
                {
                    q.OrganizationId,
                    q.TrainingCourseId,
                    q.IsActive
                });


            // 5. Training Attempt
            modelBuilder.Entity<TrainingAttempt>()
                .HasOne<Organization>()
                .WithMany()
                .HasForeignKey(a => a.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingAttempt>()
                .HasOne(a => a.TrainingQuiz)
                .WithMany(q => q.Attempts)
                .HasForeignKey(a => a.TrainingQuizId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingAttempt>()
                .HasOne(a => a.TrainingAssignment)
                .WithMany()
                .HasForeignKey(a => a.TrainingAssignmentId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingAttempt>()
                .HasOne(a => a.User)
                .WithMany()
                .HasForeignKey(a => a.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingAttempt>()
                .HasIndex(a => new
                {
                    a.OrganizationId,
                    a.TrainingQuizId,
                    a.TrainingAssignmentId,
                    a.AttemptNumber
                })
                .IsUnique();

            // 6. Training Certificate
            modelBuilder.Entity<TrainingCertificate>()
                .HasOne<Organization>()
                .WithMany()
                .HasForeignKey(c => c.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingCertificate>()
                .HasOne(c => c.TrainingAssignment)
                .WithMany()
                .HasForeignKey(c => c.TrainingAssignmentId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingCertificate>()
                .HasOne(c => c.TrainingCourse)
                .WithMany()
                .HasForeignKey(c => c.TrainingCourseId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingCertificate>()
                .HasOne(c => c.User)
                .WithMany()
                .HasForeignKey(c => c.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<TrainingCertificate>()
                .HasIndex(c => c.TrainingAssignmentId)
                .IsUnique();

            modelBuilder.Entity<TrainingCertificate>()
                .HasIndex(c => new
                {
                    c.OrganizationId,
                    c.CertificateNumber
                })
                .IsUnique();

            modelBuilder.Entity<TrainingCertificate>()
                .HasIndex(c => new
                {
                    c.OrganizationId,
                    c.VerificationCode
                })
                .IsUnique();

            // Data Sharing & Disclosure Management indexes & relationships
            modelBuilder.Entity<DataSharingRequest>(entity =>
            {
                entity.HasIndex(r => new { r.OrganizationId, r.ReferenceNumber }).IsUnique();
                entity.HasIndex(r => new { r.OrganizationId, r.Status, r.CreatedAtUtc });
            });

            modelBuilder.Entity<SharingApproval>(entity =>
            {
                entity.HasIndex(a => new { a.OrganizationId, a.DataSharingRequestId, a.StageOrder });
                entity.HasOne(a => a.DataSharingRequest)
                      .WithMany(r => r.Approvals)
                      .HasForeignKey(a => a.DataSharingRequestId)
                      .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<DisclosureRecord>(entity =>
            {
                entity.HasIndex(d => new { d.OrganizationId, d.DisclosureReference }).IsUnique();
                entity.HasIndex(d => new { d.OrganizationId, d.SharingType, d.DisclosedAtUtc });
                entity.HasOne(d => d.DataSharingRequest)
                      .WithMany(r => r.Disclosures)
                      .HasForeignKey(d => d.DataSharingRequestId)
                      .OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<DisclosureEvidence>(entity =>
            {
                entity.HasIndex(e => new { e.OrganizationId, e.DataSharingRequestId });
                entity.HasOne(e => e.DisclosureRecord)
                      .WithOne(d => d.Evidence)
                      .HasForeignKey<DisclosureEvidence>(e => e.DisclosureRecordId)
                      .OnDelete(DeleteBehavior.Restrict);
            });
        }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            var transaction = Database.CurrentTransaction;
            var ownsTransaction = transaction == null;

            if (ownsTransaction)
            {
                // Read committed is enough: the audit chain is guarded by its own per-organisation lock
                // (LockAuditChain). Serializable range-locked every table a save touched and made all writes wait.
                transaction = await Database.BeginTransactionAsync(
                    IsolationLevel.ReadCommitted,
                    cancellationToken);
            }

            try
            {
                var chainTails = new Dictionary<Guid, AuditLog>();
                var auditEntries = OnBeforeSaveChanges(chainTails);
                var result = await base.SaveChangesAsync(cancellationToken);

                OnAfterSaveChanges(auditEntries, chainTails);

                if (auditEntries.Count > 0)
                {
                    result += await base.SaveChangesAsync(cancellationToken);
                }

                if (ownsTransaction)
                {
                    await transaction!.CommitAsync(cancellationToken);
                }

                return result;
            }
            catch
            {
                if (ownsTransaction)
                {
                    await transaction!.RollbackAsync(cancellationToken);
                }

                throw;
            }
            finally
            {
                if (ownsTransaction)
                {
                    await transaction!.DisposeAsync();
                }
            }
        }

        private static object? SanitizeAuditValue(string entityName, string propertyName, object? value)
        {
            if (value == null) return null;

            // The snapshot is large and fully described by SnapshotHash, so the audit trail keeps only the hash.
            if (entityName == nameof(MappingVersion) && propertyName == nameof(MappingVersion.SnapshotJson))
                return "(mapping snapshot: see SnapshotHash)";

            if ((entityName is nameof(User) or nameof(DataPrincipal) or nameof(PrincipalIdentifier) or nameof(PrincipalIdentityMap) or nameof(DataSourceConfig) or nameof(ProviderCredential)) &&
                SensitiveAuditProperties.Contains(propertyName))
            {
                return "***REDACTED***";
            }

            return value;
        }

        private List<AuditEntry> OnBeforeSaveChanges(Dictionary<Guid, AuditLog> chainTails)
        {
            ChangeTracker.DetectChanges();
            var auditEntries = new List<AuditEntry>();

            var user = _httpContextAccessor.HttpContext?.User;
            var userIdString = user?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            var orgIdString = user?.FindFirst("OrganizationId")?.Value;
            var actorEmail = user?.FindFirst(ClaimTypes.Email)?.Value;
            var actorRole = user?.FindFirst(ClaimTypes.Role)?.Value;
            var clientIp = _httpContextAccessor.HttpContext?.Connection?.RemoteIpAddress?.ToString();

            Guid? currentUserId = Guid.TryParse(userIdString, out var parsedUserId) ? parsedUserId : null;
            Guid? currentOrgId = Guid.TryParse(orgIdString, out var parsedOrgId) ? parsedOrgId : null;

            bool isSystemActor = currentUserId == null && string.IsNullOrWhiteSpace(actorEmail);
            string resolvedActorEmail = !string.IsNullOrWhiteSpace(actorEmail) ? actorEmail : "System";
            string resolvedActorRole = !string.IsNullOrWhiteSpace(actorRole) ? actorRole : (isSystemActor ? "System" : "User");
            string resolvedIp = !string.IsNullOrWhiteSpace(clientIp) ? clientIp : (isSystemActor ? "System" : "Unknown");

            foreach (var entry in ChangeTracker.Entries())
            {
                if (entry.Entity is AuditLog || entry.State == EntityState.Detached || entry.State == EntityState.Unchanged)
                    continue;

                if (entry.Entity is IngestionJobRecord)
                    continue;

                if (entry.Entity is User &&
                    entry.State == EntityState.Modified &&
                    entry.Properties.Where(property => property.IsModified)
                        .All(property => property.Metadata.Name is nameof(User.LastLoginDate) or nameof(User.LastLoginIP)))
                {
                    continue;
                }

                // Inventory scans and suggestion runs rewrite hundreds of rows (row counts, confidence,
                // scan time). Only a person's decision belongs in the hash-chained audit trail:
                // a table's scope or confirmed lookup key, and a suggestion's accept/reject.
                if (entry.Entity is TableScope scopeRow &&
                    (entry.State == EntityState.Added ||
                     (entry.State == EntityState.Modified &&
                      !entry.Properties.Any(property => property.IsModified &&
                          (property.Metadata.Name is nameof(TableScope.Decision) or nameof(TableScope.ExclusionReason)
                                                     or nameof(TableScope.LookupKeyConfirmed)
                           || (property.Metadata.Name == nameof(TableScope.LookupKeyColumn) && scopeRow.LookupKeyConfirmed))))))
                {
                    continue;
                }

                // Step 5 sync bookkeeping. A run record is operational history, not an audit event, and a
                // source's scan time changes on every scheduled sync. A finding is audited when it appears
                // and when its status changes, but not each time a sync merely sees it again.
                if (entry.Entity is SyncRun)
                    continue;

                // An alert is an inbox item, not an audit event; the work it points at is audited on its own.
                if (entry.Entity is Notification)
                    continue;

                if (entry.Entity is DataSourceConfig &&
                    entry.State == EntityState.Modified &&
                    entry.Properties.Where(property => property.IsModified)
                        .All(property => property.Metadata.Name is nameof(DataSourceConfig.LastInventoryScanAtUtc)
                                                                   or nameof(DataSourceConfig.UpdatedAtUtc)))
                {
                    continue;
                }

                if (entry.Entity is SchemaDriftFinding &&
                    entry.State == EntityState.Modified &&
                    !entry.Properties.Any(property => property.IsModified && property.Metadata.Name == nameof(SchemaDriftFinding.Status)))
                {
                    continue;
                }

                if (entry.Entity is ColumnSuggestion &&
                    (entry.State == EntityState.Added ||
                     (entry.State == EntityState.Modified &&
                      !entry.Properties.Any(property => property.IsModified &&
                          property.Metadata.Name is nameof(ColumnSuggestion.Status) or nameof(ColumnSuggestion.RejectionReason)))))
                {
                    continue;
                }

                string entityName = entry.Entity.GetType().Name;

                // Fallback OrganizationId from entity when running in background job without HTTP context
                Guid? entryOrgId = currentOrgId;
                if (entryOrgId == null)
                {
                    entryOrgId = entry.Entity switch
                    {
                        DataPrincipal dpEntity => dpEntity.OrganizationId,
                        User userEntity => userEntity.OrganizationId,
                        RetentionPolicy rpEntity => rpEntity.OrganizationId,
                        DataSourceConfig dsEntity => dsEntity.OrganizationId,
                        SchemaFieldMapping mapEntity => mapEntity.OrganizationId,
                        TableScope scopeEntity => scopeEntity.OrganizationId,
                        ColumnSuggestion suggestionEntity => suggestionEntity.OrganizationId,
                        MappingVersion versionEntity => versionEntity.OrganizationId,
                        SchemaDriftFinding findingEntity => findingEntity.OrganizationId,
                        PrincipalIdentityMap idMapEntity => idMapEntity.OrganizationId,
                        LegalHoldRecord holdEntity => holdEntity.OrganizationId,
                        ComplianceJob jobEntity => jobEntity.OrganizationId,
                        ComplianceJobStep stepEntity => stepEntity.OrganizationId,
                        ProviderCredential credentialEntity => credentialEntity.OrganizationId,
                        IngestionJobRecord jobRecordEntity => jobRecordEntity.OrganizationId,
                        DataProcessor dpProcEntity => dpProcEntity.OrganizationId,
                        VendorRiskAssessment vraEntity => vraEntity.OrganizationId,
                        SubProcessor subProcEntity => subProcEntity.OrganizationId,
                        VendorContract vcEntity => vcEntity.OrganizationId,
                        VendorReview vrEntity => vrEntity.OrganizationId,
                        VendorOffboarding voEntity => voEntity.OrganizationId,
                        DataSharingRequest dsrEntity => dsrEntity.OrganizationId,
                        SharingApproval saEntity => saEntity.OrganizationId,
                        DisclosureRecord drEntity => drEntity.OrganizationId,
                        DisclosureEvidence deEntity => deEntity.OrganizationId,
                        _ => null
                    };
                }

                var auditEntry = new AuditEntry(entry)
                {
                    TableName = entry.Metadata.GetTableName() ?? entityName,
                    UserId = currentUserId,
                    OrganizationId = entryOrgId,
                    ActorEmail = resolvedActorEmail,
                    ActorRole = resolvedActorRole,
                    IpAddress = resolvedIp,
                    ActionType = entry.State.ToString()
                };

                auditEntries.Add(auditEntry);

                foreach (var property in entry.Properties)
                {
                    if (property.IsTemporary)
                    {
                        auditEntry.TemporaryProperties.Add(property);
                        continue;
                    }

                    string propertyName = property.Metadata.Name;
                    if (property.Metadata.IsPrimaryKey())
                    {
                        auditEntry.KeyValues[propertyName] = property.CurrentValue;
                        continue;
                    }

                    switch (entry.State)
                    {
                        case EntityState.Added:
                            auditEntry.NewValues[propertyName] = SanitizeAuditValue(entityName, propertyName, property.CurrentValue);
                            break;
                        case EntityState.Deleted:
                            auditEntry.OldValues[propertyName] = SanitizeAuditValue(entityName, propertyName, property.OriginalValue);
                            break;
                        case EntityState.Modified:
                            if (property.IsModified)
                            {
                                auditEntry.OldValues[propertyName] = SanitizeAuditValue(entityName, propertyName, property.OriginalValue);
                                auditEntry.NewValues[propertyName] = SanitizeAuditValue(entityName, propertyName, property.CurrentValue);
                            }
                            break;
                    }
                }
            }

            foreach (var auditEntry in auditEntries.Where(_ => !_.TemporaryProperties.Any()))
            {
                var auditLog = auditEntry.ToAudit();
                ApplyHashChaining(auditLog, chainTails);
                AuditLogs.Add(auditLog);
            }

            return auditEntries.Where(_ => _.TemporaryProperties.Any()).ToList();
        }

        private void OnAfterSaveChanges(
            List<AuditEntry> auditEntries,
            Dictionary<Guid, AuditLog> chainTails)
        {
            if (auditEntries == null || auditEntries.Count == 0)
                return;

            foreach (var auditEntry in auditEntries)
            {
                string entityName = auditEntry.Entry.Entity.GetType().Name;

                foreach (var prop in auditEntry.TemporaryProperties)
                {
                    if (prop.Metadata.IsPrimaryKey())
                    {
                        auditEntry.KeyValues[prop.Metadata.Name] = prop.CurrentValue;
                    }
                    else
                    {
                        auditEntry.NewValues[prop.Metadata.Name] = SanitizeAuditValue(entityName, prop.Metadata.Name, prop.CurrentValue);
                    }
                }
                var auditLog = auditEntry.ToAudit();
                ApplyHashChaining(auditLog, chainTails);
                AuditLogs.Add(auditLog);
            }
        }

        // One writer at a time per organisation reads the chain tail and appends to it. The lock belongs to the
        // transaction, so it is released on commit or rollback. Other tables are not locked by it.
        private void LockAuditChain(Guid organizationKey)
        {
            if (!Database.IsSqlServer() || Database.CurrentTransaction == null)
                return;

            Database.ExecuteSqlRaw(
                "DECLARE @r int; " +
                "EXEC @r = sp_getapplock @Resource = {0}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000; " +
                "IF @r < 0 THROW 51000, 'The audit trail is busy. Please try again.', 1;",
                "kavach-audit-chain:" + organizationKey.ToString("N"));
        }

        private void ApplyHashChaining(AuditLog newLog, Dictionary<Guid, AuditLog> chainTails)
        {
            AuditLog? lastLog = null;
            var organizationKey = newLog.OrganizationId ?? Guid.Empty;

            chainTails.TryGetValue(organizationKey, out lastLog);

            if (lastLog == null)
            {
                LockAuditChain(organizationKey);

                var persistedLastLog = AuditLogs
                    .AsNoTracking()
                    .Where(a => a.OrganizationId == newLog.OrganizationId)
                    .OrderByDescending(a => a.SequenceNumber)
                    .FirstOrDefault();

                var trackedLastLog = AuditLogs.Local
                    .Where(a => a.OrganizationId == newLog.OrganizationId)
                    .OrderByDescending(a => a.SequenceNumber)
                    .FirstOrDefault();

                lastLog = persistedLastLog;
                if (trackedLastLog != null &&
                    (lastLog == null || trackedLastLog.SequenceNumber > lastLog.SequenceNumber))
                {
                    lastLog = trackedLastLog;
                }
            }

            newLog.SequenceNumber = (lastLog?.SequenceNumber ?? 0) + 1;
            newLog.PreviousHash = lastLog?.EntryHash;

            var rawData = $"{newLog.SequenceNumber}{newLog.OrganizationId}{newLog.ActionType}{newLog.TableName}{newLog.PrimaryKey}{newLog.NewValues}{newLog.PreviousHash}";

            using (var sha256 = SHA256.Create())
            {
                var bytes = Encoding.UTF8.GetBytes(rawData);
                var hashBytes = sha256.ComputeHash(bytes);
                newLog.EntryHash = BitConverter.ToString(hashBytes).Replace("-", "").ToLower();
            }

            chainTails[organizationKey] = newLog;
        }
    }
}