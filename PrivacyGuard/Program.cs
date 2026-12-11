using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using PrivacyGuard.Data;
using PrivacyGuard.Interfaces;
using PrivacyGuard.Interfaces.Repositories;
using PrivacyGuard.Interfaces.Services;
using PrivacyGuard.Models;
using PrivacyGuard.Repositories;
using PrivacyGuard.Services;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();

// 1. Register Controllers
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
builder.Services.AddScoped<IComplianceChecklistService, ComplianceChecklistService>();

builder.Services.AddScoped<IBreachRepository, BreachRepository>();
builder.Services.AddScoped<IBreachService, BreachService>();

builder.Services.AddScoped<ICampaignRepository, CampaignRepository>();
builder.Services.AddScoped<ICampaignService, CampaignService>();
builder.Services.AddScoped<ICampaignAudienceGroupRepository, CampaignAudienceGroupRepository>();
builder.Services.AddScoped<ICampaignAudienceGroupService, CampaignAudienceGroupService>();

builder.Services.AddScoped<IConsentRepository, ConsentRepository>();
builder.Services.AddScoped<IConsentService, ConsentService>();

builder.Services.AddScoped<IAdminDashboardRepository, AdminDashboardRepository>();
builder.Services.AddScoped<IAdminDashboardService, AdminDashboardService>();

builder.Services.AddScoped<IPrivacyRequestRepository, PrivacyRequestRepository>();
builder.Services.AddScoped<IPrivacyRequestService, PrivacyRequestService>();

builder.Services.AddScoped<IDataInventoryRepository, DataInventoryRepository>();
builder.Services.AddScoped<IDataInventoryService, DataInventoryService>();

builder.Services.AddScoped<IUserDashboardRepository, UserDashboardRepository>();
builder.Services.AddScoped<IUserDashboardService, UserDashboardService>();

builder.Services.AddScoped<IOrgUnitRepository, OrgUnitRepository>();
builder.Services.AddScoped<IOrgUnitService, OrgUnitService>();
builder.Services.AddScoped<IAccessScopeService, AccessScopeService>();

builder.Services.AddScoped<IDpiaRepository, DpiaRepository>();
builder.Services.AddScoped<IDpiaService, DpiaService>();

builder.Services.AddScoped<IRoleRepository, RoleRepository>();
builder.Services.AddScoped<IRoleService, RoleService>();

builder.Services.AddScoped<IGrievanceRepository, GrievanceRepository>();
builder.Services.AddScoped<IGrievanceService, GrievanceService>();

builder.Services.AddScoped<IStaffRepository, StaffRepository>();
builder.Services.AddScoped<IStaffService, StaffService>();

builder.Services.AddScoped<IBulkImportService, BulkImportService>();
builder.Services.AddScoped<IBulkImportRepository, BulkImportRepository>();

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
builder.Services.AddHostedService<RetentionBackgroundService>();

builder.Services.AddScoped<IRuleAndActRepository, RuleAndActRepository>();
builder.Services.AddScoped<IRuleAndActService, RuleAndActService>();

builder.Services.AddDataProtection();
builder.Services.AddScoped<IDataSourceRepository, DataSourceRepository>();
builder.Services.AddScoped<IDataSourceService, DataSourceService>();

builder.Services.AddScoped<ISchemaFieldMappingRepository, SchemaFieldMappingRepository>();
builder.Services.AddScoped<ISchemaFieldMappingService, SchemaFieldMappingService>();

builder.Services.AddScoped<IPrincipalIdentityMapRepository, PrincipalIdentityMapRepository>();
builder.Services.AddScoped<IPrincipalIdentityMapService, PrincipalIdentityMapService>();

builder.Services.AddScoped<ILegalHoldRepository, LegalHoldRepository>();
builder.Services.AddScoped<ILegalHoldService, LegalHoldService>();

builder.Services.AddScoped<IComplianceJobRepository, ComplianceJobRepository>();
builder.Services.AddScoped<IComplianceJobService, ComplianceJobService>();

builder.Services.AddHostedService<ComplianceJobWorker>();
builder.Services.AddHostedService<ReportCleanupBackgroundService>();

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

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsJsonAsync(new
        {
            message = "Too many authentication attempts. Please try again after 1 minute."
        }, cancellationToken);
    };

    // Auth endpoints (login, verify-otp, forgot-password, reset-password) ke liye strict policy
    options.AddPolicy("AuthBruteForcePolicy", httpContext =>
    {
        var ipAddress = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: ipAddress,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,                      // 1 minute mein max 10 attempts
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0                        // Extra requests queue nahi hongi, seedha 429
            });
    });
});

var app = builder.Build();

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
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseMiddleware<PrivacyGuard.Middleware.GlobalExceptionMiddleware>();
app.UseHttpsRedirection();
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
        PrivacyGuard.Data.DataSeeder.EnsureConnectorPermissions(context);

    }
    catch (Exception ex)
    {
        Console.WriteLine("An error occurred while seeding the database: " + ex.Message);
    }
}

app.Run();