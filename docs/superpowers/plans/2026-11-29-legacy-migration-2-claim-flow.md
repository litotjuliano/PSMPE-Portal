# Legacy Migration — Plan 2: Claim Flow

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Let imported legacy members activate their dormant accounts — by themselves through an emailed claim link, or with staff help (claim link to a new email, or assisted activation with a temporary password they must change) — and point legacy members away from Register/Login dead ends.

**Architecture:** A dedicated Identity token provider (`LegacyClaim`, 14-day links) signs claim links. A new public `LegacyClaimController` (`api/auth/legacy-claim`) handles request / preview / complete; a new admin `LegacyMembersController` (`api/admin/legacy-members`) exposes the legacy account details and the two staff actions. A shared `LegacyClaimLinkSender` builds and emails the link; a shared `AuthResponseFactory` issues the sign-in token. The frontend adds two public pages (Claim your membership, Set up your account), a forced change-password gate, a profile welcome banner, and a "Legacy membership record" panel on the admin member page.

**Tech Stack:** .NET 8, ASP.NET Core Identity (DataProtectorTokenProvider), EF Core 8 (Npgsql), xUnit integration tests (WebApplicationFactory + EF InMemory); React 19 + TypeScript + Vite + Tailwind (no frontend unit tests in this repo — frontend tasks verify with `npm run build`, `npm run lint` and a browser check).

**Spec:** `docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md` §7 (claim flow), §8 (assisted activation, set email & send claim link, `MustChangePassword`). Plan 1 is merged; see `docs/legacy-import-runbook.md`.
**Not in this plan (Plan 3):** the Legacy Records tab and queues, follow-up log, batched bulk claim emails, validity check, "Link to legacy record", admin guide.

**Conventions (read once):**
- Git: the drive has no ownership info — run git as `git -c safe.directory=* …`. End every commit message with a blank line then `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- This PC is low on memory: build with `dotnet build src/PSMPE.Portal.sln -m:1`; run ONE test project at a time with `--no-build` (e.g. `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter LegacyClaimControllerTests`). Baseline: Application.UnitTests 340, Infrastructure.UnitTests 24, WebAPI.IntegrationTests 407 — all passing.
- Frontend checks: `cd apps/web && npm run build && npm run lint`.
- Integration-test helpers that already exist: `CustomWebApplicationFactory` (InMemory DB, `InitializeAsync()` seeds roles), `AuthTestHelpers.PostAsJsonFromNewClientIpAsync`, `AuthTestHelpers.CreatePrivilegedUserAsync(client, userManager, role)` → `(UserId, Token)`, `AuthTestHelpers.ParseVerificationLink(link)` → `(UserId, Token)` (parses any `?userId=…&token=…` link), `request.WithBearer(token)`, `TestSupport.RecordingEmailSender` (`Recipients`). Outside Production the API returns dev links in responses; the test host runs as "Testing".
- Never use real member data in tests.

---

## File Structure

**Backend — new**
- `src/PSMPE.Portal.Application/LegacyImport/LegacyAccount.cs` — legacy-account rules and constants (unclaimed check, placeholder email, claim token names, identity-check values).
- `src/PSMPE.Portal.Application/LegacyImport/TemporaryPasswordGenerator.cs` — readable one-time passwords.
- `src/PSMPE.Portal.Application/LegacyImport/LegacyAccountDtos.cs` — request/response records for both controllers.
- `src/PSMPE.Portal.Infrastructure/Identity/LegacyClaimTokenProvider.cs` — 14-day token provider.
- `src/PSMPE.Portal.WebAPI/Services/LegacyClaimLinkSender.cs` — generate token → link → email.
- `src/PSMPE.Portal.WebAPI/Extensions/AuthResponseFactory.cs` — JWT + roles + permissions → `AuthResponse`.
- `src/PSMPE.Portal.WebAPI/Controllers/LegacyClaimController.cs` — public self-claim.
- `src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs` — admin legacy actions.
- Migration `…_AddMustChangePassword`.

**Backend — modified**
- `ApplicationUser.cs` (`MustChangePassword`), `AuthDtos.cs` (`AuthResponse.MustChangePassword`), `AuthLinks.cs`, `AuthEmails.cs`, `AuthController.cs` (Login/Register/VerifyEmail), `AccountController.cs` (clear flag), `AdminController.cs` + `AuthController.cs` + `LegacyImportService.cs` (use `LegacyAccount`), `DependencyInjection.cs`, `Program.cs`.

**Tests — new/modified**
- `tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyAccountTests.cs`, `TemporaryPasswordGeneratorTests.cs`
- `tests/PSMPE.Portal.WebAPI.IntegrationTests/TestSupport/LegacyMemberTestData.cs`
- `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyClaimControllerTests.cs`, `LegacyMembersControllerTests.cs`
- additions to `tests/PSMPE.Portal.WebAPI.IntegrationTests/Auth/AuthControllerTests.cs`

**Frontend — new**
- `apps/web/src/core/types/legacy.ts`, `apps/web/src/core/api/endpoints/legacyClaimApi.ts`, `apps/web/src/core/api/endpoints/legacyMembersApi.ts`
- `apps/web/src/core/pages/ClaimMembershipPage.tsx`, `apps/web/src/core/pages/ClaimAccountSetupPage.tsx`
- `apps/web/src/core/auth/MustChangePasswordGate.tsx`
- `apps/web/src/integrations/template/pages/LegacyAccountPanel.tsx`

**Frontend — modified**
- `core/types/auth.ts`, `core/auth/AuthContext.tsx`, `core/routes/router.tsx`, `integrations/template/pages/LoginPage.tsx`, `core/pages/RegisterPage.tsx`, `core/pages/MyProfilePage.tsx`, `core/pages/MemberFormPage.tsx`, `integrations/template/index.ts`.

---

## Part A — Backend foundations

### Task 1: `MustChangePassword` column

**Files:**
- Modify: `src/PSMPE.Portal.Domain/Entities/ApplicationUser.cs`
- Generated: `src/PSMPE.Portal.Infrastructure/Persistence/Migrations/<timestamp>_AddMustChangePassword.cs`

- [ ] **Step 1: Add the property** (append inside `ApplicationUser`, after `LegacyClaimedAt`)

```csharp
    /// <summary>Set when staff activate an account with a temporary password (legacy assisted
    /// activation). The sign-in response carries it and the web app forces a password change before
    /// anything else; AccountController.ChangeMyPassword clears it.</summary>
    public bool MustChangePassword { get; set; }
```

- [ ] **Step 2: Generate the migration**

Run: `dotnet ef migrations add AddMustChangePassword --project src/PSMPE.Portal.Infrastructure --startup-project src/PSMPE.Portal.WebAPI`
Expected: `Done.` The `Up` method must contain only `AddColumn<bool>(name: "MustChangePassword", table: "AspNetUsers", type: "boolean", nullable: false, defaultValue: false)`. If it contains anything else, stop and report.

- [ ] **Step 3: Build and run all three test projects**

Run: `dotnet build src/PSMPE.Portal.sln -m:1`, then each test project with `--no-build`.
Expected: 340 / 24 / 407 passing.

- [ ] **Step 4: Commit**

```bash
git add src/PSMPE.Portal.Domain/Entities/ApplicationUser.cs src/PSMPE.Portal.Infrastructure/Persistence/Migrations
git commit -m "feat(legacy-claim): add MustChangePassword to users"
```

---

### Task 2: `LegacyAccount` rules, temporary passwords, DTOs

**Files:**
- Create: `src/PSMPE.Portal.Application/LegacyImport/LegacyAccount.cs`
- Create: `src/PSMPE.Portal.Application/LegacyImport/TemporaryPasswordGenerator.cs`
- Create: `src/PSMPE.Portal.Application/LegacyImport/LegacyAccountDtos.cs`
- Modify: `src/PSMPE.Portal.Application/Auth/AuthDtos.cs` (`AuthResponse`)
- Modify: `src/PSMPE.Portal.Infrastructure/Services/LegacyImportService.cs`, `src/PSMPE.Portal.WebAPI/Controllers/AdminController.cs`, `src/PSMPE.Portal.WebAPI/Controllers/AuthController.cs` (reuse `LegacyAccount`)
- Test: `tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyAccountTests.cs`, `TemporaryPasswordGeneratorTests.cs`

- [ ] **Step 1: Write the failing tests**

`tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyAccountTests.cs`:
```csharp
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class LegacyAccountTests
{
    [Fact]
    public void IsUnclaimed_OnlyForLegacyAccountsWithoutClaimDate()
    {
        Assert.True(LegacyAccount.IsUnclaimed(new ApplicationUser { IsLegacyImport = true }));
        Assert.False(LegacyAccount.IsUnclaimed(new ApplicationUser { IsLegacyImport = true, LegacyClaimedAt = DateTimeOffset.UtcNow }));
        Assert.False(LegacyAccount.IsUnclaimed(new ApplicationUser { IsLegacyImport = false }));
    }

    [Fact]
    public void PlaceholderEmail_RoundTrips()
    {
        var email = LegacyAccount.PlaceholderEmail("PE0565");
        Assert.Equal("legacy-pe0565@invalid.local", email);
        Assert.True(LegacyAccount.IsPlaceholderEmail(email));
        Assert.True(LegacyAccount.IsPlaceholderEmail("LEGACY-PE0565@INVALID.LOCAL"));
        Assert.False(LegacyAccount.IsPlaceholderEmail("juan@example.com"));
        Assert.False(LegacyAccount.IsPlaceholderEmail(null));
    }

    [Fact]
    public void IdentityChecks_AreTheFourAgreedMethods() =>
        Assert.Equal(["PrcIdSeen", "Phone", "VideoCall", "WalkIn"], LegacyAccount.IdentityChecks);
}
```

`tests/PSMPE.Portal.Application.UnitTests/LegacyImport/TemporaryPasswordGeneratorTests.cs`:
```csharp
using System.Text.RegularExpressions;
using PSMPE.Portal.Application.LegacyImport;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class TemporaryPasswordGeneratorTests
{
    [Fact]
    public void Generate_IsThreeReadableGroupsThatSatisfyThePasswordPolicy()
    {
        for (var i = 0; i < 200; i++)
        {
            var p = TemporaryPasswordGenerator.Generate();
            Assert.Matches(new Regex("^[A-HJ-NP-Za-hj-np-z2-9]{4}-[A-HJ-NP-Za-hj-np-z2-9]{4}-[A-HJ-NP-Za-hj-np-z2-9]{4}$"), p);
            Assert.Contains(p, char.IsUpper);
            Assert.Contains(p, char.IsLower);
            Assert.Contains(p, char.IsDigit);
            Assert.DoesNotContain(p, c => "0O1lIo".Contains(c));
        }
    }

    [Fact]
    public void Generate_IsNotRepeated() =>
        Assert.Equal(50, Enumerable.Range(0, 50).Select(_ => TemporaryPasswordGenerator.Generate()).Distinct().Count());
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet build src/PSMPE.Portal.sln -m:1`
Expected: build FAILS — `LegacyAccount` / `TemporaryPasswordGenerator` do not exist.

- [ ] **Step 3: Implement**

`src/PSMPE.Portal.Application/LegacyImport/LegacyAccount.cs`:
```csharp
using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>Rules shared by everything that touches an imported legacy account (see
/// docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md).</summary>
public static class LegacyAccount
{
    public const string PlaceholderDomain = "invalid.local";

    /// <summary>Identity token provider name and purpose for claim links (see LegacyClaimTokenProvider).</summary>
    public const string ClaimTokenProvider = "LegacyClaim";
    public const string ClaimTokenPurpose = "legacy-claim";

    /// <summary>Long on purpose: many legacy members are seniors who read email rarely.</summary>
    public static readonly TimeSpan ClaimLinkLifetime = TimeSpan.FromDays(14);

    /// <summary>How staff confirmed identity before an assisted activation.</summary>
    public static readonly string[] IdentityChecks = ["PrcIdSeen", "Phone", "VideoCall", "WalkIn"];

    /// <summary>An imported account nobody has activated yet. Nothing may email it except the
    /// claim flow, and it cannot sign in.</summary>
    public static bool IsUnclaimed(ApplicationUser user) => user.IsLegacyImport && user.LegacyClaimedAt is null;

    public static string PlaceholderEmail(string membershipNo) => $"legacy-{membershipNo.ToLowerInvariant()}@{PlaceholderDomain}";

    public static bool IsPlaceholderEmail(string? email) =>
        email is not null && email.EndsWith("@" + PlaceholderDomain, StringComparison.OrdinalIgnoreCase);
}
```

`src/PSMPE.Portal.Application/LegacyImport/TemporaryPasswordGenerator.cs`:
```csharp
using System.Security.Cryptography;

namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>One-time passwords staff read to a member over the phone, e.g. "Kmt4-7Rqa-x9Pd".
/// No look-alike characters (0/O, 1/l/I, o). Always has an upper, a lower and a digit, so it meets
/// Identity's default policy (8+ chars, digit, upper, lower; non-alphanumeric not required).</summary>
public static class TemporaryPasswordGenerator
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";

    public static string Generate()
    {
        while (true)
        {
            var chars = new char[12];
            for (var i = 0; i < chars.Length; i++)
            {
                chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            }

            var s = new string(chars);
            if (s.Any(char.IsUpper) && s.Any(char.IsLower) && s.Any(char.IsDigit))
            {
                return $"{s[..4]}-{s[4..8]}-{s[8..]}";
            }
        }
    }
}
```

`src/PSMPE.Portal.Application/LegacyImport/LegacyAccountDtos.cs`:
```csharp
namespace PSMPE.Portal.Application.LegacyImport;

// Public self-claim (LegacyClaimController).
public record LegacyClaimRequest(string Email);

public record LegacyClaimRequestResponse(string Message, string? DevClaimLink = null);

public record LegacyClaimPreviewRequest(Guid UserId, string Token);

public record LegacyClaimPreviewResponse(string DisplayName, string? MembershipNo, string Email);

/// <summary>DataPrivacyConsent defaults to false so an omitted field fails closed.</summary>
public record CompleteLegacyClaimRequest(Guid UserId, string Token, string NewPassword, bool DataPrivacyConsent = false);

// Admin (LegacyMembersController).
public record LegacyAccountDto(
    bool IsLegacy,
    bool IsClaimed,
    DateTimeOffset? ClaimedAt,
    string Email,
    bool HasPlaceholderEmail,
    string? LegacyFullName,
    string? LegacyMemberClass,
    string? LegacyNotes,
    string? ImportBatch,
    string MemberStatus);

public record SendLegacyClaimLinkRequest(string? Email);

public record SendLegacyClaimLinkResponse(string SentTo, string? DevClaimLink = null);

public record AssistedActivationRequest(string Email, string IdentityCheck);

public record AssistedActivationResponse(string Email, string TemporaryPassword);
```

In `src/PSMPE.Portal.Application/Auth/AuthDtos.cs`, replace the `AuthResponse` record with:
```csharp
/// <summary>MustChangePassword is true only after a staff-assisted activation with a temporary
/// password; the web app then forces a password change before showing anything else.</summary>
public record AuthResponse(
    string Token,
    DateTimeOffset ExpiresAt,
    string Email,
    string DisplayName,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    bool MustChangePassword = false);
```

- [ ] **Step 4: Reuse `LegacyAccount` in existing code**
  - `LegacyImportService.cs`: make `PlaceholderDomain` and `PlaceholderEmail` delegate:
    ```csharp
    public const string PlaceholderDomain = LegacyAccount.PlaceholderDomain;

    public static string PlaceholderEmail(string membershipNo) => LegacyAccount.PlaceholderEmail(membershipNo);
    ```
  - `AdminController.cs` and `AuthController.cs`: replace the body of each private `IsUnclaimedLegacy(ApplicationUser user)` helper with `LegacyAccount.IsUnclaimed(user)` (add `using PSMPE.Portal.Application.LegacyImport;`). Keep the helper names so call sites don't change.

- [ ] **Step 5: Run tests to verify they pass**

Run: `dotnet build src/PSMPE.Portal.sln -m:1`, then `dotnet test tests/PSMPE.Portal.Application.UnitTests --no-build --filter "LegacyAccountTests|TemporaryPasswordGeneratorTests"`
Expected: PASS. Then run all three projects: 345 / 24 / 407.

- [ ] **Step 6: Commit**

```bash
git add src/PSMPE.Portal.Application src/PSMPE.Portal.Infrastructure/Services/LegacyImportService.cs src/PSMPE.Portal.WebAPI/Controllers/AdminController.cs src/PSMPE.Portal.WebAPI/Controllers/AuthController.cs tests/PSMPE.Portal.Application.UnitTests/LegacyImport
git commit -m "feat(legacy-claim): legacy account rules, temporary passwords and DTOs"
```

---

### Task 3: Claim token provider, link, email, shared services

**Files:**
- Create: `src/PSMPE.Portal.Infrastructure/Identity/LegacyClaimTokenProvider.cs`
- Modify: `src/PSMPE.Portal.Infrastructure/DependencyInjection.cs`
- Modify: `src/PSMPE.Portal.WebAPI/Extensions/AuthLinks.cs`, `src/PSMPE.Portal.WebAPI/Extensions/AuthEmails.cs`
- Create: `src/PSMPE.Portal.WebAPI/Services/LegacyClaimLinkSender.cs`, `src/PSMPE.Portal.WebAPI/Extensions/AuthResponseFactory.cs`
- Modify: `src/PSMPE.Portal.WebAPI/Program.cs`

These pieces have no behaviour on their own; Task 4's tests exercise them end to end. This task ends with a green build and unchanged test counts.

- [ ] **Step 1: Token provider**

`src/PSMPE.Portal.Infrastructure/Identity/LegacyClaimTokenProvider.cs`:
```csharp
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Infrastructure.Identity;

public class LegacyClaimTokenProviderOptions : DataProtectionTokenProviderOptions
{
    public LegacyClaimTokenProviderOptions()
    {
        Name = LegacyAccount.ClaimTokenProvider;
        TokenLifespan = LegacyAccount.ClaimLinkLifetime;
    }
}

/// <summary>Signs legacy claim links. Separate from the default provider so claim links can live
/// 14 days without lengthening password-reset/verification links, and so a reset token can never
/// be replayed as a claim token. Tokens embed the security stamp, so they stop working once the
/// account gets a password.</summary>
public class LegacyClaimTokenProvider(
    IDataProtectionProvider dataProtectionProvider,
    IOptions<LegacyClaimTokenProviderOptions> options,
    ILogger<DataProtectorTokenProvider<ApplicationUser>> logger)
    : DataProtectorTokenProvider<ApplicationUser>(dataProtectionProvider, options, logger);
```

In `DependencyInjection.AddInfrastructure`, change the Identity chain's tail from
```csharp
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();
```
to
```csharp
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders()
            .AddTokenProvider<Identity.LegacyClaimTokenProvider>(Application.LegacyImport.LegacyAccount.ClaimTokenProvider);
```

- [ ] **Step 2: Link and email text**

Append to `AuthLinks`:
```csharp
    /// <summary>Matches the frontend's /claim-account route (see router.tsx).</summary>
    public static string LegacyClaim(IConfiguration configuration, Guid userId, string token) =>
        $"{BaseUrl(configuration)}/claim-account?userId={userId}&token={Uri.EscapeDataString(token)}";
```

Append to `AuthEmails`:
```csharp
    public static (string Subject, string Html) LegacyClaim(string displayName, string? membershipNo, string claimLink)
    {
        var name = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(displayName) ? "PSMPE member" : displayName.Trim());
        var link = WebUtility.HtmlEncode(claimLink);
        var number = string.IsNullOrWhiteSpace(membershipNo) ? "" : $" (Membership No. {WebUtility.HtmlEncode(membershipNo)})";

        var html =
            $"<p>Hi {name},</p>" +
            $"<p>PSMPE has moved its membership records to the new PSMPE Portal. Your existing membership{number} is already on file.</p>" +
            "<p>Click below to set your password and activate your account:</p>" +
            $"<p><a href=\"{link}\">Activate my account</a></p>" +
            $"<p>If the link above doesn't work, copy and paste this address into your browser:<br>{link}</p>" +
            "<p>This link is valid for 14 days. If it expires, request a new one on the portal's \"Claim your membership\" page, " +
            "or contact your chapter or the PSMPE office.</p>" +
            "<p>If you are not a PSMPE member, you can ignore this message.</p>" +
            "<p>PSMPE Portal</p>";

        return ("Activate your PSMPE membership account - PSMPE Portal", html);
    }
```

- [ ] **Step 3: Shared services**

`src/PSMPE.Portal.WebAPI/Services/LegacyClaimLinkSender.cs`:
```csharp
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.WebAPI.Extensions;

namespace PSMPE.Portal.WebAPI.Services;

/// <summary>Creates a claim token, builds the /claim-account link and emails it. Used by the
/// public claim request and by staff ("send claim link").</summary>
public class LegacyClaimLinkSender(
    UserManager<ApplicationUser> userManager,
    IEmailSender emailSender,
    IApplicationDbContext db,
    IConfiguration configuration,
    ILogger<LegacyClaimLinkSender> logger)
{
    /// <returns>Whether the email went out, and the link (returned to callers as a dev link outside Production).</returns>
    public async Task<(bool Sent, string Link)> SendAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        var token = await userManager.GenerateUserTokenAsync(user, LegacyAccount.ClaimTokenProvider, LegacyAccount.ClaimTokenPurpose);
        var link = AuthLinks.LegacyClaim(configuration, user.Id, token);
        var membershipNo = await db.Members.Where(m => m.UserId == user.Id)
            .Select(m => m.MembershipNo).FirstOrDefaultAsync(cancellationToken);
        var (subject, html) = AuthEmails.LegacyClaim(user.DisplayName, membershipNo, link);

        try
        {
            await emailSender.SendEmailAsync(user.Email!, subject, html, cancellationToken);
            return (true, link);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // User id, not the address - keeps member emails out of the logs.
            logger.LogError(ex, "Failed to send legacy claim email for user {UserId}", user.Id);
            return (false, link);
        }
    }
}
```

`src/PSMPE.Portal.WebAPI/Extensions/AuthResponseFactory.cs`:
```csharp
using Microsoft.AspNetCore.Identity;
using PSMPE.Portal.Application.Auth;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.WebAPI.Extensions;

/// <summary>Builds the sign-in response (JWT + roles + permission claims) for a user. Same logic as
/// AuthController's private helper, shared so the claim flow can sign a member in.</summary>
public class AuthResponseFactory(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole<Guid>> roleManager,
    IJwtTokenGenerator jwtTokenGenerator)
{
    public async Task<AuthResponse> CreateAsync(ApplicationUser user)
    {
        var roles = await userManager.GetRolesAsync(user);
        var permissions = new HashSet<string>();
        foreach (var roleName in roles)
        {
            var role = await roleManager.FindByNameAsync(roleName);
            if (role is null)
            {
                continue;
            }

            foreach (var claim in (await roleManager.GetClaimsAsync(role)).Where(c => c.Type == Permissions.ClaimType))
            {
                permissions.Add(claim.Value);
            }
        }

        var permissionList = permissions.ToList();
        var (token, expiresAt) = jwtTokenGenerator.GenerateToken(user, roles, permissionList);
        return new AuthResponse(token, expiresAt, user.Email!, user.DisplayName, roles.ToList(), permissionList, user.MustChangePassword);
    }
}
```
(If `IJwtTokenGenerator.GenerateToken`'s permissions parameter type differs, e.g. `IList<string>`, pass `permissionList` — a `List<string>` satisfies `IList`/`IEnumerable`/`IReadOnlyList`.)

In `Program.cs`, after `builder.Services.AddInfrastructure(builder.Configuration);`, add:
```csharp
builder.Services.AddScoped<PSMPE.Portal.WebAPI.Services.LegacyClaimLinkSender>();
builder.Services.AddScoped<PSMPE.Portal.WebAPI.Extensions.AuthResponseFactory>();
```

- [ ] **Step 4: Build and run all three test projects**

Expected: build succeeds; 345 / 24 / 407 passing.

- [ ] **Step 5: Commit**

```bash
git add src/PSMPE.Portal.Infrastructure src/PSMPE.Portal.WebAPI
git commit -m "feat(legacy-claim): claim token provider, claim email and shared sign-in factory"
```

---

## Part B — Backend endpoints

### Task 4: Public self-claim endpoints

**Files:**
- Create: `tests/PSMPE.Portal.WebAPI.IntegrationTests/TestSupport/LegacyMemberTestData.cs`
- Create: `src/PSMPE.Portal.WebAPI/Controllers/LegacyClaimController.cs`
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyClaimControllerTests.cs`

- [ ] **Step 1: Test data helper**

`tests/PSMPE.Portal.WebAPI.IntegrationTests/TestSupport/LegacyMemberTestData.cs`:
```csharp
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Persistence;

namespace PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;

/// <summary>Creates an unclaimed legacy account the way the importer does: no password,
/// unconfirmed email, Member role, approved Member row with a PE number.</summary>
public static class LegacyMemberTestData
{
    private static int _next = 7000;

    public static async Task<(ApplicationUser User, Member Member)> CreateUnclaimedAsync(
        IServiceProvider services, string? email = null, MembershipStatus status = MembershipStatus.Expired)
    {
        using var scope = services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        email ??= $"{Guid.NewGuid():N}@example.com";
        var user = new ApplicationUser
        {
            UserName = email, Email = email, DisplayName = "Legacy Tester",
            IsLegacyImport = true, LegacyImportBatch = "test",
        };
        var created = await users.CreateAsync(user);
        if (!created.Succeeded) throw new InvalidOperationException(string.Join("; ", created.Errors.Select(e => e.Description)));
        await users.AddToRoleAsync(user, RoleNames.Member);

        var member = new Member
        {
            UserId = user.Id, FirstName = "Legacy", LastName = "Tester",
            MembershipNo = "PE" + Interlocked.Increment(ref _next),
            MemberType = MemberTypes.Regular, Status = status, PrcIdVerified = true,
            SubmittedAt = DateTimeOffset.UtcNow.AddYears(-5), ApprovedAt = DateTimeOffset.UtcNow.AddYears(-5),
            LegacyFullName = "TESTER, LEGACY", LegacyMemberClass = "Full",
        };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return (user, member);
    }
}
```

- [ ] **Step 2: Write the failing tests**

`tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyClaimControllerTests.cs`:
```csharp
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PSMPE.Portal.Application.Auth;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

public class LegacyClaimControllerTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public LegacyClaimControllerTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private (HttpClient Client, RecordingEmailSender Sender) ClientWithRecordingEmail()
    {
        var sender = new RecordingEmailSender();
        var client = _factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<IEmailSender>();
            s.AddSingleton<IEmailSender>(sender);
        })).CreateClient();
        return (client, sender);
    }

    private async Task<(Guid UserId, string Token)> RequestLinkAsync(string email)
    {
        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim", new LegacyClaimRequest(email));
        var body = await response.Content.ReadFromJsonAsync<LegacyClaimRequestResponse>();
        Assert.NotNull(body!.DevClaimLink);
        return AuthTestHelpers.ParseVerificationLink(body.DevClaimLink!);
    }

    [Fact]
    public async Task Request_ForUnclaimedLegacy_EmailsALink()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (client, sender) = ClientWithRecordingEmail();

        var response = await client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim", new LegacyClaimRequest(user.Email!));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(user.Email, sender.Recipients);
        var body = await response.Content.ReadFromJsonAsync<LegacyClaimRequestResponse>();
        Assert.Contains("/claim-account?userId=", body!.DevClaimLink);
    }

    [Fact]
    public async Task Request_ForUnknownDeactivatedOrPlaceholder_GivesSameMessageAndSendsNothing()
    {
        var (deceased, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services, status: MembershipStatus.Deactivated);
        var (placeholder, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services, email: $"legacy-pe{Guid.NewGuid():N}@invalid.local");
        var (client, sender) = ClientWithRecordingEmail();
        var known = await (await client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim",
            new LegacyClaimRequest((await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services)).User.Email!)))
            .Content.ReadFromJsonAsync<LegacyClaimRequestResponse>();

        foreach (var email in new[] { $"{Guid.NewGuid()}@example.com", deceased.Email!, placeholder.Email! })
        {
            var response = await client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim", new LegacyClaimRequest(email));
            var body = await response.Content.ReadFromJsonAsync<LegacyClaimRequestResponse>();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(known!.Message, body!.Message);
            Assert.Null(body.DevClaimLink);
            Assert.DoesNotContain(email, sender.Recipients);
        }
    }

    [Fact]
    public async Task Preview_WithValidToken_ShowsNameAndMembershipNo()
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (userId, token) = await RequestLinkAsync(user.Email!);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/preview", new LegacyClaimPreviewRequest(userId, token));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<LegacyClaimPreviewResponse>();
        Assert.Equal(member.MembershipNo, body!.MembershipNo);
        Assert.Equal(user.Email, body.Email);
    }

    [Fact]
    public async Task Preview_WithBadToken_IsRejected()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/preview", new LegacyClaimPreviewRequest(user.Id, "not-a-token"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Complete_ActivatesTheAccount_AndSignsIn()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (userId, token) = await RequestLinkAsync(user.Email!);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(userId, token, "Password123!", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.False(string.IsNullOrEmpty(auth!.Token));
        Assert.False(auth.MustChangePassword);

        using var scope = _factory.Services.CreateScope();
        var reloaded = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(user.Id.ToString());
        Assert.True(reloaded!.EmailConfirmed);
        Assert.NotNull(reloaded.LegacyClaimedAt);
        Assert.Equal(DataPrivacyConsent.CurrentVersion, reloaded.DataPrivacyConsentVersion);

        var login = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(user.Email!, "Password123!"));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Complete_TokenCannotBeReused()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (userId, token) = await RequestLinkAsync(user.Email!);
        await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(userId, token, "Password123!", DataPrivacyConsent: true));

        var again = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(userId, token, "Other123!", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public async Task Complete_WithoutConsent_IsRejected_AndAccountStaysUnclaimed()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (userId, token) = await RequestLinkAsync(user.Email!);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(userId, token, "Password123!", DataPrivacyConsent: false));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var scope = _factory.Services.CreateScope();
        Assert.Null((await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(user.Id.ToString()))!.LegacyClaimedAt);
    }

    [Fact]
    public async Task Complete_WithWeakPassword_ReturnsPolicyErrors()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (userId, token) = await RequestLinkAsync(user.Email!);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(userId, token, "short", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("PasswordTooShort", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Complete_WithAPasswordResetToken_IsRejected()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        string resetToken;
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            resetToken = await users.GeneratePasswordResetTokenAsync((await users.FindByIdAsync(user.Id.ToString()))!);
        }

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/legacy-claim/complete",
            new CompleteLegacyClaimRequest(user.Id, resetToken, "Password123!", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
```

- [ ] **Step 3: Run to verify they fail**

Run: build (-m:1), then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter LegacyClaimControllerTests`
Expected: FAIL — 404s (no controller).

- [ ] **Step 4: Implement the controller**

`src/PSMPE.Portal.WebAPI/Controllers/LegacyClaimController.cs`:
```csharp
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PSMPE.Portal.Application.Auth;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.WebAPI.Extensions;
using PSMPE.Portal.WebAPI.Services;

namespace PSMPE.Portal.WebAPI.Controllers;

/// <summary>
/// Self-service activation of an imported legacy membership record: request a link by email,
/// preview whose record it is, then set a password + give consent. Responses to the request step
/// never reveal whether a record exists.
/// </summary>
[ApiController]
[Route("api/auth/legacy-claim")]
public class LegacyClaimController(
    UserManager<ApplicationUser> userManager,
    IApplicationDbContext db,
    LegacyClaimLinkSender linkSender,
    AuthResponseFactory authResponses,
    IEmailSendThrottle emailSendThrottle,
    IAuditLogService auditLog,
    IWebHostEnvironment env) : ControllerBase
{
    private const string GenericMessage =
        "If a PSMPE membership record matches that email, we've sent a link to activate it. Please check your inbox and spam folder.";

    private const string InvalidLinkMessage =
        "This activation link is invalid or has expired. Request a new one from the \"Claim your membership\" page.";

    private bool ShowDevLinks => !env.IsProduction();

    [HttpPost]
    [EnableRateLimiting(RateLimitingServiceExtensions.AuthEmailSendPolicy)]
    public async Task<ActionResult<LegacyClaimRequestResponse>> RequestClaim(LegacyClaimRequest request, CancellationToken cancellationToken)
    {
        var user = string.IsNullOrWhiteSpace(request.Email) ? null : await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null || LegacyAccount.IsPlaceholderEmail(user.Email) || await FindClaimableMemberAsync(user, cancellationToken) is null)
        {
            return Ok(new LegacyClaimRequestResponse(GenericMessage));
        }

        if (!emailSendThrottle.TryRecordSend(user.Email!))
        {
            await auditLog.RecordAsync("auth.email_throttle.blocked", user.Id, actorIp: null, targetType: null, targetId: null,
                JsonSerializer.Serialize(new { email = user.Email }), cancellationToken);
            return Ok(new LegacyClaimRequestResponse(GenericMessage));
        }

        var (sent, link) = await linkSender.SendAsync(user, cancellationToken);
        if (!sent)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "We couldn't send the email right now. Please try again in a few minutes." });
        }

        await auditLog.RecordAsync("legacy.claim_link_sent", user.Id, actorIp: null, "User", user.Id,
            JsonSerializer.Serialize(new { by = "self" }), cancellationToken);
        return Ok(new LegacyClaimRequestResponse(GenericMessage, ShowDevLinks ? link : null));
    }

    [HttpPost("preview")]
    [EnableRateLimiting(RateLimitingServiceExtensions.AuthIpPolicy)]
    public async Task<ActionResult<LegacyClaimPreviewResponse>> Preview(LegacyClaimPreviewRequest request, CancellationToken cancellationToken)
    {
        var (user, member) = await ResolveValidClaimAsync(request.UserId, request.Token, cancellationToken);
        if (user is null)
        {
            return BadRequest(new { message = InvalidLinkMessage });
        }

        return Ok(new LegacyClaimPreviewResponse(user.DisplayName, member!.MembershipNo, user.Email!));
    }

    [HttpPost("complete")]
    [EnableRateLimiting(RateLimitingServiceExtensions.AuthIpPolicy)]
    public async Task<ActionResult<AuthResponse>> Complete(CompleteLegacyClaimRequest request, CancellationToken cancellationToken)
    {
        if (!request.DataPrivacyConsent)
        {
            return ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                [nameof(CompleteLegacyClaimRequest.DataPrivacyConsent)] = ["Data privacy consent is required to activate your account."],
            }));
        }

        var (user, _) = await ResolveValidClaimAsync(request.UserId, request.Token, cancellationToken);
        if (user is null)
        {
            return BadRequest(new { message = InvalidLinkMessage });
        }

        // AddPasswordAsync runs the password validators and rotates the security stamp, which
        // invalidates this (and any other) claim link.
        var added = await userManager.AddPasswordAsync(user, request.NewPassword);
        if (!added.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(
                added.Errors.ToDictionary(e => e.Code, e => new[] { e.Description })));
        }

        var now = DateTimeOffset.UtcNow;
        user.EmailConfirmed = true;
        user.DataPrivacyConsentAt = now;
        user.DataPrivacyConsentVersion = DataPrivacyConsent.CurrentVersion;
        user.LegacyClaimedAt = now;
        var updated = await userManager.UpdateAsync(user);
        if (!updated.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(
                updated.Errors.ToDictionary(e => e.Code, e => new[] { e.Description })));
        }

        await auditLog.RecordAsync("legacy.claimed", user.Id, actorIp: null, "User", user.Id,
            JsonSerializer.Serialize(new { by = "self" }), cancellationToken);
        return Ok(await authResponses.CreateAsync(user));
    }

    private async Task<Member?> FindClaimableMemberAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        if (!LegacyAccount.IsUnclaimed(user))
        {
            return null;
        }

        var member = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.UserId == user.Id, cancellationToken);
        return member is null || member.Status == MembershipStatus.Deactivated ? null : member;
    }

    private async Task<(ApplicationUser? User, Member? Member)> ResolveValidClaimAsync(Guid userId, string token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return (null, null);
        }

        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return (null, null);
        }

        var member = await FindClaimableMemberAsync(user, cancellationToken);
        if (member is null
            || !await userManager.VerifyUserTokenAsync(user, LegacyAccount.ClaimTokenProvider, LegacyAccount.ClaimTokenPurpose, token))
        {
            return (null, null);
        }

        return (user, member);
    }
}
```

- [ ] **Step 5: Run tests to verify they pass**

Run: build (-m:1), then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter LegacyClaimControllerTests`
Expected: PASS (9 tests). Then the full WebAPI.IntegrationTests project.

- [ ] **Step 6: Commit**

```bash
git add src/PSMPE.Portal.WebAPI/Controllers/LegacyClaimController.cs tests/PSMPE.Portal.WebAPI.IntegrationTests/TestSupport/LegacyMemberTestData.cs tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyClaimControllerTests.cs
git commit -m "feat(legacy-claim): public claim request, preview and completion"
```

---

### Task 5: Login, Register and change-password for legacy accounts

**Files:**
- Modify: `src/PSMPE.Portal.WebAPI/Controllers/AuthController.cs` (Login, Register, VerifyEmail)
- Modify: `src/PSMPE.Portal.WebAPI/Controllers/AccountController.cs` (ChangeMyPassword)
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/Auth/AuthControllerTests.cs` (append)

- [ ] **Step 1: Write the failing tests** (append inside `AuthControllerTests`; add `using PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;` if missing)

```csharp
    [Fact]
    public async Task Login_ForUnclaimedLegacyAccount_PointsToTheClaimPage()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(user.Email!, "anything123A"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("LEGACY_UNCLAIMED", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Register_WithUnclaimedLegacyEmail_PointsToTheClaimPage()
    {
        var (user, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);

        var response = await _client.PostAsJsonFromNewClientIpAsync("/api/auth/register",
            new RegisterRequest(user.Email!, "Password123!", "Someone", DataPrivacyConsent: true));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal("LEGACY_UNCLAIMED_ACCOUNT", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Login_CarriesMustChangePassword_AndChangingThePasswordClearsIt()
    {
        var email = $"{Guid.NewGuid()}@example.com";
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            // No role on purpose: a Member-role account without a Member row would be stopped by
            // MembershipAccessMiddleware, which is not what this test is about.
            var user = new ApplicationUser { UserName = email, Email = email, DisplayName = "Temp", EmailConfirmed = true, MustChangePassword = true };
            await users.CreateAsync(user, "Temp1234A");
        }

        var first = await (await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, "Temp1234A")))
            .Content.ReadFromJsonAsync<AuthResponse>();
        Assert.True(first!.MustChangePassword);

        var change = new HttpRequestMessage(HttpMethod.Post, "/api/account/me/password")
        {
            Content = JsonContent.Create(new { currentPassword = "Temp1234A", newPassword = "NewPass123A" }),
        }.WithBearer(first.Token);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(change)).StatusCode);

        var second = await (await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, "NewPass123A")))
            .Content.ReadFromJsonAsync<AuthResponse>();
        Assert.False(second!.MustChangePassword);
    }
```
(If `AuthControllerTests` names its fields differently than `_factory` / `_client`, use its actual names. Add `using System.Net.Http.Json;`, `using Microsoft.AspNetCore.Identity;`, `using PSMPE.Portal.Domain.Enums;` if missing.)

- [ ] **Step 2: Run to verify they fail**

Run: build (-m:1), then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter "FullyQualifiedName~AuthControllerTests&(FullyQualifiedName~Legacy|FullyQualifiedName~MustChangePassword)"`
Expected: 3 FAIL (401 instead of 403; generic 409 without code; MustChangePassword false/never cleared).

- [ ] **Step 3: Implement**

`AuthController.Login` — directly after the `if (user is null) { return Unauthorized(...) }` block, add:
```csharp
        if (IsUnclaimedLegacy(user))
        {
            // An imported legacy record has no password yet. Saying so (instead of the generic
            // failure) is what gets a senior member to the claim page; Register already reveals
            // that the email exists, so this leaks nothing new.
            return StatusCode(403, new
            {
                message = "This membership record hasn't been activated yet. Use \"Claim your membership\" to set your password.",
                code = "LEGACY_UNCLAIMED",
            });
        }
```
At the end of `Login` and of `VerifyEmail`, change `new AuthResponse(token, expiresAt, user.Email!, user.DisplayName, roles.ToList(), permissions.ToList())` to pass `user.MustChangePassword` as the final argument.

`AuthController.Register` — replace
```csharp
        if (existing is not null)
        {
            return Conflict(new { message = "An account with this email already exists." });
        }
```
with
```csharp
        if (existing is not null)
        {
            if (IsUnclaimedLegacy(existing))
            {
                return Conflict(new
                {
                    message = "This email belongs to an existing PSMPE membership record. Use \"Claim your membership\" to activate it instead of registering again.",
                    code = "LEGACY_UNCLAIMED_ACCOUNT",
                });
            }

            return Conflict(new { message = "An account with this email already exists." });
        }
```

`AccountController.ChangeMyPassword` — after `await userManager.SetLockoutEndDateAsync(user, null);` add:
```csharp
        if (user.MustChangePassword)
        {
            user.MustChangePassword = false;
            await userManager.UpdateAsync(user);
        }
```

- [ ] **Step 4: Run tests to verify they pass**

Run the filter above, then the full WebAPI.IntegrationTests project.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/PSMPE.Portal.WebAPI/Controllers/AuthController.cs src/PSMPE.Portal.WebAPI/Controllers/AccountController.cs tests/PSMPE.Portal.WebAPI.IntegrationTests/Auth/AuthControllerTests.cs
git commit -m "feat(legacy-claim): point legacy members to claim, enforce temporary password change"
```

---

### Task 6: Admin legacy-member endpoints

**Files:**
- Create: `src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs`
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyMembersControllerTests.cs`

- [ ] **Step 1: Write the failing tests**

Before writing, open `src/PSMPE.Portal.Infrastructure/Persistence/Seed/IdentitySeeder.cs` and confirm the `Admin` role is granted `members:manage` and `members:view`. If not, use `RoleNames.SuperAdmin` in `AdminTokenAsync` below.

`tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyMembersControllerTests.cs`:
```csharp
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Application.Auth;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

public class LegacyMembersControllerTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public LegacyMembersControllerTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<string> TokenForAsync(string role)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return (await _client.CreatePrivilegedUserAsync(users, role)).Token;
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url).WithBearer(token);
        if (body is not null) request.Content = JsonContent.Create(body);
        return _client.SendAsync(request);
    }

    private async Task<ApplicationUser> ReloadAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(userId.ToString()))!;
    }

    [Fact]
    public async Task Get_ReturnsLegacyDetails()
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var dto = await (await SendAsync(HttpMethod.Get, $"/api/admin/legacy-members/{member.Id}", token))
            .Content.ReadFromJsonAsync<LegacyAccountDto>();

        Assert.True(dto!.IsLegacy);
        Assert.False(dto.IsClaimed);
        Assert.Equal(user.Email, dto.Email);
        Assert.Equal("TESTER, LEGACY", dto.LegacyFullName);
        Assert.Equal("Expired", dto.MemberStatus);
    }

    [Fact]
    public async Task Endpoints_RequireMemberManagement()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Member);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(null));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ClaimLink_ToExistingEmail_ReturnsALink()
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<SendLegacyClaimLinkResponse>();
        Assert.Equal(user.Email, body!.SentTo);
        Assert.Contains("/claim-account?userId=", body.DevClaimLink);
    }

    [Fact]
    public async Task ClaimLink_WithNewEmail_ChangesTheEmailFirst()
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services, email: $"legacy-pe{Guid.NewGuid():N}@invalid.local");
        var token = await TokenForAsync(RoleNames.Admin);
        var newEmail = $"{Guid.NewGuid()}@example.com";

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(newEmail));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reloaded = await ReloadAsync(user.Id);
        Assert.Equal(newEmail, reloaded.Email);
        Assert.Equal(newEmail, reloaded.UserName);
        Assert.False(reloaded.EmailConfirmed);
    }

    [Fact]
    public async Task ClaimLink_PlaceholderWithoutNewEmail_IsRejected()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services, email: $"legacy-pe{Guid.NewGuid():N}@invalid.local");
        var token = await TokenForAsync(RoleNames.Admin);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(null));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("EMAIL_REQUIRED", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ClaimLink_EmailUsedByAnotherAccount_IsRejected()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (other, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(other.Email));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("EMAIL_IN_USE", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ClaimLink_ForAlreadyClaimedAccount_IsRejected()
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var u = await users.FindByIdAsync(user.Id.ToString());
            u!.LegacyClaimedAt = DateTimeOffset.UtcNow;
            await users.UpdateAsync(u);
        }
        var token = await TokenForAsync(RoleNames.Admin);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(null));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("LEGACY_ALREADY_CLAIMED", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AssistedActivation_ActivatesWithATemporaryPasswordThatMustBeChanged()
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services, email: $"legacy-pe{Guid.NewGuid():N}@invalid.local");
        var token = await TokenForAsync(RoleNames.Admin);
        var email = $"{Guid.NewGuid()}@example.com";

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/assisted-activation", token,
            new AssistedActivationRequest(email, "Phone"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<AssistedActivationResponse>();
        Assert.Equal(email, body!.Email);
        var reloaded = await ReloadAsync(user.Id);
        Assert.True(reloaded.EmailConfirmed);
        Assert.True(reloaded.MustChangePassword);
        Assert.NotNull(reloaded.LegacyClaimedAt);
        Assert.Equal(DataPrivacyConsent.CurrentVersion, reloaded.DataPrivacyConsentVersion);

        var login = await (await _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, body.TemporaryPassword)))
            .Content.ReadFromJsonAsync<AuthResponse>();
        Assert.True(login!.MustChangePassword);
    }

    [Theory]
    [InlineData("", "Phone", "EMAIL_REQUIRED")]
    [InlineData("someone@example.com", "", "IDENTITY_CHECK_REQUIRED")]
    [InlineData("someone@example.com", "Guess", "IDENTITY_CHECK_REQUIRED")]
    public async Task AssistedActivation_RejectsMissingInputs(string email, string identityCheck, string code)
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/assisted-activation", token,
            new AssistedActivationRequest(email, identityCheck));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(code, await response.Content.ReadAsStringAsync());
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: build (-m:1), then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter LegacyMembersControllerTests`
Expected: FAIL — 404s.

- [ ] **Step 3: Implement**

Check how other controllers apply `[RequirePermission(...)]` (e.g. `MembersController`) and which namespace it lives in; use the same.

`src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs`:
```csharp
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Authorization;
using PSMPE.Portal.WebAPI.Services;

namespace PSMPE.Portal.WebAPI.Controllers;

/// <summary>
/// Staff actions for imported legacy members, keyed by Member id: view the legacy details, send a
/// claim link (optionally to a corrected email), or activate the account for a member who can't do
/// it themselves (temporary password + forced change). Identity is checked by staff offline.
/// </summary>
[ApiController]
[Authorize]
[Route("api/admin/legacy-members")]
public class LegacyMembersController(
    IApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    LegacyClaimLinkSender linkSender,
    IAuditLogService auditLog,
    IWebHostEnvironment env) : ControllerBase
{
    private bool ShowDevLinks => !env.IsProduction();

    private Guid? CallerId => Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    [HttpGet("{memberId:guid}")]
    [RequirePermission(Permissions.Members.View)]
    public async Task<ActionResult<LegacyAccountDto>> Get(Guid memberId, CancellationToken cancellationToken)
    {
        var member = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId, cancellationToken);
        var user = member is null ? null : await userManager.FindByIdAsync(member.UserId.ToString());
        if (member is null || user is null)
        {
            return NotFound();
        }

        return Ok(new LegacyAccountDto(
            user.IsLegacyImport, user.LegacyClaimedAt is not null, user.LegacyClaimedAt, user.Email ?? "",
            LegacyAccount.IsPlaceholderEmail(user.Email), member.LegacyFullName, member.LegacyMemberClass,
            member.LegacyNotes, user.LegacyImportBatch, member.Status.ToString()));
    }

    [HttpPost("{memberId:guid}/claim-link")]
    [RequirePermission(Permissions.Members.Manage)]
    public async Task<ActionResult<SendLegacyClaimLinkResponse>> SendClaimLink(
        Guid memberId, SendLegacyClaimLinkRequest request, CancellationToken cancellationToken)
    {
        var (member, user, error) = await LoadUnclaimedAsync(memberId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var newEmail = request.Email?.Trim();
        if (!string.IsNullOrEmpty(newEmail))
        {
            var changeError = await ChangeEmailAsync(user!, newEmail);
            if (changeError is not null)
            {
                return changeError;
            }
        }
        else if (LegacyAccount.IsPlaceholderEmail(user!.Email))
        {
            return BadRequest(new { message = "This member has no email on file. Enter their current email address.", code = "EMAIL_REQUIRED" });
        }

        var (sent, link) = await linkSender.SendAsync(user!, cancellationToken);
        if (!sent)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = "The email could not be sent right now. Please try again in a few minutes." });
        }

        await auditLog.RecordAsync("legacy.claim_link_sent", CallerId, actorIp: null, "Member", member!.Id,
            JsonSerializer.Serialize(new { by = "admin", emailChanged = !string.IsNullOrEmpty(newEmail) }), cancellationToken);
        return Ok(new SendLegacyClaimLinkResponse(user!.Email!, ShowDevLinks ? link : null));
    }

    [HttpPost("{memberId:guid}/assisted-activation")]
    [RequirePermission(Permissions.Members.Manage)]
    public async Task<ActionResult<AssistedActivationResponse>> AssistedActivation(
        Guid memberId, AssistedActivationRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email?.Trim() ?? "";
        if (email == "" || LegacyAccount.IsPlaceholderEmail(email))
        {
            return BadRequest(new { message = "Enter the email address the member will sign in with.", code = "EMAIL_REQUIRED" });
        }

        if (!LegacyAccount.IdentityChecks.Contains(request.IdentityCheck))
        {
            return BadRequest(new { message = "Choose how you confirmed the member's identity.", code = "IDENTITY_CHECK_REQUIRED" });
        }

        var (member, user, error) = await LoadUnclaimedAsync(memberId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var changeError = await ChangeEmailAsync(user!, email);
        if (changeError is not null)
        {
            return changeError;
        }

        var temporaryPassword = TemporaryPasswordGenerator.Generate();
        var added = await userManager.AddPasswordAsync(user!, temporaryPassword);
        if (!added.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(added.Errors.ToDictionary(e => e.Code, e => new[] { e.Description })));
        }

        var now = DateTimeOffset.UtcNow;
        user!.EmailConfirmed = true;
        user.MustChangePassword = true;
        // Consent given verbally to staff; who recorded it and how identity was checked go to the audit log.
        user.DataPrivacyConsentAt = now;
        user.DataPrivacyConsentVersion = DataPrivacyConsent.CurrentVersion;
        user.LegacyClaimedAt = now;
        var updated = await userManager.UpdateAsync(user);
        if (!updated.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(updated.Errors.ToDictionary(e => e.Code, e => new[] { e.Description })));
        }

        await auditLog.RecordAsync("legacy.assisted_activation", CallerId, actorIp: null, "Member", member!.Id,
            JsonSerializer.Serialize(new { identityCheck = request.IdentityCheck, consent = "verbal", recordedBy = CallerId }), cancellationToken);
        return Ok(new AssistedActivationResponse(user.Email!, temporaryPassword));
    }

    private async Task<(Member? Member, ApplicationUser? User, ActionResult? Error)> LoadUnclaimedAsync(Guid memberId, CancellationToken cancellationToken)
    {
        var member = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId, cancellationToken);
        var user = member is null ? null : await userManager.FindByIdAsync(member.UserId.ToString());
        if (member is null || user is null)
        {
            return (null, null, NotFound());
        }

        if (!user.IsLegacyImport)
        {
            return (null, null, BadRequest(new { message = "This member is not an imported legacy record.", code = "NOT_LEGACY" }));
        }

        if (user.LegacyClaimedAt is not null)
        {
            return (null, null, Conflict(new { message = "This record has already been activated.", code = "LEGACY_ALREADY_CLAIMED" }));
        }

        if (member.Status == MembershipStatus.Deactivated)
        {
            return (null, null, BadRequest(new { message = "This record is deactivated (deceased) and cannot be activated.", code = "LEGACY_DEACTIVATED" }));
        }

        return (member, user, null);
    }

    /// <returns>null on success, otherwise the error response.</returns>
    private async Task<ActionResult?> ChangeEmailAsync(ApplicationUser user, string email)
    {
        email = email.ToLowerInvariant();
        if (string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!LegacyRowValidator.IsValidEmail(email))
        {
            return BadRequest(new { message = "Enter a valid email address.", code = "EMAIL_INVALID" });
        }

        var existing = await userManager.FindByEmailAsync(email);
        if (existing is not null && existing.Id != user.Id)
        {
            return Conflict(new { message = "Another portal account already uses this email.", code = "EMAIL_IN_USE" });
        }

        var result = await userManager.SetEmailAsync(user, email);
        if (result.Succeeded)
        {
            result = await userManager.SetUserNameAsync(user, email);
        }

        return result.Succeeded
            ? null
            : ValidationProblem(new ValidationProblemDetails(result.Errors.ToDictionary(e => e.Code, e => new[] { e.Description })));
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

Run the filter above, then all three test projects.
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyMembersControllerTests.cs
git commit -m "feat(legacy-claim): admin legacy-member details, claim links and assisted activation"
```

---

## Part C — Frontend

### Task 7: Types, API clients and auth context

**Files:**
- Create: `apps/web/src/core/types/legacy.ts`
- Create: `apps/web/src/core/api/endpoints/legacyClaimApi.ts`, `apps/web/src/core/api/endpoints/legacyMembersApi.ts`
- Modify: `apps/web/src/core/types/auth.ts`, `apps/web/src/core/auth/AuthContext.tsx`

- [ ] **Step 1: Types**

`apps/web/src/core/types/legacy.ts`:
```ts
export interface LegacyClaimRequestResponse {
  message: string
  devClaimLink?: string | null
}

export interface LegacyClaimPreview {
  displayName: string
  membershipNo: string | null
  email: string
}

export interface CompleteLegacyClaimRequest {
  userId: string
  token: string
  newPassword: string
  dataPrivacyConsent: boolean
}

export interface LegacyAccount {
  isLegacy: boolean
  isClaimed: boolean
  claimedAt: string | null
  email: string
  hasPlaceholderEmail: boolean
  legacyFullName: string | null
  legacyMemberClass: string | null
  legacyNotes: string | null
  importBatch: string | null
  memberStatus: string
}

export interface SendLegacyClaimLinkResponse {
  sentTo: string
  devClaimLink?: string | null
}

export interface AssistedActivationResponse {
  email: string
  temporaryPassword: string
}

/** Must match LegacyAccount.IdentityChecks on the server. */
export const IdentityChecks = [
  { value: 'PrcIdSeen', label: 'PRC ID seen' },
  { value: 'Phone', label: 'Phone call' },
  { value: 'VideoCall', label: 'Video call' },
  { value: 'WalkIn', label: 'Walk-in' },
] as const
```

In `apps/web/src/core/types/auth.ts`, add a field to `AuthResponse` and to `AuthUser`:
```ts
  /** True after a staff-assisted activation: the app forces a password change first. */
  mustChangePassword?: boolean
```

- [ ] **Step 2: API clients**

`apps/web/src/core/api/endpoints/legacyClaimApi.ts`:
```ts
import { apiClient } from '../apiClient'
import type { AuthResponse } from '../../types/auth'
import type { CompleteLegacyClaimRequest, LegacyClaimPreview, LegacyClaimRequestResponse } from '../../types/legacy'

/** Public endpoints for activating an imported legacy membership record. */
export const legacyClaimApi = {
  requestClaim: (email: string) =>
    apiClient.post<LegacyClaimRequestResponse>('/api/auth/legacy-claim', { email }).then((res) => res.data),

  preview: (userId: string, token: string) =>
    apiClient.post<LegacyClaimPreview>('/api/auth/legacy-claim/preview', { userId, token }).then((res) => res.data),

  complete: (request: CompleteLegacyClaimRequest) =>
    apiClient.post<AuthResponse>('/api/auth/legacy-claim/complete', request).then((res) => res.data),
}
```

`apps/web/src/core/api/endpoints/legacyMembersApi.ts`:
```ts
import { apiClient } from '../apiClient'
import type { AssistedActivationResponse, LegacyAccount, SendLegacyClaimLinkResponse } from '../../types/legacy'

/** Staff actions on imported legacy members (keyed by member id). */
export const legacyMembersApi = {
  getAccount: (memberId: string) =>
    apiClient.get<LegacyAccount>(`/api/admin/legacy-members/${memberId}`).then((res) => res.data),

  sendClaimLink: (memberId: string, email?: string) =>
    apiClient
      .post<SendLegacyClaimLinkResponse>(`/api/admin/legacy-members/${memberId}/claim-link`, { email: email || null })
      .then((res) => res.data),

  activateForMember: (memberId: string, email: string, identityCheck: string) =>
    apiClient
      .post<AssistedActivationResponse>(`/api/admin/legacy-members/${memberId}/assisted-activation`, { email, identityCheck })
      .then((res) => res.data),
}
```

- [ ] **Step 3: Auth context**

In `apps/web/src/core/auth/AuthContext.tsx`:
1. Import: `import { legacyClaimApi } from '../api/endpoints/legacyClaimApi'` and `import type { CompleteLegacyClaimRequest } from '../types/legacy'`; add `AuthResponse` to the `../types/auth` type import.
2. Add to `AuthContextValue`:
   ```ts
     /** Activates a legacy record from its claim link and signs the member in. */
     completeLegacyClaim: (request: CompleteLegacyClaimRequest) => Promise<void>
     /** Called after a forced password change succeeds. */
     clearMustChangePassword: () => void
   ```
3. Add a helper above `login` and use it in `login` and `verifyEmail` instead of the inline object literals:
   ```ts
  const persistResponse = useCallback(
    (response: AuthResponse) =>
      persist(response.token, {
        email: response.email,
        displayName: response.displayName,
        roles: response.roles,
        permissions: response.permissions,
        mustChangePassword: response.mustChangePassword ?? false,
      }),
    [persist],
  )
   ```
   e.g. `login` becomes `async (request) => persistResponse(await authApi.login(request))` with deps `[persistResponse]`; same for `verifyEmail`.
4. Add:
   ```ts
  const completeLegacyClaim = useCallback(
    async (request: CompleteLegacyClaimRequest) => persistResponse(await legacyClaimApi.complete(request)),
    [persistResponse],
  )

  const clearMustChangePassword = useCallback(() => {
    setUser((current) => {
      if (current === null) return current
      const next = { ...current, mustChangePassword: false }
      localStorage.setItem(USER_STORAGE_KEY, JSON.stringify(next))
      return next
    })
  }, [])
   ```
5. Add `completeLegacyClaim` and `clearMustChangePassword` to the `useMemo` value object and its dependency array.

- [ ] **Step 4: Verify**

Run: `cd apps/web && npm run build && npm run lint`
Expected: both succeed with no new errors.

- [ ] **Step 5: Commit**

```bash
git add apps/web/src/core/types apps/web/src/core/api/endpoints/legacyClaimApi.ts apps/web/src/core/api/endpoints/legacyMembersApi.ts apps/web/src/core/auth/AuthContext.tsx
git commit -m "feat(legacy-claim): web types, API clients and auth context support"
```

---

### Task 8: Claim pages, routes, Login and Register links

**Files:**
- Create: `apps/web/src/core/pages/ClaimMembershipPage.tsx`, `apps/web/src/core/pages/ClaimAccountSetupPage.tsx`
- Modify: `apps/web/src/core/routes/router.tsx`, `apps/web/src/integrations/template/pages/LoginPage.tsx`, `apps/web/src/core/pages/RegisterPage.tsx`

- [ ] **Step 1: Claim request page**

`apps/web/src/core/pages/ClaimMembershipPage.tsx`:
```tsx
import { useState, type FormEvent } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { isAxiosError } from 'axios'
import { LuChevronLeft } from 'react-icons/lu'
import { legacyClaimApi } from '../api/endpoints/legacyClaimApi'
import { AuthSplitLayout, AuthTextInput, PageMeta } from '../../integrations/template'

/** Step 1 of activating an imported legacy membership record: request a link by email. */
export function ClaimMembershipPage() {
  const [searchParams] = useSearchParams()
  const [email, setEmail] = useState(searchParams.get('email') ?? '')
  const [submitting, setSubmitting] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const [devLink, setDevLink] = useState<string | null>(null)

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault()
    setSubmitting(true)
    try {
      const response = await legacyClaimApi.requestClaim(email)
      setMessage(response.message)
      setDevLink(response.devClaimLink ?? null)
    } catch (err) {
      setMessage(
        (isAxiosError(err) && (err.response?.data as { message?: string } | undefined)?.message) ||
          'Could not process your request right now. Please try again in a moment.',
      )
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <>
      <PageMeta title="Claim Your Membership" />
      <AuthSplitLayout heading="Claim Your Membership" subheading="Already a PSMPE member? Activate your existing record.">
        {message ? (
          <div className="w-full">
            <p className="text-sm text-default-600 mb-4">{message}</p>
            {devLink && (
              <p className="text-xs text-default-500 mb-4 break-all">
                Dev only (no email provider configured):{' '}
                <a href={devLink} className="text-primary underline">
                  {devLink}
                </a>
              </p>
            )}
            <p className="text-sm text-default-500 mb-4">
              No email arrived, or you no longer use that address? Contact your chapter or the PSMPE office — staff can
              activate your account for you.
            </p>
            <p className="text-center text-sm text-default-500">
              <Link to="/login" className="font-semibold text-primary">
                Back to sign in
              </Link>
            </p>
          </div>
        ) : (
          <form onSubmit={handleSubmit} className="text-start w-full">
            <p className="text-sm text-default-600 mb-4">
              Enter the email address you gave PSMPE. We'll send you a link to set your password.
            </p>
            <AuthTextInput
              label="Email you gave PSMPE"
              type="email"
              id="email"
              placeholder="you@example.com"
              autoComplete="email"
              required
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
            <p className="text-xs text-default-500 mt-3">
              No email on file, or it no longer works? Contact your chapter or the PSMPE office — staff can activate your
              account for you.
            </p>
            <div className="flex justify-between items-center mt-8">
              <Link to="/login" className="inline-flex justify-center items-center gap-1 text-primary hover:text-primary/80 font-semibold">
                <LuChevronLeft className="size-4" aria-hidden="true" /> Back to sign in
              </Link>
              <button type="submit" disabled={submitting} className="btn bg-primary text-white min-h-11 disabled:opacity-70">
                {submitting ? 'Sending…' : 'Send Activation Link'}
              </button>
            </div>
          </form>
        )}
      </AuthSplitLayout>
    </>
  )
}
```

- [ ] **Step 2: Account setup page**

`apps/web/src/core/pages/ClaimAccountSetupPage.tsx`:
```tsx
import { useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { isAxiosError } from 'axios'
import { useAuth } from '../auth/useAuth'
import { legacyClaimApi } from '../api/endpoints/legacyClaimApi'
import type { LegacyClaimPreview } from '../types/legacy'
import { DataPrivacyConsentText } from '../constants/dataPrivacyConsent'
import { AuthSplitLayout, AuthTextInput, PageMeta } from '../../integrations/template'

function errorText(err: unknown, fallback: string): string {
  if (!isAxiosError(err) || !err.response) return 'Could not reach the server. Please check your connection and try again.'
  const data = err.response.data as { message?: string; errors?: Record<string, string[]> } | undefined
  if (data?.errors) return Object.values(data.errors).flat().join(' ')
  return data?.message ?? fallback
}

/** Step 2: opened from the emailed link. Shows whose record it is, then sets password + consent. */
export function ClaimAccountSetupPage() {
  const [searchParams] = useSearchParams()
  const userId = searchParams.get('userId') ?? ''
  const token = searchParams.get('token') ?? ''
  const { completeLegacyClaim } = useAuth()
  const navigate = useNavigate()

  const [preview, setPreview] = useState<LegacyClaimPreview | null>(null)
  const [linkError, setLinkError] = useState<string | null>(null)
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [consent, setConsent] = useState(false)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    if (!userId || !token) {
      setLinkError('This activation link is incomplete. Please open the link from your email again.')
      return
    }
    legacyClaimApi
      .preview(userId, token)
      .then(setPreview)
      .catch((err) => setLinkError(errorText(err, 'This activation link is invalid or has expired.')))
  }, [userId, token])

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault()
    setError(null)
    if (password !== confirm) {
      setError('The two passwords do not match.')
      return
    }
    if (!consent) {
      setError('Please agree to the data privacy notice to continue.')
      return
    }
    setSubmitting(true)
    try {
      await completeLegacyClaim({ userId, token, newPassword: password, dataPrivacyConsent: true })
      navigate('/profile', { state: { justClaimed: true } })
    } catch (err) {
      setError(errorText(err, 'Could not activate your account. Please try again.'))
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <>
      <PageMeta title="Activate Your Account" />
      <AuthSplitLayout heading="Activate Your Account" subheading="Set a password for your PSMPE membership record.">
        {linkError ? (
          <div className="w-full">
            <p className="text-sm text-danger mb-4">{linkError}</p>
            <p className="text-center text-sm">
              <Link to="/claim-membership" className="font-semibold text-primary">
                Request a new activation link
              </Link>
            </p>
          </div>
        ) : !preview ? (
          <p className="text-sm text-default-500">Checking your link…</p>
        ) : (
          <form onSubmit={handleSubmit} className="text-start w-full">
            <dl className="text-sm mb-6 grid grid-cols-[auto_1fr] gap-x-4 gap-y-1">
              <dt className="text-default-500">Name</dt>
              <dd className="font-semibold">{preview.displayName}</dd>
              <dt className="text-default-500">Membership No.</dt>
              <dd className="font-semibold">{preview.membershipNo ?? '—'}</dd>
              <dt className="text-default-500">Sign-in email</dt>
              <dd className="font-semibold break-all">{preview.email}</dd>
            </dl>
            <AuthTextInput label="New password" type="password" id="password" autoComplete="new-password" required
              value={password} onChange={(e) => setPassword(e.target.value)} />
            <div className="mt-4">
              <AuthTextInput label="Confirm password" type="password" id="confirm" autoComplete="new-password" required
                value={confirm} onChange={(e) => setConfirm(e.target.value)} />
            </div>
            <p className="text-xs text-default-500 mt-2">At least 8 characters, with an uppercase letter, a lowercase letter and a number.</p>
            <div className="mt-6 max-h-48 overflow-y-auto rounded border border-default-200 p-3 text-xs text-default-600">
              <DataPrivacyConsentText />
            </div>
            <label className="flex items-start gap-2 mt-3 text-sm">
              <input type="checkbox" className="mt-1" checked={consent} onChange={(e) => setConsent(e.target.checked)} />
              <span>I have read and agree to the data privacy notice.</span>
            </label>
            {error && <p className="text-sm text-danger mt-4">{error}</p>}
            <button type="submit" disabled={submitting} className="btn bg-primary text-white w-full min-h-11 mt-6 disabled:opacity-70">
              {submitting ? 'Activating…' : 'Activate My Account'}
            </button>
          </form>
        )}
      </AuthSplitLayout>
    </>
  )
}
```
(Check `AuthTextInput`'s props in `integrations/template/components/shared/AuthTextInput.tsx`; if it doesn't forward `type`/`autoComplete`/`required`, pass what it supports — ForgotPasswordPage shows the supported usage.)

- [ ] **Step 3: Routes**

In `router.tsx`, import both pages and add next to `/reset-password`:
```tsx
  { path: '/claim-membership', element: <ClaimMembershipPage /> },
  { path: '/claim-account', element: <ClaimAccountSetupPage /> },
```

- [ ] **Step 4: Login and Register**

`integrations/template/pages/LoginPage.tsx`:
- In the `catch`, add a branch next to the `EMAIL_NOT_CONFIRMED` one:
  ```tsx
        } else if (err.response?.status === 403 && (err.response.data as { code?: string } | undefined)?.code === 'LEGACY_UNCLAIMED') {
          setError('This membership record hasn\'t been activated yet. Use "Claim your membership" below to set your password.')
  ```
- Next to the existing "register" link at the bottom, add a line:
  ```tsx
          <p className="text-center text-sm text-default-500 mt-2">
            Existing PSMPE member, first time here?{' '}
            <Link to="/claim-membership" className="font-semibold text-primary">
              Claim your membership
            </Link>
          </p>
  ```

`core/pages/RegisterPage.tsx`:
- Add state `const [claimEmail, setClaimEmail] = useState<string | null>(null)`.
- In the `catch`, before the generic 409 branch:
  ```tsx
      if (isAxiosError(err) && err.response?.status === 409 && err.response.data?.code === 'LEGACY_UNCLAIMED_ACCOUNT') {
        setError(err.response.data.message)
        setClaimEmail(email)
      } else
  ```
  (chain it into the existing `if … else if` so other branches stay unchanged; use the page's actual email state variable name.)
- Where `error` is rendered, add below it:
  ```tsx
        {claimEmail && (
          <Link to={`/claim-membership?email=${encodeURIComponent(claimEmail)}`} className="text-sm font-semibold text-primary">
            Claim your membership instead
          </Link>
        )}
  ```
  (import `Link` from `react-router-dom` if not already imported.)

- [ ] **Step 5: Verify**

Run: `cd apps/web && npm run build && npm run lint` — both succeed.

- [ ] **Step 6: Commit**

```bash
git add apps/web/src/core/pages/ClaimMembershipPage.tsx apps/web/src/core/pages/ClaimAccountSetupPage.tsx apps/web/src/core/routes/router.tsx apps/web/src/integrations/template/pages/LoginPage.tsx apps/web/src/core/pages/RegisterPage.tsx
git commit -m "feat(legacy-claim): claim membership pages and links from sign-in and register"
```

---

### Task 9: Forced password change gate and profile welcome banner

**Files:**
- Create: `apps/web/src/core/auth/MustChangePasswordGate.tsx`
- Modify: `apps/web/src/core/routes/router.tsx`, `apps/web/src/core/pages/MyProfilePage.tsx`

- [ ] **Step 1: Gate**

`apps/web/src/core/auth/MustChangePasswordGate.tsx`:
```tsx
import { useState, type FormEvent } from 'react'
import { Outlet } from 'react-router-dom'
import { isAxiosError } from 'axios'
import { useAuth } from './useAuth'
import { accountApi } from '../api/endpoints/accountApi'
import { AuthSplitLayout, AuthTextInput, PageMeta } from '../../integrations/template'

/**
 * After a staff-assisted activation the member signs in with a temporary password. Until they
 * choose their own, nothing else in the app is shown. Sits directly under ProtectedRoute.
 */
export function MustChangePasswordGate() {
  const { user, clearMustChangePassword, logout } = useAuth()
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [confirm, setConfirm] = useState('')
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)

  if (!user?.mustChangePassword) {
    return <Outlet />
  }

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault()
    setError(null)
    if (next !== confirm) {
      setError('The two new passwords do not match.')
      return
    }
    setSubmitting(true)
    try {
      await accountApi.changePassword({ currentPassword: current, newPassword: next })
      clearMustChangePassword()
    } catch (err) {
      const data = isAxiosError(err) ? (err.response?.data as { message?: string; errors?: Record<string, string[]> } | undefined) : undefined
      setError(data?.errors ? Object.values(data.errors).flat().join(' ') : data?.message ?? 'Could not change your password. Please try again.')
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <>
      <PageMeta title="Choose Your Password" />
      <AuthSplitLayout heading="Choose Your Password" subheading="You signed in with a temporary password. Please choose your own to continue.">
        <form onSubmit={handleSubmit} className="text-start w-full">
          <AuthTextInput label="Temporary password" type="password" id="current" autoComplete="current-password" required
            value={current} onChange={(e) => setCurrent(e.target.value)} />
          <div className="mt-4">
            <AuthTextInput label="New password" type="password" id="new" autoComplete="new-password" required
              value={next} onChange={(e) => setNext(e.target.value)} />
          </div>
          <div className="mt-4">
            <AuthTextInput label="Confirm new password" type="password" id="confirm" autoComplete="new-password" required
              value={confirm} onChange={(e) => setConfirm(e.target.value)} />
          </div>
          <p className="text-xs text-default-500 mt-2">At least 8 characters, with an uppercase letter, a lowercase letter and a number.</p>
          {error && <p className="text-sm text-danger mt-4">{error}</p>}
          <button type="submit" disabled={submitting} className="btn bg-primary text-white w-full min-h-11 mt-6 disabled:opacity-70">
            {submitting ? 'Saving…' : 'Save Password'}
          </button>
          <button type="button" onClick={logout} className="btn w-full mt-2 text-default-600">
            Sign out
          </button>
        </form>
      </AuthSplitLayout>
    </>
  )
}
```

- [ ] **Step 2: Wire it in**

In `router.tsx`, import `MustChangePasswordGate` and wrap the existing `DataPrivacyConsentGate` route object: the `ProtectedRoute` element's `children` becomes
```tsx
    children: [
      {
        // Before consent: a member holding a temporary password must replace it first.
        element: <MustChangePasswordGate />,
        children: [
          {
            element: <DataPrivacyConsentGate />,
            children: [ /* unchanged */ ],
          },
        ],
      },
    ],
```

- [ ] **Step 3: Welcome banner on My Profile**

In `MyProfilePage.tsx`: import `useLocation` from `react-router-dom` (add to the existing import if present), inside the component add
```tsx
  const location = useLocation()
  const justClaimed = Boolean((location.state as { justClaimed?: boolean } | null)?.justClaimed)
```
and directly after `<PageBreadcrumb … />` in the returned JSX add
```tsx
        {justClaimed && (
          <div className="mb-4 rounded border border-primary/30 bg-primary/10 p-4 text-sm text-default-700">
            Welcome to the PSMPE Portal. Your membership record was carried over from PSMPE's old directory — please
            review your address, chapter and RMP license details below and update anything that has changed.
          </div>
        )}
```

- [ ] **Step 4: Verify**

Run: `cd apps/web && npm run build && npm run lint` — both succeed.

- [ ] **Step 5: Commit**

```bash
git add apps/web/src/core/auth/MustChangePasswordGate.tsx apps/web/src/core/routes/router.tsx apps/web/src/core/pages/MyProfilePage.tsx
git commit -m "feat(legacy-claim): force temporary password change and welcome claimed members"
```

---

### Task 10: Legacy membership panel on the admin member page

**Files:**
- Create: `apps/web/src/integrations/template/pages/LegacyAccountPanel.tsx`
- Modify: `apps/web/src/integrations/template/index.ts`, `apps/web/src/core/pages/MemberFormPage.tsx`

- [ ] **Step 1: Panel**

`apps/web/src/integrations/template/pages/LegacyAccountPanel.tsx`:
```tsx
import { useCallback, useEffect, useState } from 'react'
import { isAxiosError } from 'axios'
import { legacyMembersApi } from '../../../core/api/endpoints/legacyMembersApi'
import { IdentityChecks, type LegacyAccount } from '../../../core/types/legacy'

function apiError(err: unknown): string {
  const data = isAxiosError(err) ? (err.response?.data as { message?: string } | undefined) : undefined
  return data?.message ?? 'Something went wrong. Please try again.'
}

interface Props {
  memberId: string
  /** Whether the signed-in user may manage members (send links / activate). */
  canManage: boolean
}

/** Shown on the admin member page for imported legacy records only. */
export function LegacyAccountPanel({ memberId, canManage }: Props) {
  const [account, setAccount] = useState<LegacyAccount | null>(null)
  const [linkEmail, setLinkEmail] = useState('')
  const [activateEmail, setActivateEmail] = useState('')
  const [identityCheck, setIdentityCheck] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)
  const [temporaryPassword, setTemporaryPassword] = useState<string | null>(null)

  const load = useCallback(() => {
    legacyMembersApi.getAccount(memberId).then((a) => {
      setAccount(a)
      setActivateEmail(a.hasPlaceholderEmail ? '' : a.email)
    }).catch(() => setAccount(null))
  }, [memberId])

  useEffect(load, [load])

  if (!account?.isLegacy) return null

  const canAct = canManage && !account.isClaimed && account.memberStatus !== 'Deactivated'

  const sendLink = async () => {
    setBusy(true)
    setMessage(null)
    try {
      const result = await legacyMembersApi.sendClaimLink(memberId, linkEmail.trim() || undefined)
      setMessage(`Activation link sent to ${result.sentTo}.${result.devClaimLink ? ` (Dev link: ${result.devClaimLink})` : ''}`)
      setLinkEmail('')
      load()
    } catch (err) {
      setMessage(apiError(err))
    } finally {
      setBusy(false)
    }
  }

  const activate = async () => {
    setBusy(true)
    setMessage(null)
    try {
      const result = await legacyMembersApi.activateForMember(memberId, activateEmail.trim(), identityCheck)
      setTemporaryPassword(result.temporaryPassword)
      setMessage(`Account activated for ${result.email}.`)
      load()
    } catch (err) {
      setMessage(apiError(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="card max-w-3xl mb-6">
      <div className="card-header flex items-center justify-between">
        <h4 className="card-title">Legacy membership record</h4>
        <span className={`text-xs font-semibold ${account.isClaimed ? 'text-success' : 'text-warning'}`}>
          {account.isClaimed
            ? `Activated ${account.claimedAt ? new Date(account.claimedAt).toLocaleDateString() : ''}`
            : account.memberStatus === 'Deactivated' ? 'Deactivated (deceased)' : 'Not yet activated'}
        </span>
      </div>
      <div className="card-body grid grid-cols-1 gap-3 text-sm">
        <p><span className="text-default-500">Sign-in email: </span>{account.hasPlaceholderEmail ? <em>No email on file</em> : account.email}</p>
        {account.legacyFullName && <p><span className="text-default-500">Name as listed in the old directory: </span>{account.legacyFullName}</p>}
        {account.legacyMemberClass && <p><span className="text-default-500">Membership class: </span>{account.legacyMemberClass}</p>}
        {account.legacyNotes && <p className="whitespace-pre-wrap"><span className="text-default-500">Notes from the directory:</span>{'\n'}{account.legacyNotes}</p>}

        {canAct && (
          <>
            <div className="border-t border-default-200 pt-3">
              <p className="font-semibold mb-2">Send an activation link</p>
              <div className="flex flex-col md:flex-row gap-2">
                <input className="form-input flex-1" type="email" value={linkEmail} onChange={(e) => setLinkEmail(e.target.value)}
                  placeholder={account.hasPlaceholderEmail ? 'Member\'s current email (required)' : 'Leave blank to use the email above, or enter a new one'} />
                <button type="button" className="btn bg-primary text-white" disabled={busy} onClick={sendLink}>Send link</button>
              </div>
            </div>

            <div className="border-t border-default-200 pt-3">
              <p className="font-semibold mb-1">Activate for the member</p>
              <p className="text-default-500 mb-2">For members who can't use the link themselves. They get a temporary password and must change it at first sign-in.</p>
              <div className="grid grid-cols-1 md:grid-cols-2 gap-2">
                <input className="form-input" type="email" value={activateEmail} onChange={(e) => setActivateEmail(e.target.value)}
                  placeholder="Email they will sign in with" />
                <select className="form-select" value={identityCheck} onChange={(e) => setIdentityCheck(e.target.value)}>
                  <option value="">How did you confirm their identity?</option>
                  {IdentityChecks.map((c) => <option key={c.value} value={c.value}>{c.label}</option>)}
                </select>
              </div>
              <label className="flex items-start gap-2 mt-2">
                <input type="checkbox" className="mt-1" checked={confirmed} onChange={(e) => setConfirmed(e.target.checked)} />
                <span>I confirmed this person's identity and they agreed to the data privacy notice.</span>
              </label>
              <button type="button" className="btn bg-success text-white mt-2" disabled={busy || !confirmed || !identityCheck || !activateEmail.trim()} onClick={activate}>
                Activate account
              </button>
            </div>
          </>
        )}

        {temporaryPassword && (
          <div className="rounded border border-success/40 bg-success/10 p-3">
            <p>Give this temporary password to the member: <strong className="font-mono text-base">{temporaryPassword}</strong></p>
            <p className="text-default-500 mt-1">They must change it the first time they sign in. It won't be shown again.</p>
          </div>
        )}
        {message && <p className="text-default-600 break-all">{message}</p>}
      </div>
    </div>
  )
}
```
(Check the existing form-control classes used in `MemberFormCard.tsx` — if it uses something other than `form-input` / `form-select`, use those classes instead.)

- [ ] **Step 2: Export and render**

In `integrations/template/index.ts` add `export { LegacyAccountPanel } from './pages/LegacyAccountPanel'`.

In `core/pages/MemberFormPage.tsx`: add `LegacyAccountPanel` to the `../../integrations/template` import, and in the JSX, inside the non-loading branch, render it above `MemberFormCard`:
```tsx
        ) : (
          <>
            {!isNew && id && <LegacyAccountPanel memberId={id} canManage={canEdit} />}
            <MemberFormCard
              …unchanged props…
            />
          </>
        )}
```

- [ ] **Step 3: Verify**

Run: `cd apps/web && npm run build && npm run lint` — both succeed.

- [ ] **Step 4: Commit**

```bash
git add apps/web/src/integrations/template/pages/LegacyAccountPanel.tsx apps/web/src/integrations/template/index.ts apps/web/src/core/pages/MemberFormPage.tsx
git commit -m "feat(legacy-claim): legacy membership panel with claim link and assisted activation"
```

---

## Part D — Rehearsal and docs

### Task 11: End-to-end rehearsal in the shadow environment, runbook update

This task is run by the controller (not a subagent): it uses the local production copy with real data.

**Files:**
- Modify: `docs/legacy-import-runbook.md`
- Modify: `docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md` (§7/§8 endpoint names, if they differ)

- [ ] **Step 1: Start the shadow stack from the branch with dev links on**

Create `scratch/legacy-import/devlinks.override.yml` (git-ignored) containing:
```yaml
services:
  backend:
    environment:
      ASPNETCORE_ENVIRONMENT: Staging
```
`Staging` is not `Production`, so claim responses include dev links; the prod-copy SMTP host is a dead address, so nothing is emailed. Then:
```bash
docker compose -p psmpe-prodcopy --env-file ../../.env -f docker-compose.yml -f docker-compose.prod-copy.yml -f "<abs path>/scratch/legacy-import/devlinks.override.yml" up -d --build backend frontend
```
(run from the worktree root; the shadow DB already holds the Pass 1 import; startup applies `AddMustChangePassword`).

- [ ] **Step 2: Self-claim** — pick one imported member with a real email (by PE number, via SQL count/ids only). In the shadow web app (http://localhost:5173): Login with that email → "not activated yet" message; Register with it → claim link; Claim your membership → dev link → Set up page shows name + PE number → set password + consent → lands on My Profile with the welcome banner. Sign out, sign in with the new password → works.

- [ ] **Step 3: Assisted activation** — as an admin, open a member with "No email on file" → panel shows "Not yet activated" → Activate for the member with a test email you control (any address; nothing is sent) and "Phone" → temporary password shown. Sign in as that member → forced "Choose Your Password" screen → change → app opens.

- [ ] **Step 4: Claim link to a corrected email** — another unclaimed member: Send link with a new email → message shows the dev link → opening it reaches the Set up page.

- [ ] **Step 5: Reset** — stop the shadow backend; reset `psmpe_prod_restore` from `psmpe_prod_restore_preimport` (runbook §2c) and re-run Pass 1 so the shadow holds unclaimed records again; remove the override file.

- [ ] **Step 6: Runbook**

In `docs/legacy-import-runbook.md`:
- §4 Production: replace "Do not run the production import until the legacy claim flow (Plan 2) is deployed — until then imported members cannot activate their accounts." with: "Run the production import only after the release containing the claim flow (Plan 2) is deployed. After the import, announce the **Claim your membership** page (`/claim-membership`) to members."
- Add a section "6. Helping members activate" describing: self-claim via `/claim-membership`; staff on the member page → *Legacy membership record* → **Send link** (blank = existing email, or a corrected email) or **Activate for the member** (needs an email they'll sign in with, how identity was confirmed, and the member's verbal consent; read the temporary password to them; they must change it at first sign-in). Claim links last 14 days.

- [ ] **Step 7: Commit**

```bash
git add docs/legacy-import-runbook.md docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md
git commit -m "docs(legacy-claim): runbook for helping members activate"
```

---

## Part E — Filtering legacy members (added after the rehearsal)

With ~1,800 imported accounts, the admin **Users** list (1,982 rows on the shadow copy) and the **Members** list need a way to separate legacy records, and the Users list must not offer **Verify**/**Resend** on unactivated legacy accounts (the server refuses both for them).

Filter values, shared by both lists: `Unclaimed` (legacy, not activated), `Claimed` (legacy, activated), `Any` (all legacy), `None` (not legacy). No value = everyone. Filtering happens on the server so totals and paging stay correct.

### Task 12: Server-side legacy filter and flags on the Users and Members lists

**Files:**
- Create: `src/PSMPE.Portal.Application/LegacyImport/LegacyAccountFilter.cs`
- Modify: `src/PSMPE.Portal.WebAPI/Controllers/AdminController.cs` (`UserSummaryDto`, `GetUsers`, `GetUserById`)
- Modify: `src/PSMPE.Portal.Application/Members/IMemberService.cs`, `MemberService.cs` (`GetAllAsync`, `ToDto`), `src/PSMPE.Portal.Application/Members/Dtos/MemberDto.cs`, `src/PSMPE.Portal.WebAPI/Controllers/MembersController.cs` (`GetAll`)
- Test: `tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyAccountFilterTests.cs`, additions to `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyMembersControllerTests.cs`

- [ ] **Step 1: Write the failing unit test**

`tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyAccountFilterTests.cs`:
```csharp
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class LegacyAccountFilterTests
{
    private static readonly ApplicationUser Normal = new() { DisplayName = "normal" };
    private static readonly ApplicationUser Unclaimed = new() { DisplayName = "unclaimed", IsLegacyImport = true };
    private static readonly ApplicationUser Claimed = new() { DisplayName = "claimed", IsLegacyImport = true, LegacyClaimedAt = DateTimeOffset.UtcNow };
    private static readonly ApplicationUser[] All = [Normal, Unclaimed, Claimed];

    private static string[] Names(LegacyAccountFilter? filter) =>
        All.AsQueryable().WhereLegacy(filter).Select(u => u.DisplayName).OrderBy(n => n).ToArray();

    [Fact]
    public void Users_AreFilteredByLegacyState()
    {
        Assert.Equal(["claimed", "normal", "unclaimed"], Names(null));
        Assert.Equal(["unclaimed"], Names(LegacyAccountFilter.Unclaimed));
        Assert.Equal(["claimed"], Names(LegacyAccountFilter.Claimed));
        Assert.Equal(["claimed", "unclaimed"], Names(LegacyAccountFilter.Any));
        Assert.Equal(["normal"], Names(LegacyAccountFilter.None));
    }

    [Fact]
    public void Members_AreFilteredByTheirUsersLegacyState()
    {
        var members = All.Select(u => new Member { User = u, FirstName = u.DisplayName, LastName = "x", MemberType = "x" }).AsQueryable();
        Assert.Equal(["unclaimed"], members.WhereLegacy(LegacyAccountFilter.Unclaimed).Select(m => m.FirstName).ToArray());
        Assert.Equal(["normal"], members.WhereLegacy(LegacyAccountFilter.None).Select(m => m.FirstName).ToArray());
    }
}
```

- [ ] **Step 2: Run to verify it fails** — the build (-m:1) fails: `LegacyAccountFilter` does not exist.

- [ ] **Step 3: Implement the filter**

`src/PSMPE.Portal.Application/LegacyImport/LegacyAccountFilter.cs`:
```csharp
using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>Which accounts a list shows with respect to the legacy directory import. Bound from the
/// query string by name (e.g. <c>?legacy=Unclaimed</c>); omitted = everyone.</summary>
public enum LegacyAccountFilter
{
    /// <summary>Imported and not yet activated.</summary>
    Unclaimed,
    /// <summary>Imported and activated (self-claim or staff-assisted).</summary>
    Claimed,
    /// <summary>Every imported account.</summary>
    Any,
    /// <summary>Accounts that did not come from the import.</summary>
    None,
}

public static class LegacyAccountFilterExtensions
{
    public static IQueryable<ApplicationUser> WhereLegacy(this IQueryable<ApplicationUser> query, LegacyAccountFilter? filter) => filter switch
    {
        LegacyAccountFilter.Unclaimed => query.Where(u => u.IsLegacyImport && u.LegacyClaimedAt == null),
        LegacyAccountFilter.Claimed => query.Where(u => u.IsLegacyImport && u.LegacyClaimedAt != null),
        LegacyAccountFilter.Any => query.Where(u => u.IsLegacyImport),
        LegacyAccountFilter.None => query.Where(u => !u.IsLegacyImport),
        _ => query,
    };

    public static IQueryable<Member> WhereLegacy(this IQueryable<Member> query, LegacyAccountFilter? filter) => filter switch
    {
        LegacyAccountFilter.Unclaimed => query.Where(m => m.User.IsLegacyImport && m.User.LegacyClaimedAt == null),
        LegacyAccountFilter.Claimed => query.Where(m => m.User.IsLegacyImport && m.User.LegacyClaimedAt != null),
        LegacyAccountFilter.Any => query.Where(m => m.User.IsLegacyImport),
        LegacyAccountFilter.None => query.Where(m => !m.User.IsLegacyImport),
        _ => query,
    };
}
```

- [ ] **Step 4: Run the unit test** — PASS.

- [ ] **Step 5: Write the failing integration tests** (append inside `LegacyMembersControllerTests`; add `using System.Text.Json;`):
```csharp
    [Fact]
    public async Task UsersList_FiltersAndFlagsLegacyAccounts()
    {
        var (unclaimed, _) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var json = await (await SendAsync(HttpMethod.Get, $"/api/admin/users?legacy=Unclaimed&search={unclaimed.Email}&pageSize=100", token))
            .Content.ReadFromJsonAsync<JsonElement>();
        var row = Assert.Single(json.GetProperty("items").EnumerateArray());
        Assert.True(row.GetProperty("isLegacyImport").GetBoolean());
        Assert.False(row.GetProperty("isLegacyClaimed").GetBoolean());

        var none = await (await SendAsync(HttpMethod.Get, $"/api/admin/users?legacy=None&search={unclaimed.Email}", token))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, none.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task MembersList_FiltersAndFlagsLegacyMembers()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var json = await (await SendAsync(HttpMethod.Get, $"/api/members?legacy=Unclaimed&search={member.MembershipNo}", token))
            .Content.ReadFromJsonAsync<JsonElement>();
        var row = Assert.Single(json.GetProperty("items").EnumerateArray());
        Assert.True(row.GetProperty("isLegacyImport").GetBoolean());
        Assert.False(row.GetProperty("isLegacyClaimed").GetBoolean());

        var claimed = await (await SendAsync(HttpMethod.Get, $"/api/members?legacy=Claimed&search={member.MembershipNo}", token))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, claimed.GetProperty("totalCount").GetInt32());
    }
```
(Check `PagedResult<T>`'s JSON property names — if its list is not `items` or its count not `totalCount`, use the real names.)

- [ ] **Step 6: Run to verify they fail** — the `legacy` query parameter is ignored and the flags are missing.

- [ ] **Step 7: Implement**

`AdminController.UserSummaryDto`: add two trailing parameters
```csharp
        DateTimeOffset? VerificationEmailLastSentAt = null,
        bool IsLegacyImport = false,
        bool IsLegacyClaimed = false);
```
Pass `user.IsLegacyImport, user.LegacyClaimedAt is not null` as the last two arguments in **both** places that construct `UserSummaryDto` (`GetUsers` and `GetUserById`).

`AdminController.GetUsers`: add parameter `LegacyAccountFilter? legacy = null` (before `CancellationToken`) and, right after the search filter, `query = query.WhereLegacy(legacy);`.

`MemberDto`: add trailing parameters after `UpdatedAt`:
```csharp
    DateTimeOffset? UpdatedAt,
    bool IsLegacyImport = false,
    bool IsLegacyClaimed = false);
```
and in `MemberService.ToDto` pass `m.User.IsLegacyImport, m.User.LegacyClaimedAt is not null` as the last two arguments (ToDto already reads `m.User.Email`, so the user is loaded).

`IMemberService.GetAllAsync` / `MemberService.GetAllAsync`: add `LegacyAccountFilter? legacy = null` after `excludeUserIds` (before `cancellationToken`), and apply `query = query.WhereLegacy(legacy);` after the search filter.

`MembersController.GetAll`: add `LegacyAccountFilter? legacy = null` (before `CancellationToken`) and pass it by name to `GetAllAsync` (`legacy: legacy, cancellationToken: cancellationToken`).

- [ ] **Step 8: Run all three test projects** — PASS (existing MemberServiceTests use named arguments and keep compiling).

- [ ] **Step 9: Commit**

```bash
git add src tests
git commit -m "feat(legacy-claim): legacy filter and flags on the users and members lists"
```

---

### Task 13: Legacy filter on the Users and Members pages; no Verify/Resend for unactivated legacy accounts

**Files:**
- Modify: `apps/web/src/core/types/legacy.ts`, `apps/web/src/core/api/endpoints/adminApi.ts`, `apps/web/src/core/api/endpoints/memberApi.ts`, `apps/web/src/core/types/member.ts`
- Modify: `apps/web/src/core/pages/AdminUsersPage.tsx`, `apps/web/src/integrations/template/pages/AdminUsersTable.tsx`
- Modify: `apps/web/src/core/pages/MembersPage.tsx`, `apps/web/src/integrations/template/pages/MembersTable.tsx`

- [ ] **Step 1: Types and API params**

Append to `core/types/legacy.ts`:
```ts
/** Must match LegacyAccountFilter on the server. Omit for "everyone". */
export type LegacyFilterValue = 'Unclaimed' | 'Claimed' | 'Any' | 'None'

export const LegacyFilterOptions: { value: LegacyFilterValue; label: string }[] = [
  { value: 'Unclaimed', label: 'Legacy – not activated' },
  { value: 'Claimed', label: 'Legacy – activated' },
  { value: 'Any', label: 'All legacy records' },
  { value: 'None', label: 'Exclude legacy records' },
]
```
- `adminApi.ts`: `UserSummary` gains `isLegacyImport: boolean` and `isLegacyClaimed: boolean`; `GetUsersParams` gains `legacy?: LegacyFilterValue`.
- `memberApi.ts`: `GetMembersParams` gains `legacy?: LegacyFilterValue`.
- `core/types/member.ts`: `Member` gains `isLegacyImport: boolean` and `isLegacyClaimed: boolean`.

- [ ] **Step 2: Users page**
- `AdminUsersPage.tsx`: add `const [legacyFilter, setLegacyFilter] = useState<LegacyFilterValue | null>(null)`; include `...(legacyFilter ? { legacy: legacyFilter } : {})` in the `adminApi.getUsers` params and add `legacyFilter` to that effect's dependency list; reset to page 1 when it changes (the same way the role filter does); pass `legacyFilter` and `onLegacyFilterChange={setLegacyFilter}` to `AdminUsersTable`.
- `AdminUsersTable.tsx`:
  - New optional props `legacyFilter?: LegacyFilterValue | null` and `onLegacyFilterChange?: (value: LegacyFilterValue | null) => void`.
  - In the filter bar, after the role chips and their "Clear" button, add:
    ```tsx
          <select
            aria-label="Legacy records"
            className="form-input w-auto"
            value={legacyFilter ?? ''}
            onChange={(e) => onLegacyFilterChange?.(e.target.value === '' ? null : (e.target.value as LegacyFilterValue))}
          >
            <option value="">All users</option>
            {LegacyFilterOptions.map((o) => (
              <option key={o.value} value={o.value}>{o.label}</option>
            ))}
          </select>
    ```
  - Per row, compute `const isUnclaimedLegacy = user.isLegacyImport && !user.isLegacyClaimed`. In the Email Verification cell, check it first:
    ```tsx
                        {isUnclaimedLegacy ? (
                          <span
                            className="py-0.5 px-2.5 inline-flex items-center text-xs font-medium rounded bg-warning/10 text-warning"
                            title="Imported from the old directory. The member activates it via Claim your membership, or staff use the Legacy membership record panel on the member page."
                          >
                            Legacy – not activated
                          </span>
                        ) : user.emailConfirmed || isSuperAdminRow ? (
    ```
    (keep the rest of the existing chain unchanged).
  - Hide the per-row **Resend** button when `isUnclaimedLegacy` (add `&& !isUnclaimedLegacy` to its condition).
  - Change the bulk button label to `Resend to all unverified (excludes legacy)`.

- [ ] **Step 3: Members page**
- `MembersPage.tsx`: add `const [legacyFilter, setLegacyFilter] = useState<LegacyFilterValue | null>(null)`; for the `all` tab only (same as `statusFilter`), add `...(tabKey === 'all' && legacyFilter ? { legacy: legacyFilter } : {})` to the `memberApi.getMembers` params; add it to the callback dependencies; reset the page to 1 on change; pass `legacyFilter` / `onLegacyFilterChange` to `MembersTable`.
- `MembersTable.tsx`: new optional props `legacyFilter` / `onLegacyFilterChange` (same types). Next to the existing status `<select>` (rendered only where `onStatusFilterChange` is provided), render the same legacy `<select>` as on the Users page but with the first option `All members` — only when `onLegacyFilterChange` is provided. In the name cell, after `{member.firstName} {member.lastName}`, add:
  ```tsx
                          {member.isLegacyImport && (
                            <span className={`ms-2 py-0.5 px-2 text-[11px] font-medium rounded ${member.isLegacyClaimed ? 'bg-default-100 text-default-600' : 'bg-warning/10 text-warning'}`}>
                              {member.isLegacyClaimed ? 'Legacy' : 'Legacy – not activated'}
                            </span>
                          )}
  ```

- [ ] **Step 4: Verify** — `cd apps/web && npm run build && npm run lint` (if the build runs out of memory, prefix with `NODE_OPTIONS=--max-old-space-size=4096`).

- [ ] **Step 5: Commit**

```bash
git add apps/web/src
git commit -m "feat(legacy-claim): legacy filter on users and members pages"
```
