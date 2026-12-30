using PrivacyGuard.Helpers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using PrivacyGuard.Connectors;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces.Connectors;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using PrivacyGuard.Repositories;
using PrivacyGuard.Services;
using System.Net;
using System.Text;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();

// Big JSON lists (audit trail, consent records) go over the wire 5-10x smaller.
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);

// 1. Register Controllers
builder.Services.AddKavachRateLimits(builder.Configuration);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
    });

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Yahan apna token daalein. Example: 'eyJhbGciOiJIUz...'"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

// 2. Configure JWT Authentication (Header + HttpOnly Cookie Support)
var jwtKey = builder.Configuration["JwtSettings:SecurityKey"]
    ?? throw new InvalidOperationException(
        "JWT SecurityKey is missing from configuration.");

var jwtIssuer = builder.Configuration["JwtSettings:Issuer"]
    ?? throw new InvalidOperationException(
        "JWT Issuer is missing from configuration.");

var jwtAudience = builder.Configuration["JwtSettings:Audience"]
    ?? throw new InvalidOperationException(
        "JWT Audience is missing from configuration.");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,

            ValidateAudience = true,
            ValidAudience = jwtAudience,

            ValidateLifetime = true,

            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtKey))
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                if (context.Request.Cookies.TryGetValue("kavach_auth_token", out var cookieToken)
                    && !string.IsNullOrWhiteSpace(cookieToken))
                {
                    context.Token = cookieToken;
                }
                return Task.CompletedTask;
            }
        };
    });

// 3. Configure SQL Server Database
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection")));

// 4. Register Repository and Service Dependencies
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddScoped<ITenantRepository, TenantRepository>();
builder.Services.AddScoped<ITenantService, TenantService>();

builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IUserService, UserService>();

builder.Services.AddScoped<IAuditRepository, AuditRepository>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<IComplianceChecklistRepository, ComplianceChecklistRepository>();
builder.Services.AddScoped<IComplianceChecklistService, ComplianceChecklistService>();

builder.Services.AddScoped<IBreachRepository, BreachRepository>();
builder.Services.AddScoped<IBreachService, BreachService>();

builder.Services.AddScoped<ICampaignRepository, CampaignRepository>();
builder.Services.AddScoped<ICampaignService, CampaignService>();
builder.Services.AddScoped<ICampaignAudienceGroupRepository, CampaignAudienceGroupRepository>();
builder.Services.AddScoped<ICampaignAudienceGroupService, CampaignAudienceGroupService>();

builder.Services.AddScoped<IConsentRepository, ConsentRepository>();
builder.Services.AddScoped<IConsentService, ConsentService>();
builder.Services.AddScoped<IPolicyDecisionService, PolicyDecisionService>();
builder.Services.AddHttpClient("KavachDownstreamWebhook");
builder.Services.AddScoped<IConsentWithdrawalOrchestrator, ConsentWithdrawalOrchestrator>();
builder.Services.AddHostedService<WithdrawalOrchestrationBackgroundService>();

builder.Services.AddScoped<IAdminDashboardRepository, AdminDashboardRepository>();
builder.Services.AddScoped<IAdminDashboardService, AdminDashboardService>();
builder.Services.AddScoped<IAlertFeedRepository, AlertFeedRepository>();
builder.Services.AddScoped<IAlertFeedService, AlertFeedService>();

builder.Services.AddScoped<IPrivacyRequestRepository, PrivacyRequestRepository>();
builder.Services.AddScoped<IPrivacyRequestService, PrivacyRequestService>();

builder.Services.AddScoped<IDataInventoryRepository, DataInventoryRepository>();
builder.Services.AddScoped<IDataInventoryService, DataInventoryService>();

builder.Services.AddScoped<IUserDashboardRepository, UserDashboardRepository>();
builder.Services.AddScoped<IUserDashboardService, UserDashboardService>();

builder.Services.AddScoped<IOrgUnitRepository, OrgUnitRepository>();
builder.Services.AddScoped<IOrgUnitService, OrgUnitService>();
builder.Services.AddScoped<IAccessScopeService, AccessScopeService>();
builder.Services.AddScoped<IBranchScopeRepository, BranchScopeRepository>();

builder.Services.AddScoped<IDpiaRepository, DpiaRepository>();
builder.Services.AddScoped<IDpiaService, DpiaService>();

builder.Services.AddScoped<IRoleRepository, RoleRepository>();
builder.Services.AddScoped<IRoleService, RoleService>();

builder.Services.AddScoped<IGrievanceRepository, GrievanceRepository>();
builder.Services.AddScoped<IGrievanceService, GrievanceService>();

builder.Services.AddScoped<IStaffRepository, StaffRepository>();
builder.Services.AddScoped<IStaffService, StaffService>();


builder.Services.AddScoped<IDataPrincipalRepository, DataPrincipalRepository>();
builder.Services.AddScoped<IDataPrincipalService, DataPrincipalService>();

builder.Services.AddScoped<INoticeTemplateRepository, NoticeTemplateRepository>();
builder.Services.AddScoped<INoticeTemplateService, NoticeTemplateService>();

builder.Services.AddScoped<INoticeRepository, NoticeRepository>();
builder.Services.AddScoped<INoticeService, NoticeService>();

builder.Services.AddScoped<IReportRepository, ReportRepository>();
builder.Services.AddScoped<IReportGeneratorService, ReportGeneratorService>();
builder.Services.AddScoped<PdfReportRenderer>();
builder.Services.AddScoped<IReportManagementService, ReportManagementService>();

builder.Services.AddScoped<IRetentionPolicyRepository, RetentionPolicyRepository>();
builder.Services.AddScoped<IRetentionPolicyService, RetentionPolicyService>();
// Pehla hosted service: identity links ka one-time rehash (flag on ho tab) baaki workers se pehle.
builder.Services.AddHostedService<IdentityKeyRehashStartupService>();
builder.Services.AddHostedService<RetentionBackgroundService>();
// Generated reports (wwwroot/Reports) 24 ghante baad file + DB record dono delete. Pehle register nahi tha.
builder.Services.AddHostedService<ReportCleanupBackgroundService>();

builder.Services.AddScoped<IRuleAndActRepository, RuleAndActRepository>();
builder.Services.AddScoped<IRuleAndActService, RuleAndActService>();


// ---- Encryption keys for saved connection strings and identity keys ----
// Without PersistKeysToFileSystem the keys live in a per-machine/per-container default location;
// a redeploy or a new server then makes every saved data-source login undecryptable.
// Production: point DataProtection:KeysPath at a persistent, backed-up folder (or switch to
// Azure Key Vault / a certificate with ProtectKeysWith...), and keep the same ApplicationName.
var configuredKeysPath = builder.Configuration["DataProtection:KeysPath"];
var dataProtectionKeysPath = string.IsNullOrWhiteSpace(configuredKeysPath)
    ? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "DataProtectionKeys")
    : configuredKeysPath;
Directory.CreateDirectory(dataProtectionKeysPath);
builder.Services.AddDataProtection()
    .SetApplicationName("Kavach")
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath));

// ---- Direct DB connectors (one per engine) ----
builder.Services.AddSingleton<ConnectorNetworkGuard>();
builder.Services.AddSingleton<ISourceConnector, SqlServerSourceConnector>();
builder.Services.AddSingleton<ISourceConnector, MySqlSourceConnector>();
builder.Services.AddSingleton<ISourceConnector, PostgreSqlSourceConnector>();
builder.Services.AddSingleton<ISourceConnectorFactory, SourceConnectorFactory>();
// Kavach never writes to an organisation's database: Direct DB erasure is a task for the system owner,
// checked afterwards with the read-only login (ErasureTaskService).
builder.Services.AddScoped<IErasureTaskService, ErasureTaskService>();
builder.Services.AddSingleton<ISourceConnectionResolver, SourceConnectionResolver>();
builder.Services.AddScoped<ITableScopeRepository, TableScopeRepository>();
builder.Services.AddScoped<IColumnSuggestionRepository, ColumnSuggestionRepository>();
builder.Services.AddScoped<IMappingVersionRepository, MappingVersionRepository>();
builder.Services.AddScoped<ISchemaSyncRepository, SchemaSyncRepository>();
builder.Services.AddScoped<IDataSourceRepository, DataSourceRepository>();
builder.Services.AddScoped<IDataSourceService, DataSourceService>();

builder.Services.AddScoped<ISchemaFieldMappingRepository, SchemaFieldMappingRepository>();
builder.Services.AddScoped<ISchemaFieldMappingService, SchemaFieldMappingService>();
builder.Services.AddScoped<ITableInventoryService, TableInventoryService>();
builder.Services.AddScoped<IColumnSuggestionService, ColumnSuggestionService>();
builder.Services.AddScoped<IMappingVersionService, MappingVersionService>();
builder.Services.AddScoped<INotificationRepository, NotificationRepository>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<ISchemaSyncService, SchemaSyncService>();
builder.Services.AddScoped<IErasureGateService, ErasureGateService>();
builder.Services.AddHostedService<SchemaSyncBackgroundService>();

builder.Services.AddScoped<IPrincipalIdentityMapRepository, PrincipalIdentityMapRepository>();
builder.Services.AddSingleton<IIdentityKeyHasher, IdentityKeyHasher>();
builder.Services.AddScoped<IPrincipalIdentityMapService, PrincipalIdentityMapService>();
builder.Services.AddScoped<IIdentityLinkingService, IdentityLinkingService>();

builder.Services.AddScoped<ILegalHoldRepository, LegalHoldRepository>();
builder.Services.AddScoped<ILegalHoldService, LegalHoldService>();

builder.Services.AddScoped<IComplianceJobRepository, ComplianceJobRepository>();
builder.Services.AddScoped<IComplianceJobService, ComplianceJobService>();

builder.Services.AddHostedService<ComplianceJobWorker>();
builder.Services.AddSingleton<IDsarExportStore, DsarExportStore>();
builder.Services.AddScoped<IDsarExportService, DsarExportService>();
builder.Services.AddScoped<IRetentionSweepService, RetentionSweepService>();
builder.Services.AddScoped<IErasureCertificateService, ErasureCertificateService>();
builder.Services.AddHostedService<DsarExportCleanupBackgroundService>();

// ---- High-volume ingestion (1 crore principals): RAM channel -> staging DB -> set-based upsert ----
builder.Services.Configure<IngestionOptions>(builder.Configuration.GetSection(IngestionOptions.SectionName));
builder.Services.AddSingleton<IngestionRuntime>();
builder.Services.AddSingleton<IIngestionJobRepository, IngestionJobRepository>();
builder.Services.AddSingleton<IIngestionStagingRepository, IngestionStagingRepository>();
builder.Services.AddSingleton<IIngestionMergeRepository, IngestionMergeRepository>();
builder.Services.AddSingleton<IIngestionSchemaRepository, IngestionSchemaRepository>();
builder.Services.AddScoped<IIngestionJobRecordRepository, IngestionJobRecordRepository>();
builder.Services.AddScoped<IProviderCredentialRepository, ProviderCredentialRepository>();
builder.Services.AddSingleton<IChunkIngestionPipeline, ChunkIngestionPipeline>();
builder.Services.AddSingleton<IIngestionAuditService, IngestionAuditService>();
builder.Services.AddSingleton<IIngestionJobService, IngestionJobService>();
builder.Services.AddScoped<IProviderCredentialService, ProviderCredentialService>();
builder.Services.AddScoped<IIngestionWebhookService, IngestionWebhookService>();
builder.Services.AddScoped<ICsvIngestionService, CsvIngestionService>();
builder.Services.AddScoped<IApiBridgeRequestRepository, ApiBridgeRequestRepository>();
builder.Services.AddScoped<IApiBridgeClient, ApiBridgeClient>();
builder.Services.AddScoped<IApiBridgeService, ApiBridgeService>();
// API Bridge calls go to the customer's system: no redirects (a redirect could point into Kavach's own network).
builder.Services.AddHttpClient(ApiBridgeClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(30))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<DirectDbIngestionService>();
builder.Services.AddSingleton<IDirectDbIngestionService>(sp => sp.GetRequiredService<DirectDbIngestionService>());
builder.Services.AddHostedService<IngestionBootstrapService>();
builder.Services.AddHostedService<StagingWriterService>();
builder.Services.AddHostedService<StagingReaderService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DirectDbIngestionService>());
builder.Services.AddHttpClient();
builder.Services.AddScoped<PolicyDecisionService>();
builder.Services.AddScoped<ConsentWithdrawalOrchestrator>();
builder.Services.AddHostedService<WithdrawalOrchestrationBackgroundService>();

builder.Services.AddScoped<IVendorGovernanceRepository, VendorGovernanceRepository>();
builder.Services.AddScoped<IVendorGovernanceService, VendorGovernanceService>();
builder.Services.AddHostedService<VendorContractAlertBackgroundService>();
// ========================================
// PRIVACY TRAINING & AWARENESS MANAGEMENT
// ========================================

builder.Services.AddScoped<ITrainingRepository, TrainingRepository>();

builder.Services.AddScoped<ITrainingService, TrainingService>();

builder.Services.AddScoped<IDataSharingRepository, DataSharingRepository>();
builder.Services.AddScoped<IDataSharingService, DataSharingService>();

// 5. Configure CORS
var allowedOrigins = builder.Configuration
    .GetSection("CorsSettings:AllowedOrigins")
    .Get<string[]>() ?? Array.Empty<string>();

builder.Services.AddCors(options =>
{
    options.AddPolicy("KavachCors", policy =>
    {
        policy.WithOrigins(allowedOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

var app = builder.Build();

// Fail fast: without ConnectorSecurity:IdentityHmacSecret (outside Development) the app stops here, not on first use.
_ = app.Services.GetRequiredService<IIdentityKeyHasher>();

app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        context.Response.ContentType = "application/json";

        var exceptionFeature = context.Features.Get<IExceptionHandlerFeature>();
        var exception = exceptionFeature?.Error;

        var (statusCode, message) = exception switch
        {
            ArgumentException or FormatException => ((int)HttpStatusCode.BadRequest, exception.Message),
            UnauthorizedAccessException => ((int)HttpStatusCode.Forbidden, "Access denied."),
            KeyNotFoundException => ((int)HttpStatusCode.NotFound, exception.Message),
            _ => ((int)HttpStatusCode.InternalServerError, "An unexpected server error occurred.")
        };

        context.Response.StatusCode = statusCode;

        var response = new
        {
            success = false,
            message
        };

        await context.Response.WriteAsync(JsonSerializer.Serialize(response));
    });
});

// 6. Configure HTTP Request Pipeline
app.UseSwagger();
app.UseSwaggerUI();

app.UseHttpsRedirection();

// Sign-in responses carry tokens, so they are never compressed (BREACH).
app.UseWhen(
    context => !context.Request.Path.StartsWithSegments("/api/Auth", StringComparison.OrdinalIgnoreCase),
    branch => branch.UseResponseCompression());

app.UseRouting();
app.UseCors("KavachCors");
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

// 7. Map API Controllers
app.MapControllers();

// Seed Dummy Data for Demo
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    try
    {
        var context = services.GetRequiredService<PrivacyGuard.Data.ApplicationDbContext>();
        PrivacyGuard.Data.DataSeeder.Initialize(context);
        PrivacyGuard.Data.DataSeeder.HashLegacyPasswords(context);
        DataSeeder.EnsureConnectorPermissions(context);
        DataSeeder.RemoveUnusedDeputyDpoRoles(context);
        DataSeeder.RemoveBulkImportPermissions(context);
        DataSeeder.RemoveWriteLogins(context);
        DataSeeder.EnsureConsentPublicPermissions(context);

    }
    catch (Exception ex)
    {
        Console.WriteLine("An error occurred while seeding the database: " + ex.Message);
    }
}

app.Run();