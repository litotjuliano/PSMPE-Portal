using Microsoft.AspNetCore.DataProtection;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using PSMPE.Portal.Application.AI;
using PSMPE.Portal.Application.Auth;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Infrastructure.AI;
using PSMPE.Portal.Infrastructure.Authorization;
using PSMPE.Portal.Infrastructure.Authorization.Policies;
using PSMPE.Portal.Infrastructure.Persistence;
using PSMPE.Portal.Infrastructure.Services;

namespace PSMPE.Portal.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("DefaultConnection")));

        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());

        // Persist data-protection keys in the database. They sign claim, password-reset and email
        // verification links; with the default container-local key ring every deploy (container
        // recreation) would invalidate all outstanding links. The keys are covered by the DB backup.
        services.AddDataProtection()
            .SetApplicationName("PSMPE.Portal")
            .PersistKeysToDbContext<ApplicationDbContext>();

        services
            .AddIdentity<ApplicationUser, IdentityRole<Guid>>(options =>
            {
                options.Password.RequiredLength = 8;
                options.Password.RequireNonAlphanumeric = false;
                options.User.RequireUniqueEmail = true;

                // Per-account, so an attacker rotating IPs to defeat the per-IP rate limiter
                // gains nothing. The LockoutEnd/LockoutEnabled columns already exist (Identity
                // created them in InitialCreate) - nothing wrote to them until now, so this
                // needs no migration.
                options.Lockout.MaxFailedAccessAttempts =
                    configuration.GetValue<int?>("Lockout:MaxFailedAttempts") ?? 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(
                    configuration.GetValue<int?>("Lockout:MinutesLockedOut") ?? 15);
                options.Lockout.AllowedForNewUsers = true;
            })
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders()
            .AddTokenProvider<Identity.LegacyClaimTokenProvider>(Application.LegacyImport.LegacyAccount.ClaimTokenProvider);

        services
            .AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                // Read Jwt:Key lazily (not captured before this delegate runs) so it reflects
                // configuration sources added after AddInfrastructure() is called, e.g. by
                // WebApplicationFactory in integration tests.
                var jwtKey = configuration["Jwt:Key"]
                    ?? throw new InvalidOperationException("Jwt:Key configuration value is missing.");

                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = configuration["Jwt:Issuer"] ?? "PSMPE.Portal",
                    ValidAudience = configuration["Jwt:Audience"] ?? "PSMPE.Portal.Client",
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(PolicyNames.RequireAdmin, policy =>
                policy.RequireRole(Domain.Enums.RoleNames.Admin, Domain.Enums.RoleNames.SuperAdmin))
            .AddPolicy(PolicyNames.RequireSuperAdmin, policy =>
                policy.RequireRole(Domain.Enums.RoleNames.SuperAdmin))
            .AddPolicy(PolicyNames.ContentOwnerOrAdmin, policy =>
                policy.Requirements.Add(new OwnershipRequirement()));

        services.AddScoped<IAuthorizationHandler, OwnershipAuthorizationHandler>();
        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddSingleton<IDateTimeProvider, DateTimeProvider>();
        services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();
        services.AddScoped<IPromptExecutionService, OpenAiPromptExecutionService>();
        services.AddScoped<IFileStorageService, LocalDiskFileStorageService>();

        // Singleton, same as IMemoryCache itself - a process-wide cache for read-heavy,
        // rarely-changing data (CMS content/layouts, the membership grace-period config value).
        // See docs/caching-strategy.md.
        services.AddMemoryCache();
        services.AddSingleton<ICacheService, MemoryCacheService>();
        services.AddSingleton<IEmailSendThrottle, MemoryCacheEmailSendThrottle>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddScoped<IErrorLogService, ErrorLogService>();
        services.AddScoped<ILogRetentionService, LogRetentionService>();
        services.AddHostedService<LogRetentionBackgroundService>();
        services.AddScoped<IMembershipLifecycleService, MembershipLifecycleService>();
        services.AddScoped<PSMPE.Portal.Application.LegacyImport.ILegacyImportService, LegacyImportService>();
        services.AddHostedService<MembershipLifecycleBackgroundService>();

        // Falls back to logging-only when no real SMTP host is configured, so local dev keeps
        // working without real credentials - see ConsoleEmailSender / SmtpEmailSender.
        if (string.IsNullOrWhiteSpace(configuration["Smtp:Host"]))
        {
            services.AddScoped<IEmailSender, ConsoleEmailSender>();
        }
        else
        {
            services.AddScoped<IEmailSender, SmtpEmailSender>();
        }

        return services;
    }
}
