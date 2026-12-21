# Legacy Migration — Plan 3: Legacy Records Tab, Follow-ups, Bulk Claim Emails, Validity Check

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give PSMPE staff one place to work through the ~1,800 imported legacy members: a Legacy Records tab with queues and "how to work this queue" help, a follow-up log, batched bulk claim emails (150/day), a validity check, linking a fresh registration to its legacy record, expiring temporary passwords, and a written admin guide.

**Architecture:** Two new tables — `LegacyFollowUps` (contact history) and `LegacyClaimSends` (bulk-email queue) — plus contact-summary and validation columns on `Members`, so every queue is a plain indexed `WHERE` (no "last three follow-ups" subqueries). Queue rules live in one Application-layer class (`LegacyQueues`) used by the list, the counts and the tests. All new endpoints extend the existing `LegacyMembersController` (`api/admin/legacy-members`). A scoped `LegacyClaimQueueProcessor` (WebAPI, because it reuses `LegacyClaimLinkSender`) sends queued links within a rolling 24-hour limit; an hourly `BackgroundService` calls it. The frontend adds a fifth Members tab and three sections on the admin member page.

**Tech Stack:** .NET 8, ASP.NET Core Identity, EF Core 8 (Npgsql), xUnit (unit + WebApplicationFactory/EF InMemory integration); React 19 + TypeScript + Vite + Tailwind (no frontend unit tests — verify with `npm run build`, `npm run lint` and a browser check).

**Spec:** `docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md` §6 (schema), §8 (Legacy Records tab, queues, actions), §9 (bulk claim emails), §10 (validity check), §12 (admin guide). Plans 1–2 are merged to `develop`.

**Decisions made while planning (not in the spec text):**
- **Queues are mutually exclusive**, checked in this order: Deceased → Validated → Claimed: check validity → Unreachable → Contacted, waiting → No email → Ready to contact.
- **Unreachable** also takes records whose last outcome is `Declined` or `ReportedDeceased` (both mean "ask the chapter / decide", which is the Unreachable action). Logging `ReportedDeceased` does **not** deactivate the record — staff confirm and set the status to Deactivated themselves.
- **Daily limit = rolling 24 hours** (`LegacyClaimDailySendLimit`, default 150, `SystemConfigs` row). The job runs hourly, so restarts never double-send and the limit is never exceeded.
- **No bounce handling**: the SMTP sender gives no bounce feedback, so only the spec's 14-day "No response to email" rule applies.
- **The 20 `EXISTS_IN_PORTAL` rows have no legacy record in the portal** (the importer skipped them because their email already had an account). They need no code: the admin guide tells staff to put the PE number on the existing member. "Link to legacy record" is for the other case — someone registers fresh with a *new* email while their imported record still sits unclaimed.
- **Temporary passwords expire after 7 days** (`TemporaryPasswordExpiresAt`). An expired one is refused at sign-in with `TEMP_PASSWORD_EXPIRED`; staff issue a new one from the member page.

**Conventions (read once):**
- Git: the drive has no ownership info — run git as `git -c safe.directory=* …`. End every commit message with a blank line then `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- This PC is low on memory: build with `dotnet build src/PSMPE.Portal.sln -m:1`; run ONE test project at a time with `--no-build` (e.g. `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter LegacyRecordsTests`). Baseline on `develop`: Application.UnitTests 347, Infrastructure.UnitTests 24, WebAPI.IntegrationTests 435 — all passing.
- Frontend checks: `cd apps/web && npm run build && npm run lint` (if the build runs out of memory: `NODE_OPTIONS=--max-old-space-size=4096 npm run build`).
- Existing integration-test helpers: `CustomWebApplicationFactory` (InMemory DB, `InitializeAsync()` seeds roles + test chapters; `Seed:Enabled=false`, so **no `SystemConfigs` rows exist in tests**), `AuthTestHelpers.CreatePrivilegedUserAsync(client, userManager, role)` → `(UserId, Token)`, `request.WithBearer(token)`, `TestSupport.LegacyMemberTestData.CreateUnclaimedAsync(services, email?, status?)` → `(User, Member)`, `TestSupport.RecordingEmailSender`. The existing `LegacyMembersControllerTests` shows the `TokenForAsync` / `SendAsync` / `ReloadAsync` helper style — copy it.
- Audit: `IAuditLogService.RecordAsync(action, actorUserId, actorIp, targetType, targetId, metadataJson, cancellationToken)`.
- Never use real member data in tests.

---

## File Structure

**Backend — new**
- `src/PSMPE.Portal.Domain/Enums/LegacyFollowUpEnums.cs` — `LegacyFollowUpChannel`, `LegacyFollowUpOutcome`, `LegacyClaimSendStatus`.
- `src/PSMPE.Portal.Domain/Entities/LegacyFollowUp.cs` — one contact attempt.
- `src/PSMPE.Portal.Domain/Entities/LegacyClaimSend.cs` — one queued bulk claim email.
- `src/PSMPE.Portal.Infrastructure/Persistence/Configurations/LegacyFollowUpConfiguration.cs`, `LegacyClaimSendConfiguration.cs`.
- `src/PSMPE.Portal.Application/LegacyImport/LegacyFollowUps.cs` — outcome groups + `Apply` (keeps the member's contact summary in step).
- `src/PSMPE.Portal.Application/LegacyImport/LegacyQueues.cs` — `LegacyQueue` enum + query filters.
- `src/PSMPE.Portal.Application/LegacyImport/LegacyClaimQueueSettings.cs` — daily limit config key / default / retry rules.
- `src/PSMPE.Portal.Application/LegacyImport/LegacyRecordsDtos.cs` — DTOs for the new endpoints.
- `src/PSMPE.Portal.WebAPI/Services/LegacyClaimQueueProcessor.cs` — sends queued links.
- `src/PSMPE.Portal.WebAPI/Services/LegacyClaimQueueBackgroundService.cs` — hourly tick.
- Migration `…_AddLegacyRecordsWorkflow`.

**Backend — modified**
- `ApplicationUser.cs` (`TemporaryPasswordExpiresAt`), `Member.cs` (6 columns), `MemberConfiguration.cs`, `IApplicationDbContext.cs`, `ApplicationDbContext.cs`, `SystemConfigSeeder.cs`, `LegacyAccount.cs` (`TemporaryPasswordLifetime`), `LegacyAccountDtos.cs` (`LegacyAccountDto` grows), `LegacyMembersController.cs`, `AuthController.cs` (Login), `AccountController.cs` (clear expiry), `Program.cs`.

**Tests — new/modified**
- `tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyFollowUpsTests.cs`
- `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyFollowUpTests.cs`, `LegacyRecordsTests.cs`, `LegacyClaimQueueTests.cs`, `LegacyValidationTests.cs`, `LegacyLinkTests.cs`, `TemporaryPasswordTests.cs`
- `tests/PSMPE.Portal.WebAPI.IntegrationTests/CustomWebApplicationFactory.cs` (remove the new hosted service)

**Frontend — new**
- `apps/web/src/integrations/template/pages/LegacyRecordsTab.tsx` — queue pills, help box, table, bulk send.
- `apps/web/src/integrations/template/pages/legacyQueueGuides.ts` — "How to work this queue" copy.
- `apps/web/src/integrations/template/pages/LegacyFollowUpSection.tsx`
- `apps/web/src/integrations/template/pages/LegacyValiditySection.tsx`
- `apps/web/src/integrations/template/pages/LinkLegacyRecordPanel.tsx`

**Frontend — modified**
- `core/types/legacy.ts`, `core/api/endpoints/legacyMembersApi.ts`, `core/pages/MembersPage.tsx`, `integrations/template/pages/LegacyAccountPanel.tsx`, `integrations/template/index.ts`.

**Docs — new/modified**
- `docs/legacy-members-admin-guide.md` (new), `docs/legacy-import-runbook.md`, the spec.

---

## Part A — Data model and rules

### Task 1: Entities, columns and migration

**Files:**
- Create: `src/PSMPE.Portal.Domain/Enums/LegacyFollowUpEnums.cs`
- Create: `src/PSMPE.Portal.Domain/Entities/LegacyFollowUp.cs`
- Create: `src/PSMPE.Portal.Domain/Entities/LegacyClaimSend.cs`
- Create: `src/PSMPE.Portal.Infrastructure/Persistence/Configurations/LegacyFollowUpConfiguration.cs`
- Create: `src/PSMPE.Portal.Infrastructure/Persistence/Configurations/LegacyClaimSendConfiguration.cs`
- Modify: `src/PSMPE.Portal.Domain/Entities/ApplicationUser.cs`, `src/PSMPE.Portal.Domain/Entities/Member.cs`
- Modify: `src/PSMPE.Portal.Infrastructure/Persistence/Configurations/MemberConfiguration.cs`
- Modify: `src/PSMPE.Portal.Application/Common/Interfaces/IApplicationDbContext.cs`, `src/PSMPE.Portal.Infrastructure/Persistence/ApplicationDbContext.cs`
- Generated: `src/PSMPE.Portal.Infrastructure/Persistence/Migrations/<timestamp>_AddLegacyRecordsWorkflow.cs`

- [ ] **Step 1: Enums** — create `src/PSMPE.Portal.Domain/Enums/LegacyFollowUpEnums.cs`

```csharp
namespace PSMPE.Portal.Domain.Enums;

/// <summary>How staff reached (or tried to reach) a legacy member. Stored as text.</summary>
public enum LegacyFollowUpChannel
{
    Phone,
    Sms,
    Email,
    Chapter,
    WalkIn,
}

/// <summary>What came of a contact attempt. Stored as text, so never renumber.</summary>
public enum LegacyFollowUpOutcome
{
    ClaimLinkSent,
    NoAnswer,
    WrongNumber,
    WillSelfClaim,
    ActivatedWithAssistance,
    ReportedDeceased,
    Declined,
    Bounced,
}

/// <summary>State of one queued bulk claim email.</summary>
public enum LegacyClaimSendStatus
{
    Queued,
    Sent,
    /// <summary>Gave up after the maximum number of attempts.</summary>
    Failed,
    /// <summary>No longer eligible when its turn came (claimed, deactivated, or no real email).</summary>
    Skipped,
}
```

- [ ] **Step 2: `LegacyFollowUp`** — create `src/PSMPE.Portal.Domain/Entities/LegacyFollowUp.cs`

```csharp
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.Domain.Entities;

/// <summary>
/// One contact attempt with a legacy member (call, SMS, chapter, walk-in, or a claim email).
/// Never edited after creation. The member's contact summary columns
/// (Member.LegacyContactAttempts etc.) are kept in step by LegacyFollowUps.Apply, so the queues
/// never have to scan this table.
/// </summary>
public class LegacyFollowUp : BaseEntity
{
    public Guid MemberId { get; set; }
    public DateTimeOffset At { get; set; }
    /// <summary>Staff user who logged it; null for the automatic bulk-email entries' background job
    /// when nobody queued them (normally the queuing admin is recorded).</summary>
    public Guid? ByUserId { get; set; }
    public LegacyFollowUpChannel Channel { get; set; }
    public LegacyFollowUpOutcome Outcome { get; set; }
    public string? Note { get; set; }
}
```

- [ ] **Step 3: `LegacyClaimSend`** — create `src/PSMPE.Portal.Domain/Entities/LegacyClaimSend.cs`

```csharp
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.Domain.Entities;

/// <summary>
/// One bulk claim email waiting to go out (or the record of how it went). Created by
/// "Send claim link to selected / to all in this filter"; LegacyClaimQueueProcessor sends the
/// oldest Queued rows within the rolling 24-hour limit. CreatedAt is the queue time.
/// </summary>
public class LegacyClaimSend : BaseEntity
{
    public Guid MemberId { get; set; }
    public Guid? QueuedByUserId { get; set; }
    public LegacyClaimSendStatus Status { get; set; } = LegacyClaimSendStatus.Queued;
    public int Attempts { get; set; }
    /// <summary>Not before this time; pushed a day ahead after a failed attempt.</summary>
    public DateTimeOffset NextAttemptAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAt { get; set; }
    public string? LastError { get; set; }
}
```

- [ ] **Step 4: Columns on `ApplicationUser`** — append inside the class, after `MustChangePassword`

```csharp
    /// <summary>When the temporary password from an assisted activation stops working. Null when
    /// there is no temporary password. Cleared by AccountController.ChangeMyPassword.</summary>
    public DateTimeOffset? TemporaryPasswordExpiresAt { get; set; }
```

- [ ] **Step 5: Columns on `Member`** — append inside the class, after `LegacyNotes`

```csharp
    /// <summary>Validity check done (identity, RMP license, standing, details) — see spec §10.</summary>
    public DateTimeOffset? LegacyValidatedAt { get; set; }
    public Guid? LegacyValidatedByUserId { get; set; }

    // Contact summary, maintained only by LegacyFollowUps.Apply so the Legacy Records queues are
    // simple WHEREs. The full history is in LegacyFollowUps.
    public int LegacyContactAttempts { get; set; }
    public DateTimeOffset? LegacyLastContactAt { get; set; }
    public LegacyFollowUpOutcome? LegacyLastContactOutcome { get; set; }
    /// <summary>Consecutive NoAnswer / WrongNumber / Bounced outcomes; any other outcome resets it.</summary>
    public int LegacyUnreachableStreak { get; set; }
```

- [ ] **Step 6: Configurations**

Create `src/PSMPE.Portal.Infrastructure/Persistence/Configurations/LegacyFollowUpConfiguration.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Infrastructure.Persistence.Configurations;

public class LegacyFollowUpConfiguration : IEntityTypeConfiguration<LegacyFollowUp>
{
    public void Configure(EntityTypeBuilder<LegacyFollowUp> builder)
    {
        // Text, not ordinals - same reasoning as RenewalReminderLogConfiguration.
        builder.Property(f => f.Channel).HasConversion<string>().HasMaxLength(16);
        builder.Property(f => f.Outcome).HasConversion<string>().HasMaxLength(32);
        builder.Property(f => f.Note).HasMaxLength(1000);
        builder.HasIndex(f => new { f.MemberId, f.At });

        // Contact history belongs to the record; it goes when the record goes (including when a
        // legacy shell is merged away - the link action re-points it first).
        builder.HasOne<Member>().WithMany().HasForeignKey(f => f.MemberId).OnDelete(DeleteBehavior.Cascade);
    }
}
```

Create `src/PSMPE.Portal.Infrastructure/Persistence/Configurations/LegacyClaimSendConfiguration.cs`:

```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Infrastructure.Persistence.Configurations;

public class LegacyClaimSendConfiguration : IEntityTypeConfiguration<LegacyClaimSend>
{
    public void Configure(EntityTypeBuilder<LegacyClaimSend> builder)
    {
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(s => s.LastError).HasMaxLength(500);
        // The processor's query: oldest due Queued rows first.
        builder.HasIndex(s => new { s.Status, s.NextAttemptAt });
        // The rolling 24h limit counts Sent rows by SentAt.
        builder.HasIndex(s => s.SentAt);
        builder.HasIndex(s => s.MemberId);
        builder.HasOne<Member>().WithMany().HasForeignKey(s => s.MemberId).OnDelete(DeleteBehavior.Cascade);
    }
}
```

In `MemberConfiguration.Configure`, append at the end of the method:

```csharp
        builder.Property(m => m.LegacyLastContactOutcome).HasConversion<string>().HasMaxLength(32);
        // The Legacy Records queues filter on these.
        builder.HasIndex(m => m.LegacyValidatedAt);
        builder.HasIndex(m => new { m.LegacyContactAttempts, m.LegacyUnreachableStreak });
```

- [ ] **Step 7: DbSets** — add to `IApplicationDbContext` (after `RenewalReminderLogs`):

```csharp
    DbSet<LegacyFollowUp> LegacyFollowUps { get; }
    DbSet<LegacyClaimSend> LegacyClaimSends { get; }
```

and to `ApplicationDbContext` (after `RenewalReminderLogs`):

```csharp
    public DbSet<LegacyFollowUp> LegacyFollowUps => Set<LegacyFollowUp>();
    public DbSet<LegacyClaimSend> LegacyClaimSends => Set<LegacyClaimSend>();
```

(Configurations are picked up by `ApplyConfigurationsFromAssembly` — check `OnModelCreating` already calls it; if it lists configurations one by one instead, add the two new ones there.)

- [ ] **Step 8: Generate the migration**

Run: `dotnet ef migrations add AddLegacyRecordsWorkflow --project src/PSMPE.Portal.Infrastructure --startup-project src/PSMPE.Portal.WebAPI`
Expected: `Done.` `Up` must contain only: `CreateTable` `LegacyFollowUps` and `LegacyClaimSends` (with their FKs/indexes), `AddColumn` `TemporaryPasswordExpiresAt` on `AspNetUsers`, the six `AddColumn`s on `Members` (`LegacyContactAttempts` and `LegacyUnreachableStreak` as `integer NOT NULL DEFAULT 0`), and the two `Members` indexes. Anything else → stop and report.

- [ ] **Step 9: Build and run all three test projects**

Run: `dotnet build src/PSMPE.Portal.sln -m:1`, then each test project with `--no-build`.
Expected: 347 / 24 / 435 passing.

- [ ] **Step 10: Commit**

```bash
git add src/PSMPE.Portal.Domain src/PSMPE.Portal.Infrastructure/Persistence src/PSMPE.Portal.Application/Common/Interfaces/IApplicationDbContext.cs
git commit -m "feat(legacy-records): follow-up log, claim queue and validation columns"
```

---

### Task 2: Follow-up rules, queue rules, settings, DTOs

**Files:**
- Create: `src/PSMPE.Portal.Application/LegacyImport/LegacyFollowUps.cs`
- Create: `src/PSMPE.Portal.Application/LegacyImport/LegacyQueues.cs`
- Create: `src/PSMPE.Portal.Application/LegacyImport/LegacyClaimQueueSettings.cs`
- Create: `src/PSMPE.Portal.Application/LegacyImport/LegacyRecordsDtos.cs`
- Modify: `src/PSMPE.Portal.Application/LegacyImport/LegacyAccount.cs`
- Modify: `src/PSMPE.Portal.Infrastructure/Persistence/Seed/SystemConfigSeeder.cs`
- Test: `tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyFollowUpsTests.cs`

- [ ] **Step 1: Write the failing tests** — create `tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyFollowUpsTests.cs`

```csharp
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class LegacyFollowUpsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static LegacyFollowUp FollowUp(LegacyFollowUpOutcome outcome, DateTimeOffset at) =>
        new() { MemberId = Guid.NewGuid(), At = at, Channel = LegacyFollowUpChannel.Phone, Outcome = outcome };

    [Fact]
    public void Apply_FirstAttempt_SetsSummary()
    {
        var member = new Member();

        LegacyFollowUps.Apply(member, FollowUp(LegacyFollowUpOutcome.WillSelfClaim, T0));

        Assert.Equal(1, member.LegacyContactAttempts);
        Assert.Equal(T0, member.LegacyLastContactAt);
        Assert.Equal(LegacyFollowUpOutcome.WillSelfClaim, member.LegacyLastContactOutcome);
        Assert.Equal(0, member.LegacyUnreachableStreak);
    }

    [Fact]
    public void Apply_UnreachableOutcomes_BuildAStreak_AndAnyOtherOutcomeResetsIt()
    {
        var member = new Member();

        LegacyFollowUps.Apply(member, FollowUp(LegacyFollowUpOutcome.NoAnswer, T0));
        LegacyFollowUps.Apply(member, FollowUp(LegacyFollowUpOutcome.WrongNumber, T0.AddDays(1)));
        LegacyFollowUps.Apply(member, FollowUp(LegacyFollowUpOutcome.Bounced, T0.AddDays(2)));
        Assert.Equal(3, member.LegacyUnreachableStreak);

        LegacyFollowUps.Apply(member, FollowUp(LegacyFollowUpOutcome.ClaimLinkSent, T0.AddDays(3)));
        Assert.Equal(0, member.LegacyUnreachableStreak);
        Assert.Equal(4, member.LegacyContactAttempts);
    }

    [Fact]
    public void Apply_OlderEntry_DoesNotReplaceTheLatestOutcome()
    {
        var member = new Member();
        LegacyFollowUps.Apply(member, FollowUp(LegacyFollowUpOutcome.WillSelfClaim, T0));

        LegacyFollowUps.Apply(member, FollowUp(LegacyFollowUpOutcome.NoAnswer, T0.AddDays(-1)));

        Assert.Equal(T0, member.LegacyLastContactAt);
        Assert.Equal(LegacyFollowUpOutcome.WillSelfClaim, member.LegacyLastContactOutcome);
    }

    [Theory]
    [InlineData(LegacyFollowUpOutcome.Declined, true)]
    [InlineData(LegacyFollowUpOutcome.ReportedDeceased, true)]
    [InlineData(LegacyFollowUpOutcome.NoAnswer, false)]
    public void NeedsDecision_IsTrueOnlyForDeclinedAndReportedDeceased(LegacyFollowUpOutcome outcome, bool expected) =>
        Assert.Equal(expected, LegacyFollowUps.NeedsDecision.Contains(outcome));

    [Fact]
    public void LegacyAccount_TemporaryPasswordLifetime_IsSevenDays() =>
        Assert.Equal(TimeSpan.FromDays(7), LegacyAccount.TemporaryPasswordLifetime);
}
```

- [ ] **Step 2: Run to confirm failure**

Run: `dotnet build src/PSMPE.Portal.sln -m:1`
Expected: build FAILS — `LegacyFollowUps` and `LegacyAccount.TemporaryPasswordLifetime` do not exist.

- [ ] **Step 3: `LegacyFollowUps`** — create `src/PSMPE.Portal.Application/LegacyImport/LegacyFollowUps.cs`

```csharp
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>Follow-up outcome groups, and the one place that keeps a member's contact summary
/// columns in step with its follow-up history.</summary>
public static class LegacyFollowUps
{
    /// <summary>Outcomes that count towards "Unreachable" when three happen in a row.</summary>
    public static readonly IReadOnlySet<LegacyFollowUpOutcome> Unreachable = new HashSet<LegacyFollowUpOutcome>
    {
        LegacyFollowUpOutcome.NoAnswer, LegacyFollowUpOutcome.WrongNumber, LegacyFollowUpOutcome.Bounced,
    };

    /// <summary>Outcomes after which staff must decide what to do (ask the chapter, deactivate),
    /// rather than simply follow up again. They put the record in the Unreachable queue.</summary>
    public static readonly IReadOnlySet<LegacyFollowUpOutcome> NeedsDecision = new HashSet<LegacyFollowUpOutcome>
    {
        LegacyFollowUpOutcome.Declined, LegacyFollowUpOutcome.ReportedDeceased,
    };

    /// <summary>A claim email this old with no claim shows "No response to email" (spec §9).</summary>
    public static readonly TimeSpan NoResponseAfter = TimeSpan.FromDays(14);

    public const int UnreachableAfter = 3;
    public const int NoteMaxLength = 1000;

    /// <summary>Updates the member's contact summary for a newly added follow-up. Call it for every
    /// follow-up you add, in the same SaveChanges.</summary>
    public static void Apply(Member member, LegacyFollowUp followUp)
    {
        member.LegacyContactAttempts++;
        if (member.LegacyLastContactAt is null || followUp.At >= member.LegacyLastContactAt)
        {
            member.LegacyLastContactAt = followUp.At;
            member.LegacyLastContactOutcome = followUp.Outcome;
        }

        member.LegacyUnreachableStreak = Unreachable.Contains(followUp.Outcome) ? member.LegacyUnreachableStreak + 1 : 0;
    }
}
```

- [ ] **Step 4: `LegacyQueues`** — create `src/PSMPE.Portal.Application/LegacyImport/LegacyQueues.cs`

```csharp
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>The Legacy Records tab's queues (spec §8). Bound from the query string by name.
/// Every legacy member is in exactly one queue.</summary>
public enum LegacyQueue
{
    ReadyToContact,
    NoEmail,
    ContactedWaiting,
    Unreachable,
    ClaimedCheckValidity,
    Validated,
    Deceased,
}

public static class LegacyQueues
{
    /// <summary>Queues whose records can be bulk-emailed a claim link.</summary>
    public static readonly IReadOnlySet<LegacyQueue> BulkSendable = new HashSet<LegacyQueue>
    {
        LegacyQueue.ReadyToContact, LegacyQueue.ContactedWaiting,
    };

    private const string PlaceholderSuffix = "@" + LegacyAccount.PlaceholderDomain;

    /// <summary>Legacy members only, optionally narrowed to one queue. Order of precedence:
    /// Deceased, Validated, Claimed: check validity, Unreachable, Contacted waiting, No email,
    /// Ready to contact.</summary>
    public static IQueryable<Member> InQueue(this IQueryable<Member> query, LegacyQueue? queue)
    {
        var legacy = query.Where(m => m.User.IsLegacyImport);
        if (queue is null)
        {
            return legacy;
        }

        var live = legacy.Where(m => m.Status != MembershipStatus.Deactivated);
        var open = live.Where(m => m.LegacyValidatedAt == null);
        var unclaimed = open.Where(m => m.User.LegacyClaimedAt == null);

        return queue switch
        {
            LegacyQueue.Deceased => legacy.Where(m => m.Status == MembershipStatus.Deactivated),
            LegacyQueue.Validated => live.Where(m => m.LegacyValidatedAt != null),
            LegacyQueue.ClaimedCheckValidity => open.Where(m => m.User.LegacyClaimedAt != null),
            LegacyQueue.Unreachable => unclaimed.Where(m =>
                m.LegacyUnreachableStreak >= LegacyFollowUps.UnreachableAfter
                || m.LegacyLastContactOutcome == LegacyFollowUpOutcome.Declined
                || m.LegacyLastContactOutcome == LegacyFollowUpOutcome.ReportedDeceased),
            LegacyQueue.ContactedWaiting => unclaimed.Where(m =>
                m.LegacyContactAttempts > 0
                && m.LegacyUnreachableStreak < LegacyFollowUps.UnreachableAfter
                && m.LegacyLastContactOutcome != LegacyFollowUpOutcome.Declined
                && m.LegacyLastContactOutcome != LegacyFollowUpOutcome.ReportedDeceased),
            LegacyQueue.NoEmail => unclaimed.Where(m =>
                m.LegacyContactAttempts == 0 && m.User.Email!.EndsWith(PlaceholderSuffix)),
            LegacyQueue.ReadyToContact => unclaimed.Where(m =>
                m.LegacyContactAttempts == 0 && !m.User.Email!.EndsWith(PlaceholderSuffix)),
            _ => legacy,
        };
    }
}
```

- [ ] **Step 5: `LegacyClaimQueueSettings`** — create `src/PSMPE.Portal.Application/LegacyImport/LegacyClaimQueueSettings.cs`

```csharp
using Microsoft.EntityFrameworkCore;
using PSMPE.Portal.Application.Common.Interfaces;

namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>Limits for bulk claim emails (spec §9). The daily limit keeps the mail provider happy
/// and gives staff a manageable number of replies/calls per day.</summary>
public static class LegacyClaimQueueSettings
{
    public const string DailyLimitConfigKey = "LegacyClaimDailySendLimit";
    public const int DefaultDailyLimit = 150;
    public const int MaxAttempts = 3;
    public static readonly TimeSpan RetryDelay = TimeSpan.FromDays(1);
    /// <summary>"Per day" is a rolling window, so restarts and the hourly job can't exceed it.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    /// <summary>Read fresh each time (no cache): admins may change it and expect the next run to obey.</summary>
    public static async Task<int> GetDailyLimitAsync(IApplicationDbContext db, CancellationToken cancellationToken = default)
    {
        var value = await db.SystemConfigs.AsNoTracking()
            .Where(c => c.Key == DailyLimitConfigKey).Select(c => c.Value).FirstOrDefaultAsync(cancellationToken);
        return int.TryParse(value, out var limit) && limit >= 0 ? limit : DefaultDailyLimit;
    }
}
```

- [ ] **Step 6: Seed the config row** — in `SystemConfigSeeder.DefaultConfig`, add after the `MembershipGracePeriodDays` line:

```csharp
        ("LegacyClaimDailySendLimit", "150", "Most legacy claim emails the bulk sender sends in any 24 hours."),
```

- [ ] **Step 7: Temporary password lifetime** — in `LegacyAccount`, add after `ClaimLinkLifetime`:

```csharp
    /// <summary>How long a temporary password from assisted activation works before staff must issue a new one.</summary>
    public static readonly TimeSpan TemporaryPasswordLifetime = TimeSpan.FromDays(7);
```

- [ ] **Step 8: DTOs** — create `src/PSMPE.Portal.Application/LegacyImport/LegacyRecordsDtos.cs`

```csharp
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>One row of the Legacy Records tab. Email is null when only the placeholder is on file.</summary>
public record LegacyRecordRowDto(
    Guid MemberId,
    string? MembershipNo,
    string Name,
    string? LegacyFullName,
    string? Email,
    string? MobileNumber,
    string? ChapterName,
    string Status,
    DateTimeOffset? ClaimedAt,
    int ContactAttempts,
    DateTimeOffset? LastContactAt,
    string? LastContactOutcome,
    bool ClaimLinkQueued,
    bool NoResponseToEmail,
    DateTimeOffset? ValidatedAt);

/// <summary>Counts for the queue pills and tab badge, plus the bulk sender's state.</summary>
public record LegacyRecordsSummaryDto(
    IReadOnlyDictionary<string, int> QueueCounts,
    /// <summary>Records not yet validated and not deceased - the tab badge.</summary>
    int OpenCount,
    int ClaimLinksQueued,
    int ClaimLinksSentLast24h,
    int DailyLimit);

public record LegacyFollowUpDto(
    Guid Id, DateTimeOffset At, string? ByName, string Channel, string Outcome, string? Note);

public record AddLegacyFollowUpRequest(LegacyFollowUpChannel Channel, LegacyFollowUpOutcome Outcome, string? Note);

/// <summary>Either explicit member ids, or a whole queue (ReadyToContact / ContactedWaiting only).</summary>
public record QueueLegacyClaimLinksRequest(IReadOnlyList<Guid>? MemberIds, LegacyQueue? Queue);

public record QueueLegacyClaimLinksResponse(int Queued, int Skipped);

/// <summary>Spec §10. Standing: "Active" (dues known paid until ActiveUntil) or "NeedsRenewal".</summary>
public record LegacyValidationRequest(
    string IdentityCheck,
    DateOnly? PrcValidUntil,
    string Standing,
    DateOnly? ActiveUntil,
    bool DetailsReviewed);

public record LinkLegacyRecordRequest(Guid TargetMemberId, string LegacyMembershipNo, bool ReplaceMembershipNo = false);

public record LinkLegacyRecordResponse(Guid MemberId, string MembershipNo);
```

- [ ] **Step 9: Build and run the unit tests**

Run: `dotnet build src/PSMPE.Portal.sln -m:1` then `dotnet test tests/PSMPE.Portal.Application.UnitTests --no-build --filter LegacyFollowUpsTests`
Expected: 7 passed (the Theory counts 3). Then the whole project: 354 passing.

- [ ] **Step 10: Commit**

```bash
git add src/PSMPE.Portal.Application/LegacyImport src/PSMPE.Portal.Infrastructure/Persistence/Seed/SystemConfigSeeder.cs tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyFollowUpsTests.cs
git commit -m "feat(legacy-records): follow-up and queue rules, claim queue settings, DTOs"
```

---

## Part B — Endpoints

All endpoints go in `LegacyMembersController` (`api/admin/legacy-members`). Reads need `Permissions.Members.View`; anything that changes data needs `Permissions.Members.Manage`.

### Task 3: Follow-up log (and automatic entries for single claim links and assisted activation)

**Files:**
- Modify: `src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs`
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyFollowUpTests.cs`

- [ ] **Step 1: Write the failing tests** — create `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyFollowUpTests.cs`

```csharp
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Persistence;
using PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

public class LegacyFollowUpTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public LegacyFollowUpTests(CustomWebApplicationFactory factory)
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

    private async Task<Member> ReloadMemberAsync(Guid memberId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Members.AsNoTracking().SingleAsync(m => m.Id == memberId);
    }

    [Fact]
    public async Task AddFollowUp_StoresIt_AndUpdatesTheContactSummary()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/follow-ups", token,
            new AddLegacyFollowUpRequest(LegacyFollowUpChannel.Phone, LegacyFollowUpOutcome.NoAnswer, "Rang twice"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var list = await (await SendAsync(HttpMethod.Get, $"/api/admin/legacy-members/{member.Id}/follow-ups", token))
            .Content.ReadFromJsonAsync<List<LegacyFollowUpDto>>();
        var entry = Assert.Single(list!);
        Assert.Equal("Phone", entry.Channel);
        Assert.Equal("NoAnswer", entry.Outcome);
        Assert.Equal("Rang twice", entry.Note);
        Assert.NotNull(entry.ByName);

        var reloaded = await ReloadMemberAsync(member.Id);
        Assert.Equal(1, reloaded.LegacyContactAttempts);
        Assert.Equal(1, reloaded.LegacyUnreachableStreak);
        Assert.Equal(LegacyFollowUpOutcome.NoAnswer, reloaded.LegacyLastContactOutcome);
    }

    [Fact]
    public async Task FollowUps_AreListedNewestFirst()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);
        await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/follow-ups", token,
            new AddLegacyFollowUpRequest(LegacyFollowUpChannel.Phone, LegacyFollowUpOutcome.NoAnswer, null));
        await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/follow-ups", token,
            new AddLegacyFollowUpRequest(LegacyFollowUpChannel.Sms, LegacyFollowUpOutcome.WillSelfClaim, null));

        var list = await (await SendAsync(HttpMethod.Get, $"/api/admin/legacy-members/{member.Id}/follow-ups", token))
            .Content.ReadFromJsonAsync<List<LegacyFollowUpDto>>();

        Assert.Equal(new[] { "WillSelfClaim", "NoAnswer" }, list!.Select(f => f.Outcome).ToArray());
    }

    [Fact]
    public async Task AddFollowUp_RejectsAnOverlongNote_AndNonLegacyMembers()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        var tooLong = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/follow-ups", token,
            new AddLegacyFollowUpRequest(LegacyFollowUpChannel.Phone, LegacyFollowUpOutcome.NoAnswer, new string('x', 1001)));
        var missing = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{Guid.NewGuid()}/follow-ups", token,
            new AddLegacyFollowUpRequest(LegacyFollowUpChannel.Phone, LegacyFollowUpOutcome.NoAnswer, null));

        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task AddFollowUp_RequiresMemberManagement()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Member);

        var response = await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/follow-ups", token,
            new AddLegacyFollowUpRequest(LegacyFollowUpChannel.Phone, LegacyFollowUpOutcome.NoAnswer, null));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task SingleClaimLink_LogsAClaimLinkSentFollowUp()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/claim-link", token, new SendLegacyClaimLinkRequest(null));

        var reloaded = await ReloadMemberAsync(member.Id);
        Assert.Equal(LegacyFollowUpOutcome.ClaimLinkSent, reloaded.LegacyLastContactOutcome);
        Assert.Equal(1, reloaded.LegacyContactAttempts);
    }

    [Fact]
    public async Task AssistedActivation_LogsAnActivatedWithAssistanceFollowUp()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await TokenForAsync(RoleNames.Admin);

        await SendAsync(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/assisted-activation", token,
            new AssistedActivationRequest($"{Guid.NewGuid():N}@example.com", "WalkIn"));

        var reloaded = await ReloadMemberAsync(member.Id);
        Assert.Equal(LegacyFollowUpOutcome.ActivatedWithAssistance, reloaded.LegacyLastContactOutcome);
    }
}
```

- [ ] **Step 2: Run to confirm failure**

Run: `dotnet build src/PSMPE.Portal.sln -m:1` then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter LegacyFollowUpTests`
Expected: FAIL — the follow-up routes return 404/405 and the summary is not updated.

- [ ] **Step 3: Implement.** In `LegacyMembersController`:

Add these `using`s if missing: `PSMPE.Portal.Application.LegacyImport` (already there), `PSMPE.Portal.Domain.Enums` (already there).

Add a private helper (next to `EmailAudit`):

```csharp
    /// <summary>Adds a follow-up and updates the member's contact summary. The caller saves.</summary>
    private async Task AddFollowUpAsync(Guid memberId, LegacyFollowUpChannel channel, LegacyFollowUpOutcome outcome,
        string? note, Guid? byUserId, CancellationToken cancellationToken)
    {
        var member = await db.Members.FirstAsync(m => m.Id == memberId, cancellationToken);
        var followUp = new LegacyFollowUp
        {
            MemberId = memberId, At = DateTimeOffset.UtcNow, ByUserId = byUserId,
            Channel = channel, Outcome = outcome, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        };
        db.LegacyFollowUps.Add(followUp);
        LegacyFollowUps.Apply(member, followUp);
    }
```

Add the two endpoints:

```csharp
    [HttpGet("{memberId:guid}/follow-ups")]
    [RequirePermission(Permissions.Members.View)]
    public async Task<ActionResult<IReadOnlyList<LegacyFollowUpDto>>> GetFollowUps(Guid memberId, CancellationToken cancellationToken)
    {
        var followUps = await db.LegacyFollowUps.AsNoTracking()
            .Where(f => f.MemberId == memberId)
            .OrderByDescending(f => f.At)
            .ToListAsync(cancellationToken);

        var userIds = followUps.Where(f => f.ByUserId != null).Select(f => f.ByUserId!.Value).Distinct().ToList();
        var names = await userManager.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken);

        return Ok(followUps.Select(f => new LegacyFollowUpDto(
            f.Id, f.At, f.ByUserId is { } id && names.TryGetValue(id, out var name) ? name : null,
            f.Channel.ToString(), f.Outcome.ToString(), f.Note)).ToList());
    }

    [HttpPost("{memberId:guid}/follow-ups")]
    [RequirePermission(Permissions.Members.Manage)]
    public async Task<IActionResult> AddFollowUp(Guid memberId, AddLegacyFollowUpRequest request, CancellationToken cancellationToken)
    {
        if (request.Note?.Length > LegacyFollowUps.NoteMaxLength)
        {
            return BadRequest(new { message = $"Keep the note under {LegacyFollowUps.NoteMaxLength} characters.", code = "NOTE_TOO_LONG" });
        }

        var isLegacy = await db.Members.AnyAsync(m => m.Id == memberId && m.User.IsLegacyImport, cancellationToken);
        if (!isLegacy)
        {
            return NotFound();
        }

        await AddFollowUpAsync(memberId, request.Channel, request.Outcome, request.Note, CallerId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await auditLog.RecordAsync("legacy.follow_up", CallerId, actorIp: null, "Member", memberId,
            JsonSerializer.Serialize(new { channel = request.Channel.ToString(), outcome = request.Outcome.ToString() }), cancellationToken);
        return StatusCode(StatusCodes.Status201Created);
    }
```

In `SendClaimLink`, immediately before the `auditLog.RecordAsync("legacy.claim_link_sent", …)` call, add:

```csharp
        await AddFollowUpAsync(member!.Id, LegacyFollowUpChannel.Email, LegacyFollowUpOutcome.ClaimLinkSent, null, CallerId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
```

In `AssistedActivation`, immediately before the `auditLog.RecordAsync("legacy.assisted_activation", …)` call, add:

```csharp
        var channel = request.IdentityCheck == "WalkIn" || request.IdentityCheck == "PrcIdSeen"
            ? LegacyFollowUpChannel.WalkIn : LegacyFollowUpChannel.Phone;
        await AddFollowUpAsync(member!.Id, channel, LegacyFollowUpOutcome.ActivatedWithAssistance,
            $"Identity check: {request.IdentityCheck}", CallerId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
```

(`db` is the same scoped `ApplicationDbContext` that `userManager` uses, so these saves are ordinary writes in the same unit of work.)

- [ ] **Step 4: Run the tests**

Run: build, then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter "LegacyFollowUpTests|LegacyMembersControllerTests"`
Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyFollowUpTests.cs
git commit -m "feat(legacy-records): follow-up log endpoints; claim links and assisted activation log follow-ups"
```

---

### Task 4: Queue list and summary

**Files:**
- Modify: `src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs`
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyRecordsTests.cs`

The test class creates its **own** factory per test (`await using var factory = new CustomWebApplicationFactory();`) so counts are exact and other tests' members never leak in.

- [ ] **Step 1: Write the failing tests** — create `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyRecordsTests.cs`

```csharp
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Application.Common.Models;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Persistence;
using PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

public class LegacyRecordsTests
{
    /// <summary>One record per queue, built directly in the database.</summary>
    private static async Task<Dictionary<LegacyQueue, Guid>> SeedOnePerQueueAsync(CustomWebApplicationFactory factory)
    {
        var ids = new Dictionary<LegacyQueue, Guid>();
        var services = factory.Services;

        ids[LegacyQueue.ReadyToContact] = (await LegacyMemberTestData.CreateUnclaimedAsync(services)).Member.Id;
        ids[LegacyQueue.NoEmail] = (await LegacyMemberTestData.CreateUnclaimedAsync(services, email: $"legacy-{Guid.NewGuid():N}@invalid.local")).Member.Id;
        ids[LegacyQueue.ContactedWaiting] = (await LegacyMemberTestData.CreateUnclaimedAsync(services)).Member.Id;
        ids[LegacyQueue.Unreachable] = (await LegacyMemberTestData.CreateUnclaimedAsync(services)).Member.Id;
        ids[LegacyQueue.ClaimedCheckValidity] = (await LegacyMemberTestData.CreateUnclaimedAsync(services)).Member.Id;
        ids[LegacyQueue.Validated] = (await LegacyMemberTestData.CreateUnclaimedAsync(services)).Member.Id;
        ids[LegacyQueue.Deceased] = (await LegacyMemberTestData.CreateUnclaimedAsync(services, status: MembershipStatus.Deactivated)).Member.Id;

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var waiting = await db.Members.SingleAsync(m => m.Id == ids[LegacyQueue.ContactedWaiting]);
        waiting.LegacyContactAttempts = 1;
        waiting.LegacyLastContactAt = DateTimeOffset.UtcNow.AddDays(-20);
        waiting.LegacyLastContactOutcome = LegacyFollowUpOutcome.ClaimLinkSent;

        var unreachable = await db.Members.SingleAsync(m => m.Id == ids[LegacyQueue.Unreachable]);
        unreachable.LegacyContactAttempts = 3;
        unreachable.LegacyUnreachableStreak = 3;
        unreachable.LegacyLastContactOutcome = LegacyFollowUpOutcome.NoAnswer;

        var claimed = await db.Members.Include(m => m.User).SingleAsync(m => m.Id == ids[LegacyQueue.ClaimedCheckValidity]);
        claimed.User.LegacyClaimedAt = DateTimeOffset.UtcNow;

        var validated = await db.Members.Include(m => m.User).SingleAsync(m => m.Id == ids[LegacyQueue.Validated]);
        validated.User.LegacyClaimedAt = DateTimeOffset.UtcNow;
        validated.LegacyValidatedAt = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync();
        return ids;
    }

    private static async Task<(HttpClient Client, string Token)> AdminAsync(CustomWebApplicationFactory factory)
    {
        await factory.InitializeAsync();
        var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return (client, (await client.CreatePrivilegedUserAsync(users, RoleNames.Admin)).Token);
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string url, string token)
    {
        var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, url).WithBearer(token));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task EveryQueue_ReturnsExactlyItsOwnRecord()
    {
        await using var factory = new CustomWebApplicationFactory();
        var (client, token) = await AdminAsync(factory);
        var ids = await SeedOnePerQueueAsync(factory);

        foreach (var (queue, memberId) in ids)
        {
            var page = await GetAsync<PagedResult<LegacyRecordRowDto>>(client, $"/api/admin/legacy-members?queue={queue}", token);
            Assert.True(page.TotalCount == 1, $"{queue} returned {page.TotalCount} rows");
            Assert.Equal(memberId, page.Items[0].MemberId);
        }
    }

    [Fact]
    public async Task DeclinedOrReportedDeceased_GoesToUnreachable()
    {
        await using var factory = new CustomWebApplicationFactory();
        var (client, token) = await AdminAsync(factory);
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(factory.Services);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var m = await db.Members.SingleAsync(x => x.Id == member.Id);
            m.LegacyContactAttempts = 1;
            m.LegacyLastContactOutcome = LegacyFollowUpOutcome.Declined;
            await db.SaveChangesAsync();
        }

        var page = await GetAsync<PagedResult<LegacyRecordRowDto>>(client, "/api/admin/legacy-members?queue=Unreachable", token);

        Assert.Equal(member.Id, Assert.Single(page.Items).MemberId);
    }

    [Fact]
    public async Task Rows_HideThePlaceholderEmail_AndFlagNoResponseAfter14Days()
    {
        await using var factory = new CustomWebApplicationFactory();
        var (client, token) = await AdminAsync(factory);
        var ids = await SeedOnePerQueueAsync(factory);

        var noEmail = await GetAsync<PagedResult<LegacyRecordRowDto>>(client, "/api/admin/legacy-members?queue=NoEmail", token);
        var waiting = await GetAsync<PagedResult<LegacyRecordRowDto>>(client, "/api/admin/legacy-members?queue=ContactedWaiting", token);

        Assert.Null(noEmail.Items[0].Email);
        Assert.True(waiting.Items[0].NoResponseToEmail);
        Assert.Equal("ClaimLinkSent", waiting.Items[0].LastContactOutcome);
    }

    [Fact]
    public async Task Search_MatchesMembershipNoAndTheNameAsListed()
    {
        await using var factory = new CustomWebApplicationFactory();
        var (client, token) = await AdminAsync(factory);
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(factory.Services);
        await LegacyMemberTestData.CreateUnclaimedAsync(factory.Services);

        var byNo = await GetAsync<PagedResult<LegacyRecordRowDto>>(client, $"/api/admin/legacy-members?search={member.MembershipNo}", token);
        var byListedName = await GetAsync<PagedResult<LegacyRecordRowDto>>(client, "/api/admin/legacy-members?search=tester,%20legacy", token);

        Assert.Equal(member.Id, Assert.Single(byNo.Items).MemberId);
        Assert.Equal(2, byListedName.TotalCount);
    }

    [Fact]
    public async Task Summary_CountsEachQueue_AndTheOpenTotal()
    {
        await using var factory = new CustomWebApplicationFactory();
        var (client, token) = await AdminAsync(factory);
        await SeedOnePerQueueAsync(factory);

        var summary = await GetAsync<LegacyRecordsSummaryDto>(client, "/api/admin/legacy-members/summary", token);

        foreach (var queue in Enum.GetNames<LegacyQueue>())
        {
            Assert.Equal(1, summary.QueueCounts[queue]);
        }

        Assert.Equal(5, summary.OpenCount); // everything except Validated and Deceased
        Assert.Equal(LegacyClaimQueueSettings.DefaultDailyLimit, summary.DailyLimit);
        Assert.Equal(0, summary.ClaimLinksQueued);
    }

    [Fact]
    public async Task List_IsHiddenFromMembers()
    {
        await using var factory = new CustomWebApplicationFactory();
        await factory.InitializeAsync();
        var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var token = (await client.CreatePrivilegedUserAsync(scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>(), RoleNames.Member)).Token;

        var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/admin/legacy-members?queue=ReadyToContact").WithBearer(token));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
```

- [ ] **Step 2: Run to confirm failure**

Run: build, then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter LegacyRecordsTests`
Expected: FAIL (405 / 404 on the new routes).

- [ ] **Step 3: Implement.** In `LegacyMembersController` add `using PSMPE.Portal.Application.Common.Models;` and:

```csharp
    private const int MaxPageSize = 100;

    /// <summary>Legacy Records tab. queue omitted = every legacy record (used by the link search).</summary>
    [HttpGet]
    [RequirePermission(Permissions.Members.View)]
    public async Task<ActionResult<PagedResult<LegacyRecordRowDto>>> List(
        [FromQuery] LegacyQueue? queue, [FromQuery] string? search,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var query = db.Members.AsNoTracking().InQueue(queue);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(m =>
                m.FirstName.ToLower().Contains(s) || m.LastName.ToLower().Contains(s)
                || (m.LegacyFullName != null && m.LegacyFullName.ToLower().Contains(s))
                || (m.MembershipNo != null && m.MembershipNo.ToLower().Contains(s))
                || (m.User.Email != null && m.User.Email.ToLower().Contains(s))
                || (m.MobileNumber != null && m.MobileNumber.Contains(s)));
        }

        var total = await query.CountAsync(cancellationToken);
        var noResponseBefore = DateTimeOffset.UtcNow - LegacyFollowUps.NoResponseAfter;
        const string placeholderSuffix = "@" + LegacyAccount.PlaceholderDomain;

        // Work queues read oldest-contact first (never-contacted first), then by name.
        var rows = await query
            .OrderBy(m => m.LegacyLastContactAt).ThenBy(m => m.LastName).ThenBy(m => m.FirstName)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(m => new LegacyRecordRowDto(
                m.Id,
                m.MembershipNo,
                m.LastName + ", " + m.FirstName,
                m.LegacyFullName,
                m.User.Email != null && m.User.Email.EndsWith(placeholderSuffix) ? null : m.User.Email,
                m.MobileNumber,
                m.Chapter != null ? m.Chapter.Name : null,
                m.Status.ToString(),
                m.User.LegacyClaimedAt,
                m.LegacyContactAttempts,
                m.LegacyLastContactAt,
                m.LegacyLastContactOutcome.HasValue ? m.LegacyLastContactOutcome.Value.ToString() : null,
                db.LegacyClaimSends.Any(s => s.MemberId == m.Id && s.Status == LegacyClaimSendStatus.Queued),
                m.User.LegacyClaimedAt == null
                    && m.LegacyLastContactOutcome == LegacyFollowUpOutcome.ClaimLinkSent
                    && m.LegacyLastContactAt <= noResponseBefore,
                m.LegacyValidatedAt))
            .ToListAsync(cancellationToken);

        return Ok(new PagedResult<LegacyRecordRowDto>(rows, total, page, pageSize));
    }

    [HttpGet("summary")]
    [RequirePermission(Permissions.Members.View)]
    public async Task<ActionResult<LegacyRecordsSummaryDto>> Summary(CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, int>();
        foreach (var queue in Enum.GetValues<LegacyQueue>())
        {
            // Seven small COUNTs on indexed columns; cheaper to reason about than one GROUP BY over a CASE.
            counts[queue.ToString()] = await db.Members.InQueue(queue).CountAsync(cancellationToken);
        }

        var open = counts.Where(c => c.Key != nameof(LegacyQueue.Validated) && c.Key != nameof(LegacyQueue.Deceased)).Sum(c => c.Value);
        var since = DateTimeOffset.UtcNow - LegacyClaimQueueSettings.Window;
        var queued = await db.LegacyClaimSends.CountAsync(s => s.Status == LegacyClaimSendStatus.Queued, cancellationToken);
        var sent = await db.LegacyClaimSends.CountAsync(s => s.Status == LegacyClaimSendStatus.Sent && s.SentAt >= since, cancellationToken);
        var limit = await LegacyClaimQueueSettings.GetDailyLimitAsync(db, cancellationToken);

        return Ok(new LegacyRecordsSummaryDto(counts, open, queued, sent, limit));
    }
```

Route order note: `[HttpGet("summary")]` is a literal segment and `{memberId:guid}` only matches GUIDs, so they never collide.

- [ ] **Step 4: Run the tests**

Run: build, then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter LegacyRecordsTests`
Expected: 6 passed.

- [ ] **Step 5: Commit**

```bash
git add src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyRecordsTests.cs
git commit -m "feat(legacy-records): queue list and summary endpoints"
```

---

### Task 5: Bulk claim emails — queue, processor, hourly job

**Files:**
- Create: `src/PSMPE.Portal.WebAPI/Services/LegacyClaimQueueProcessor.cs`
- Create: `src/PSMPE.Portal.WebAPI/Services/LegacyClaimQueueBackgroundService.cs`
- Modify: `src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs`, `src/PSMPE.Portal.WebAPI/Program.cs`
- Modify: `tests/PSMPE.Portal.WebAPI.IntegrationTests/CustomWebApplicationFactory.cs`
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyClaimQueueTests.cs`

- [ ] **Step 1: Keep the hourly job out of tests.** In `CustomWebApplicationFactory.ConfigureWebHost`, inside `builder.ConfigureServices(services => { … })`, add at the end:

```csharp
            // Tests drive LegacyClaimQueueProcessor directly; a background tick would race them.
            var queueJob = services.SingleOrDefault(d => d.ImplementationType == typeof(PSMPE.Portal.WebAPI.Services.LegacyClaimQueueBackgroundService));
            if (queueJob is not null) services.Remove(queueJob);
```

- [ ] **Step 2: Write the failing tests** — create `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyClaimQueueTests.cs`

```csharp
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Persistence;
using PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;
using PSMPE.Portal.WebAPI.Services;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

/// <summary>Each test gets its own factory so queue and send counts are exact.</summary>
public class LegacyClaimQueueTests
{
    private static async Task<(HttpClient Client, string Token)> AdminAsync(CustomWebApplicationFactory factory)
    {
        await factory.InitializeAsync();
        var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return (client, (await client.CreatePrivilegedUserAsync(users, RoleNames.Admin)).Token);
    }

    private static async Task<QueueLegacyClaimLinksResponse> QueueAsync(HttpClient client, string token, QueueLegacyClaimLinksRequest body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/legacy-members/claim-links/queue").WithBearer(token);
        request.Content = JsonContent.Create(body);
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<QueueLegacyClaimLinksResponse>())!;
    }

    private static async Task<LegacyClaimQueueResult> ProcessAsync(CustomWebApplicationFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<LegacyClaimQueueProcessor>().ProcessAsync();
    }

    private static async Task SetDailyLimitAsync(CustomWebApplicationFactory factory, int limit)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.SystemConfigs.Add(new SystemConfig { Key = LegacyClaimQueueSettings.DailyLimitConfigKey, Value = limit.ToString() });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task QueueWholeFilter_QueuesOnlyEligibleRecords()
    {
        await using var factory = new CustomWebApplicationFactory();
        var (client, token) = await AdminAsync(factory);
        await LegacyMemberTestData.CreateUnclaimedAsync(factory.Services);
        await LegacyMemberTestData.CreateUnclaimedAsync(factory.Services);
        await LegacyMemberTestData.CreateUnclaimedAsync(factory.Services, email: $"legacy-{Guid.NewGuid():N}@invalid.local");

        var result = await QueueAsync(client, token, new QueueLegacyClaimLinksRequest(null, LegacyQueue.ReadyToContact));

        Assert.Equal(2, result.Queued);
    }

    [Fact]
    public async Task QueueSelected_SkipsPlaceholderDeactivatedClaimedAndAlreadyQueued()
    {
        await using var factory = new CustomWebApplicationFactory();
        var (client, token) = await AdminAsync(factory);
        var ok = (await LegacyMemberTestData.CreateUnclaimedAsync(factory.Services)).Member.Id;
        var noEmail = (await LegacyMemberTestData.CreateUnclaimedAsync(factory.Services, email: $"legacy-{Guid.NewGuid():N}@invalid.local")).Member.Id;
        var deceased = (await LegacyMemberTestData.CreateUnclaimedAsync(factory.Services, status: MembershipStatus.Deactivated)).Member.Id;

        var first = await QueueAsync(client, token, new QueueLegacyClaimLinksRequest([ok, noEmail, deceased], null));
        var again = await QueueAsync(client, token, new QueueLegacyClaimLinksRequest([ok], null));

        Assert.Equal((1, 2), (first.Queued, first.Skipped));
        Assert.Equal((0, 1), (again.Queued, again.Skipped));
    }

    [Fact]
    public async Task QueueWholeFilter_RefusesQueuesThatAreNotBulkSendable()
    {
        await using var factory = new CustomWebApplicationFactory();
        var (client, token) = await AdminAsync(factory);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/legacy-members/claim-links/queue").WithBearer(token);
        request.Content = JsonContent.Create(new QueueLegacyClaimLinksRequest(null, LegacyQueue.NoEmail));
        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Processor_SendsWithinTheDailyLimit_OldestFirst_AndLogsFollowUps()
    {
        await using var factory = new CustomWebApplicationFactory();
        var (client, token) = await AdminAsync(factory);
        await SetDailyLimitAsync(factory, 2);
        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++) ids.Add((await LegacyMemberTestData.CreateUnclaimedAsync(factory.Services)).Member.Id);
        foreach (var id in ids) await QueueAsync(client, token, new QueueLegacyClaimLinksRequest([id], null));

        var firstRun = await ProcessAsync(factory);
        var secondRun = await ProcessAsync(factory); // same 24h window: nothing left to spend

        Assert.Equal(2, firstRun.Sent);
        Assert.Equal(0, secondRun.Sent);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var sentIds = await db.LegacyClaimSends.Where(s => s.Status == LegacyClaimSendStatus.Sent).Select(s => s.MemberId).ToListAsync();
        Assert.Equal(ids.Take(2).OrderBy(x => x), sentIds.OrderBy(x => x));
        Assert.Equal(2, await db.LegacyFollowUps.CountAsync(f => f.Outcome == LegacyFollowUpOutcome.ClaimLinkSent));
        Assert.Equal(1, await db.Members.CountAsync(m => ids.Contains(m.Id) && m.LegacyContactAttempts == 0));
    }

    [Fact]
    public async Task Processor_SkipsRecordsClaimedSinceTheyWereQueued()
    {
        await using var factory = new CustomWebApplicationFactory();
        var (client, token) = await AdminAsync(factory);
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(factory.Services);
        await QueueAsync(client, token, new QueueLegacyClaimLinksRequest([member.Id], null));
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var u = (await users.FindByIdAsync(user.Id.ToString()))!;
            u.LegacyClaimedAt = DateTimeOffset.UtcNow;
            await users.UpdateAsync(u);
        }

        var result = await ProcessAsync(factory);

        Assert.Equal((0, 1), (result.Sent, result.Skipped));
    }

    [Fact]
    public async Task Processor_RetriesAFailedSendNextDay_ThenGivesUpAfterThreeAttempts()
    {
        await using var factory = new CustomWebApplicationFactory();
        var (client, token) = await AdminAsync(factory);
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(factory.Services);
        await QueueAsync(client, token, new QueueLegacyClaimLinksRequest([member.Id], null));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var row = await db.LegacyClaimSends.SingleAsync(s => s.MemberId == member.Id);

        // Simulate two earlier failures; the third failure must mark it Failed.
        row.Attempts = 2;
        await db.SaveChangesAsync();
        LegacyClaimQueueProcessor.RecordFailure(row, "smtp down", DateTimeOffset.UtcNow);
        Assert.Equal(LegacyClaimSendStatus.Failed, row.Status);

        var fresh = new LegacyClaimSend { MemberId = member.Id };
        var now = DateTimeOffset.UtcNow;
        LegacyClaimQueueProcessor.RecordFailure(fresh, "smtp down", now);
        Assert.Equal(LegacyClaimSendStatus.Queued, fresh.Status);
        Assert.Equal(now + LegacyClaimQueueSettings.RetryDelay, fresh.NextAttemptAt);
    }
}
```

- [ ] **Step 3: Run to confirm failure**

Run: `dotnet build src/PSMPE.Portal.sln -m:1`
Expected: build FAILS — `LegacyClaimQueueProcessor`, `LegacyClaimQueueResult` do not exist.

- [ ] **Step 4: Processor** — create `src/PSMPE.Portal.WebAPI/Services/LegacyClaimQueueProcessor.cs`

```csharp
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.WebAPI.Services;

public record LegacyClaimQueueResult(int Sent, int Failed, int Skipped);

/// <summary>
/// Sends queued bulk claim emails (spec §9): oldest due first, never more than the daily limit in
/// any rolling 24 hours. Each send logs a ClaimLinkSent follow-up for the admin who queued it.
/// A record that became ineligible while waiting (claimed, deactivated, placeholder email) is
/// marked Skipped. A failed send is retried a day later, up to MaxAttempts.
/// </summary>
public class LegacyClaimQueueProcessor(
    IApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    LegacyClaimLinkSender linkSender,
    IAuditLogService auditLog,
    ILogger<LegacyClaimQueueProcessor> logger)
{
    public async Task<LegacyClaimQueueResult> ProcessAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var limit = await LegacyClaimQueueSettings.GetDailyLimitAsync(db, cancellationToken);
        var since = now - LegacyClaimQueueSettings.Window;
        var sentInWindow = await db.LegacyClaimSends.CountAsync(
            s => s.Status == LegacyClaimSendStatus.Sent && s.SentAt >= since, cancellationToken);
        var budget = limit - sentInWindow;
        if (budget <= 0)
        {
            return new LegacyClaimQueueResult(0, 0, 0);
        }

        var due = await db.LegacyClaimSends
            .Where(s => s.Status == LegacyClaimSendStatus.Queued && s.NextAttemptAt <= now)
            .OrderBy(s => s.CreatedAt)
            .Take(budget)
            .ToListAsync(cancellationToken);

        int sent = 0, failed = 0, skipped = 0;
        foreach (var row in due)
        {
            var member = await db.Members.FirstOrDefaultAsync(m => m.Id == row.MemberId, cancellationToken);
            var user = member is null ? null : await userManager.FindByIdAsync(member.UserId.ToString());
            if (member is null || user is null || !LegacyAccount.IsUnclaimed(user)
                || member.Status == MembershipStatus.Deactivated || LegacyAccount.IsPlaceholderEmail(user.Email))
            {
                row.Status = LegacyClaimSendStatus.Skipped;
                skipped++;
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            row.Attempts++;
            var (ok, _) = await linkSender.SendAsync(user, cancellationToken);
            if (!ok)
            {
                RecordFailure(row, "Email could not be sent.", now, alreadyCounted: true);
                failed++;
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            row.Status = LegacyClaimSendStatus.Sent;
            row.SentAt = DateTimeOffset.UtcNow;
            var followUp = new LegacyFollowUp
            {
                MemberId = member.Id, At = row.SentAt.Value, ByUserId = row.QueuedByUserId,
                Channel = LegacyFollowUpChannel.Email, Outcome = LegacyFollowUpOutcome.ClaimLinkSent, Note = "Bulk send",
            };
            db.LegacyFollowUps.Add(followUp);
            LegacyFollowUps.Apply(member, followUp);
            await db.SaveChangesAsync(cancellationToken);
            await auditLog.RecordAsync("legacy.claim_link_sent", row.QueuedByUserId, actorIp: null, "Member", member.Id,
                JsonSerializer.Serialize(new { by = "bulk" }), cancellationToken);
            sent++;
        }

        if (due.Count > 0)
        {
            logger.LogInformation("Legacy claim queue: {Sent} sent, {Failed} failed, {Skipped} skipped", sent, failed, skipped);
        }

        return new LegacyClaimQueueResult(sent, failed, skipped);
    }

    /// <summary>Counts a failed attempt: retry a day later, or give up after MaxAttempts.
    /// alreadyCounted = the caller has already incremented Attempts for this try.</summary>
    public static void RecordFailure(LegacyClaimSend row, string error, DateTimeOffset now, bool alreadyCounted = false)
    {
        if (!alreadyCounted)
        {
            row.Attempts++;
        }

        row.LastError = error;
        if (row.Attempts >= LegacyClaimQueueSettings.MaxAttempts)
        {
            row.Status = LegacyClaimSendStatus.Failed;
        }
        else
        {
            row.NextAttemptAt = now + LegacyClaimQueueSettings.RetryDelay;
        }
    }
}
```

- [ ] **Step 5: Background service** — create `src/PSMPE.Portal.WebAPI/Services/LegacyClaimQueueBackgroundService.cs`

```csharp
namespace PSMPE.Portal.WebAPI.Services;

/// <summary>
/// Hourly tick for LegacyClaimQueueProcessor - same shape as MembershipLifecycleBackgroundService
/// (runs once at startup, then on a PeriodicTimer, one DI scope per tick). Hourly rather than daily
/// so a freshly queued batch starts going out within the hour; the processor's rolling 24h limit is
/// what keeps it at "N per day".
/// </summary>
public class LegacyClaimQueueBackgroundService(
    IServiceScopeFactory scopeFactory, ILogger<LegacyClaimQueueBackgroundService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<LegacyClaimQueueProcessor>().ProcessAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Legacy claim queue processing failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
```

- [ ] **Step 6: Register** — in `Program.cs`, right after `builder.Services.AddScoped<PSMPE.Portal.WebAPI.Services.LegacyClaimLinkSender>();` add:

```csharp
builder.Services.AddScoped<PSMPE.Portal.WebAPI.Services.LegacyClaimQueueProcessor>();
builder.Services.AddHostedService<PSMPE.Portal.WebAPI.Services.LegacyClaimQueueBackgroundService>();
```

Check how `Program.cs` handles the `legacy-import` command mode: if the command branch builds the same `builder` and runs the host, the hosted service would start during an import. Look at `WebAPI/Commands/LegacyImportCommand.cs` and the `Program.cs` hook — if the command runs *before* `app.Run()` without starting hosted services (it calls the import service from `app.Services` and exits), nothing changes. If it does call `app.StartAsync()`/`RunAsync()`, guard the registration with `if (!args.Contains("legacy-import"))` and note it in the commit message.

- [ ] **Step 7: Queue endpoint** — in `LegacyMembersController`:

```csharp
    [HttpPost("claim-links/queue")]
    [RequirePermission(Permissions.Members.Manage)]
    public async Task<ActionResult<QueueLegacyClaimLinksResponse>> QueueClaimLinks(
        QueueLegacyClaimLinksRequest request, CancellationToken cancellationToken)
    {
        IQueryable<Member> candidates;
        int requested;
        if (request.MemberIds is { Count: > 0 } ids)
        {
            var distinct = ids.Distinct().ToList();
            requested = distinct.Count;
            candidates = db.Members.InQueue(null).Where(m => distinct.Contains(m.Id));
        }
        else if (request.Queue is { } queue)
        {
            if (!LegacyQueues.BulkSendable.Contains(queue))
            {
                return BadRequest(new { message = "Claim links can only be bulk-sent from Ready to contact or Contacted, waiting.", code = "QUEUE_NOT_SENDABLE" });
            }

            candidates = db.Members.InQueue(queue);
            requested = await candidates.CountAsync(cancellationToken);
        }
        else
        {
            return BadRequest(new { message = "Choose members or a queue.", code = "NOTHING_SELECTED" });
        }

        const string placeholderSuffix = "@" + LegacyAccount.PlaceholderDomain;
        var eligible = await candidates
            .Where(m => m.Status != MembershipStatus.Deactivated
                && m.User.LegacyClaimedAt == null
                && !m.User.Email!.EndsWith(placeholderSuffix)
                && !db.LegacyClaimSends.Any(s => s.MemberId == m.Id && s.Status == LegacyClaimSendStatus.Queued))
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        foreach (var memberId in eligible)
        {
            db.LegacyClaimSends.Add(new LegacyClaimSend { MemberId = memberId, QueuedByUserId = CallerId, NextAttemptAt = now });
        }

        await db.SaveChangesAsync(cancellationToken);
        await auditLog.RecordAsync("legacy.claim_links_queued", CallerId, actorIp: null, targetType: null, targetId: null,
            JsonSerializer.Serialize(new { queued = eligible.Count, queue = request.Queue?.ToString() }), cancellationToken);
        return Ok(new QueueLegacyClaimLinksResponse(eligible.Count, requested - eligible.Count));
    }
```

If `RecordAsync`'s `targetId` parameter is a non-nullable `Guid`, pass `Guid.Empty` and `"LegacyClaimQueue"` as `targetType` instead — match the existing signature.

- [ ] **Step 8: Run the tests**

Run: build, then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter "LegacyClaimQueueTests|LegacyRecordsTests"`
Expected: all pass.

- [ ] **Step 9: Run the whole integration project** (the factory change touches every test class)

Run: `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build`
Expected: all pass.

- [ ] **Step 10: Commit**

```bash
git add src/PSMPE.Portal.WebAPI tests/PSMPE.Portal.WebAPI.IntegrationTests
git commit -m "feat(legacy-records): batched bulk claim emails with a rolling daily limit"
```

---

### Task 6: Validity check

**Files:**
- Modify: `src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs`
- Modify: `src/PSMPE.Portal.Application/LegacyImport/LegacyAccountDtos.cs` (`LegacyAccountDto` grows — used by Tasks 6–8)
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyValidationTests.cs`

- [ ] **Step 1: Grow `LegacyAccountDto`.** Replace the record in `LegacyAccountDtos.cs` with:

```csharp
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
    string MemberStatus,
    string? MembershipNo,
    bool MustChangePassword,
    DateTimeOffset? TemporaryPasswordExpiresAt,
    DateTimeOffset? ValidatedAt,
    string? ValidatedByName,
    bool HasChapter,
    DateOnly? PrcValidUntil,
    DateOnly? RenewalDueDate);
```

Update `LegacyMembersController.Get` to fill the new fields:

```csharp
        var validatedBy = member.LegacyValidatedByUserId is { } byId
            ? (await userManager.FindByIdAsync(byId.ToString()))?.DisplayName
            : null;

        return Ok(new LegacyAccountDto(
            user.IsLegacyImport, user.LegacyClaimedAt is not null, user.LegacyClaimedAt, user.Email ?? "",
            LegacyAccount.IsPlaceholderEmail(user.Email), member.LegacyFullName, member.LegacyMemberClass,
            member.LegacyNotes, user.LegacyImportBatch, member.Status.ToString(),
            member.MembershipNo, user.MustChangePassword, user.TemporaryPasswordExpiresAt,
            member.LegacyValidatedAt, validatedBy, member.ChapterId is not null,
            member.PrcValidUntilDate, member.RenewalDueDate));
```

- [ ] **Step 2: Write the failing tests** — create `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyValidationTests.cs`

```csharp
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Persistence;
using PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

public class LegacyValidationTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public LegacyValidationTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<string> AdminTokenAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return (await _client.CreatePrivilegedUserAsync(users, RoleNames.Admin)).Token;
    }

    /// <summary>A claimed legacy member with a chapter - the usual "check validity" case.</summary>
    private async Task<Guid> ClaimedWithChapterAsync()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var m = await db.Members.Include(x => x.User).SingleAsync(x => x.Id == member.Id);
        m.User.LegacyClaimedAt = DateTimeOffset.UtcNow;
        m.ChapterId = await db.Chapters.Select(c => c.Id).FirstAsync();
        await db.SaveChangesAsync();
        return member.Id;
    }

    private async Task<HttpResponseMessage> ValidateAsync(Guid memberId, string token, LegacyValidationRequest body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/legacy-members/{memberId}/validation").WithBearer(token);
        request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    private async Task<Member> ReloadAsync(Guid memberId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Members.AsNoTracking().SingleAsync(m => m.Id == memberId);
    }

    [Fact]
    public async Task Active_SetsStatusRenewalDateLicenseAndValidatedFields()
    {
        var memberId = await ClaimedWithChapterAsync();
        var token = await AdminTokenAsync();

        var response = await ValidateAsync(memberId, token,
            new LegacyValidationRequest("PrcIdSeen", Today.AddYears(2), "Active", Today.AddMonths(6), DetailsReviewed: true));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var m = await ReloadAsync(memberId);
        Assert.Equal(MembershipStatus.Active, m.Status);
        Assert.Equal(Today.AddMonths(6), m.RenewalDueDate);
        Assert.Equal(Today.AddYears(2), m.PrcValidUntilDate);
        Assert.NotNull(m.LegacyValidatedAt);
        Assert.NotNull(m.LegacyValidatedByUserId);
    }

    [Fact]
    public async Task NeedsRenewal_LeavesTheMemberExpired()
    {
        var memberId = await ClaimedWithChapterAsync();
        var token = await AdminTokenAsync();

        var response = await ValidateAsync(memberId, token,
            new LegacyValidationRequest("Phone", Today.AddYears(1), "NeedsRenewal", null, DetailsReviewed: true));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var m = await ReloadAsync(memberId);
        Assert.Equal(MembershipStatus.Expired, m.Status);
        Assert.NotNull(m.LegacyValidatedAt);
    }

    [Fact]
    public async Task Active_IsRefusedWhenTheRmpLicenseHasLapsed()
    {
        var memberId = await ClaimedWithChapterAsync();
        var token = await AdminTokenAsync();

        var response = await ValidateAsync(memberId, token,
            new LegacyValidationRequest("Phone", Today.AddDays(-1), "Active", Today.AddMonths(6), DetailsReviewed: true));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("RMP_LAPSED", await response.Content.ReadAsStringAsync());
        Assert.Null((await ReloadAsync(memberId)).LegacyValidatedAt);
    }

    [Theory]
    [InlineData("Nope", "Active", true, "IDENTITY_CHECK_REQUIRED")]
    [InlineData("Phone", "Maybe", true, "STANDING_REQUIRED")]
    [InlineData("Phone", "NeedsRenewal", false, "DETAILS_NOT_REVIEWED")]
    public async Task InvalidRequests_AreRefused(string identityCheck, string standing, bool reviewed, string code)
    {
        var memberId = await ClaimedWithChapterAsync();
        var token = await AdminTokenAsync();

        var response = await ValidateAsync(memberId, token,
            new LegacyValidationRequest(identityCheck, Today.AddYears(1), standing, Today.AddMonths(6), reviewed));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(code, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Validation_RequiresAChapter()
    {
        var (_, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var token = await AdminTokenAsync();

        var response = await ValidateAsync(member.Id, token,
            new LegacyValidationRequest("Phone", Today.AddYears(1), "NeedsRenewal", null, DetailsReviewed: true));

        Assert.Contains("CHAPTER_REQUIRED", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Get_ReportsValidation()
    {
        var memberId = await ClaimedWithChapterAsync();
        var token = await AdminTokenAsync();
        await ValidateAsync(memberId, token, new LegacyValidationRequest("Phone", Today.AddYears(1), "NeedsRenewal", null, true));

        var dto = await (await _client.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/api/admin/legacy-members/{memberId}").WithBearer(token)))
            .Content.ReadFromJsonAsync<LegacyAccountDto>();

        Assert.NotNull(dto!.ValidatedAt);
        Assert.NotNull(dto.ValidatedByName);
        Assert.True(dto.HasChapter);
    }
}
```

- [ ] **Step 3: Run to confirm failure**

Run: build, then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter LegacyValidationTests`
Expected: FAIL (405 on `/validation`).

- [ ] **Step 4: Implement** — in `LegacyMembersController`:

```csharp
    /// <summary>Spec §10: staff confirm identity, RMP license, membership standing and details.</summary>
    [HttpPost("{memberId:guid}/validation")]
    [RequirePermission(Permissions.Members.Manage)]
    public async Task<IActionResult> Validate(Guid memberId, LegacyValidationRequest request, CancellationToken cancellationToken)
    {
        if (!LegacyAccount.IdentityChecks.Contains(request.IdentityCheck))
        {
            return BadRequest(new { message = "Choose how you confirmed the member's identity.", code = "IDENTITY_CHECK_REQUIRED" });
        }

        if (request.Standing is not ("Active" or "NeedsRenewal"))
        {
            return BadRequest(new { message = "Choose the membership standing.", code = "STANDING_REQUIRED" });
        }

        if (!request.DetailsReviewed)
        {
            return BadRequest(new { message = "Review the name, chapter, address and mobile number first.", code = "DETAILS_NOT_REVIEWED" });
        }

        var member = await db.Members.Include(m => m.User).FirstOrDefaultAsync(m => m.Id == memberId, cancellationToken);
        if (member is null || !member.User.IsLegacyImport)
        {
            return NotFound();
        }

        if (member.Status == MembershipStatus.Deactivated)
        {
            return BadRequest(new { message = "This record is deactivated (deceased).", code = "LEGACY_DEACTIVATED" });
        }

        if (member.ChapterId is null)
        {
            return BadRequest(new { message = "Set the member's chapter first (Edit member).", code = "CHAPTER_REQUIRED" });
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var prcValidUntil = request.PrcValidUntil ?? member.PrcValidUntilDate;
        if (request.Standing == "Active")
        {
            if (prcValidUntil is null || prcValidUntil < today)
            {
                return BadRequest(new { message = "The RMP license has lapsed or its valid-until date is missing, so the member can't be set Active.", code = "RMP_LAPSED" });
            }

            if (request.ActiveUntil is null || request.ActiveUntil <= today)
            {
                return BadRequest(new { message = "Enter the date the member's paid dues run until (a future date).", code = "ACTIVE_UNTIL_REQUIRED" });
            }

            member.Status = MembershipStatus.Active;
            member.RenewalDueDate = request.ActiveUntil;
        }
        else
        {
            // Pays through the normal Renewal payment, which sets Active via PaymentVerification.
            member.Status = MembershipStatus.Expired;
        }

        if (request.PrcValidUntil is not null)
        {
            member.PrcValidUntilDate = request.PrcValidUntil;
        }

        member.LegacyValidatedAt = DateTimeOffset.UtcNow;
        member.LegacyValidatedByUserId = CallerId;
        await db.SaveChangesAsync(cancellationToken);

        await auditLog.RecordAsync("legacy.validated", CallerId, actorIp: null, "Member", member.Id,
            JsonSerializer.Serialize(new
            {
                identityCheck = request.IdentityCheck,
                standing = request.Standing,
                activeUntil = request.ActiveUntil,
                prcValidUntil,
                rmpLapsed = prcValidUntil is null || prcValidUntil < today,
            }), cancellationToken);
        return NoContent();
    }
```

- [ ] **Step 5: Run the tests**

Run: build, then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter "LegacyValidationTests|LegacyMembersControllerTests"`
Expected: all pass.

- [ ] **Step 6: Commit**

```bash
git add src/PSMPE.Portal.Application/LegacyImport/LegacyAccountDtos.cs src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyValidationTests.cs
git commit -m "feat(legacy-records): validity check"
```

---

### Task 7: Link a new registration to its legacy record

**Files:**
- Modify: `src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs`
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyLinkTests.cs`

Rules: the **legacy** record must be unclaimed, not deactivated, and have no payments or RMP-verification history; the **target** must be a different, non-legacy member. If the target already has a Membership No., the request must say `ReplaceMembershipNo = true` (the old number goes to the audit log). The move: PE number, legacy name/class/notes, contact summary, follow-ups and uploads go to the target; the target's user becomes `IsLegacyImport = true`, `LegacyImportBatch` copied, `LegacyClaimedAt = now`; queued claim sends are dropped; the legacy member and its user are deleted.

- [ ] **Step 1: Write the failing tests** — create `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyLinkTests.cs`

```csharp
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Persistence;
using PSMPE.Portal.WebAPI.IntegrationTests.TestSupport;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

public class LegacyLinkTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public LegacyLinkTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<string> AdminTokenAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return (await _client.CreatePrivilegedUserAsync(users, RoleNames.Admin)).Token;
    }

    /// <summary>A freshly registered, non-legacy member (no PE number unless given).</summary>
    private async Task<(Guid UserId, Guid MemberId)> CreateRegisteredMemberAsync(string? membershipNo = null)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = new ApplicationUser { UserName = email, Email = email, DisplayName = "New Registrant", EmailConfirmed = true };
        await users.CreateAsync(user, "Password123!");
        var member = new Member { UserId = user.Id, FirstName = "New", LastName = "Registrant", MemberType = MemberTypes.Regular, MembershipNo = membershipNo };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return (user.Id, member.Id);
    }

    private async Task<HttpResponseMessage> LinkAsync(string token, LinkLegacyRecordRequest body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/legacy-members/link").WithBearer(token);
        request.Content = JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    [Fact]
    public async Task Link_MovesThePeNumberAndHistory_AndDeletesTheLegacyShell()
    {
        var (legacyUser, legacy) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (targetUserId, targetId) = await CreateRegisteredMemberAsync();
        var token = await AdminTokenAsync();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.LegacyFollowUps.Add(new LegacyFollowUp { MemberId = legacy.Id, At = DateTimeOffset.UtcNow, Channel = LegacyFollowUpChannel.Phone, Outcome = LegacyFollowUpOutcome.NoAnswer });
            db.LegacyClaimSends.Add(new LegacyClaimSend { MemberId = legacy.Id });
            await db.SaveChangesAsync();
        }

        var response = await LinkAsync(token, new LinkLegacyRecordRequest(targetId, legacy.MembershipNo!.ToLowerInvariant()));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var check = _factory.Services.CreateScope();
        var checkDb = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var target = await checkDb.Members.Include(m => m.User).SingleAsync(m => m.Id == targetId);
        Assert.Equal(legacy.MembershipNo, target.MembershipNo);
        Assert.Equal("TESTER, LEGACY", target.LegacyFullName);
        Assert.True(target.User.IsLegacyImport);
        Assert.NotNull(target.User.LegacyClaimedAt);
        Assert.Equal(1, await checkDb.LegacyFollowUps.CountAsync(f => f.MemberId == targetId));
        Assert.False(await checkDb.Members.AnyAsync(m => m.Id == legacy.Id));
        Assert.False(await checkDb.LegacyClaimSends.AnyAsync(s => s.MemberId == legacy.Id));
        Assert.Null(await check.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(legacyUser.Id.ToString()));
        Assert.NotEqual(legacyUser.Id, targetUserId);
    }

    [Fact]
    public async Task Link_TargetWithAPeNumber_NeedsReplaceConfirmation()
    {
        var (_, legacy) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (_, targetId) = await CreateRegisteredMemberAsync("PE-NEW-" + Guid.NewGuid().ToString("N")[..6]);
        var token = await AdminTokenAsync();

        var refused = await LinkAsync(token, new LinkLegacyRecordRequest(targetId, legacy.MembershipNo!));
        var accepted = await LinkAsync(token, new LinkLegacyRecordRequest(targetId, legacy.MembershipNo!, ReplaceMembershipNo: true));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("TARGET_HAS_MEMBERSHIP_NO", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task Link_RefusesClaimedLegacyRecords_AndLegacyTargets()
    {
        var (_, claimed) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (_, legacyTarget) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var (_, registered) = await CreateRegisteredMemberAsync();
        var token = await AdminTokenAsync();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var m = await db.Members.Include(x => x.User).SingleAsync(x => x.Id == claimed.Id);
            m.User.LegacyClaimedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
        }

        var claimedResponse = await LinkAsync(token, new LinkLegacyRecordRequest(registered, claimed.MembershipNo!));
        var legacyTargetResponse = await LinkAsync(token, new LinkLegacyRecordRequest(legacyTarget.Id, claimed.MembershipNo!));
        var unknown = await LinkAsync(token, new LinkLegacyRecordRequest(registered, "PE-NOPE"));

        Assert.Equal(HttpStatusCode.Conflict, claimedResponse.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, legacyTargetResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }
}
```

- [ ] **Step 2: Run to confirm failure**

Run: build, then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter LegacyLinkTests`
Expected: FAIL (405 on `/link`).

- [ ] **Step 3: Implement** — in `LegacyMembersController` (the controller needs the concrete context for a transaction: add `using Microsoft.EntityFrameworkCore.Storage;` is **not** needed — use `db` as `DbContext` via a cast as below):

```csharp
    /// <summary>Spec §8 "Link to legacy record": a member registered fresh (new email) while their
    /// imported record sat unclaimed. Moves the PE number and legacy history onto the registration and
    /// deletes the unclaimed shell.</summary>
    [HttpPost("link")]
    [RequirePermission(Permissions.Members.Manage)]
    public async Task<ActionResult<LinkLegacyRecordResponse>> Link(LinkLegacyRecordRequest request, CancellationToken cancellationToken)
    {
        var lowerNo = request.LegacyMembershipNo.Trim().ToLowerInvariant();
        var legacy = await db.Members.Include(m => m.User)
            .FirstOrDefaultAsync(m => m.MembershipNo != null && m.MembershipNo.ToLower() == lowerNo && m.User.IsLegacyImport, cancellationToken);
        if (legacy is null)
        {
            return NotFound(new { message = "No imported legacy record has that Membership No.", code = "LEGACY_NOT_FOUND" });
        }

        if (legacy.User.LegacyClaimedAt is not null)
        {
            return Conflict(new { message = "That legacy record has already been activated, so it can't be merged.", code = "LEGACY_ALREADY_CLAIMED" });
        }

        if (legacy.Status == MembershipStatus.Deactivated)
        {
            return BadRequest(new { message = "That legacy record is deactivated (deceased).", code = "LEGACY_DEACTIVATED" });
        }

        if (await db.Payments.AnyAsync(p => p.MemberId == legacy.Id, cancellationToken)
            || await db.PrcVerificationHistories.AnyAsync(h => h.MemberId == legacy.Id, cancellationToken))
        {
            return Conflict(new { message = "That legacy record has payment or verification history. Ask the developer to merge it.", code = "LEGACY_HAS_HISTORY" });
        }

        var target = await db.Members.Include(m => m.User).FirstOrDefaultAsync(m => m.Id == request.TargetMemberId, cancellationToken);
        if (target is null)
        {
            return NotFound(new { message = "Member not found.", code = "TARGET_NOT_FOUND" });
        }

        if (target.Id == legacy.Id || target.User.IsLegacyImport)
        {
            return BadRequest(new { message = "Open the member's own (newly registered) record to link it.", code = "TARGET_IS_LEGACY" });
        }

        var previousTargetNo = target.MembershipNo;
        if (previousTargetNo is not null && !request.ReplaceMembershipNo)
        {
            return Conflict(new { message = $"This member already has Membership No. {previousTargetNo}. Confirm to replace it with {legacy.MembershipNo}.", code = "TARGET_HAS_MEMBERSHIP_NO" });
        }

        var context = (DbContext)db;
        await using var tx = context.Database.IsRelational() ? await context.Database.BeginTransactionAsync(cancellationToken) : null;

        var membershipNo = legacy.MembershipNo!;
        var legacyUser = legacy.User;

        // Free the unique PE number before giving it to the target.
        legacy.MembershipNo = null;
        await db.SaveChangesAsync(cancellationToken);

        target.MembershipNo = membershipNo;
        target.LegacyFullName = legacy.LegacyFullName;
        target.LegacyMemberClass = legacy.LegacyMemberClass;
        target.LegacyNotes = legacy.LegacyNotes;
        target.LegacyContactAttempts += legacy.LegacyContactAttempts;
        if (legacy.LegacyLastContactAt is not null && (target.LegacyLastContactAt is null || legacy.LegacyLastContactAt > target.LegacyLastContactAt))
        {
            target.LegacyLastContactAt = legacy.LegacyLastContactAt;
            target.LegacyLastContactOutcome = legacy.LegacyLastContactOutcome;
        }

        target.User.IsLegacyImport = true;
        target.User.LegacyImportBatch = legacyUser.LegacyImportBatch;
        target.User.LegacyClaimedAt = DateTimeOffset.UtcNow;

        await db.LegacyFollowUps.Where(f => f.MemberId == legacy.Id).ForEachAsync(f => f.MemberId = target.Id, cancellationToken);
        await db.MemberUploads.Where(u => u.MemberId == legacy.Id).ForEachAsync(u => u.MemberId = target.Id, cancellationToken);
        db.LegacyClaimSends.RemoveRange(db.LegacyClaimSends.Where(s => s.MemberId == legacy.Id));
        db.Members.Remove(legacy);
        await db.SaveChangesAsync(cancellationToken);

        var deleted = await userManager.DeleteAsync(legacyUser);
        if (!deleted.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(deleted.Errors.ToDictionary(e => e.Code, e => new[] { e.Description })));
        }

        if (tx is not null)
        {
            await tx.CommitAsync(cancellationToken);
        }

        await auditLog.RecordAsync("legacy.linked", CallerId, actorIp: null, "Member", target.Id,
            JsonSerializer.Serialize(new { membershipNo, previousMembershipNo = previousTargetNo, removedLegacyMemberId = legacy.Id, removedLegacyUserId = legacyUser.Id }),
            cancellationToken);
        return Ok(new LinkLegacyRecordResponse(target.Id, membershipNo));
    }
```

Check before implementing: `MemberUpload.MemberId` and `Payment.MemberId` / `PrcVerificationHistory.MemberId` are the actual property names (open the entities). If `Payment` links to members differently (e.g. `MemberId` nullable or via `UserId`), adjust the `AnyAsync` to match. `(DbContext)db` works because `ApplicationDbContext` implements `IApplicationDbContext`; this is the same `IsRelational()` guard `LegacyImportService` uses.

- [ ] **Step 4: Run the tests**

Run: build, then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter LegacyLinkTests`
Expected: 3 passed.

- [ ] **Step 5: Commit**

```bash
git add src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyLinkTests.cs
git commit -m "feat(legacy-records): link a new registration to its unclaimed legacy record"
```

---

### Task 8: Temporary passwords expire; staff can issue a new one

**Files:**
- Modify: `src/PSMPE.Portal.WebAPI/Controllers/LegacyMembersController.cs` (AssistedActivation + new endpoint)
- Modify: `src/PSMPE.Portal.WebAPI/Controllers/AuthController.cs` (Login)
- Modify: `src/PSMPE.Portal.WebAPI/Controllers/AccountController.cs` (ChangeMyPassword)
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/TemporaryPasswordTests.cs`

- [ ] **Step 1: Write the failing tests** — create `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/TemporaryPasswordTests.cs`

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

public class TemporaryPasswordTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly HttpClient _client;

    public TemporaryPasswordTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<string> AdminTokenAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return (await _client.CreatePrivilegedUserAsync(users, RoleNames.Admin)).Token;
    }

    private async Task<(Guid UserId, Guid MemberId, string Email, string Password)> ActivateAsync(string token)
    {
        var (user, member) = await LegacyMemberTestData.CreateUnclaimedAsync(_factory.Services);
        var email = $"{Guid.NewGuid():N}@example.com";
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/legacy-members/{member.Id}/assisted-activation").WithBearer(token);
        request.Content = JsonContent.Create(new AssistedActivationRequest(email, "Phone"));
        var result = await (await _client.SendAsync(request)).Content.ReadFromJsonAsync<AssistedActivationResponse>();
        return (user.Id, member.Id, email, result!.TemporaryPassword);
    }

    private async Task SetExpiryAsync(Guid userId, DateTimeOffset at)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByIdAsync(userId.ToString()))!;
        user.TemporaryPasswordExpiresAt = at;
        await users.UpdateAsync(user);
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string password) =>
        _client.PostAsJsonFromNewClientIpAsync("/api/auth/login", new LoginRequest(email, password));

    [Fact]
    public async Task AssistedActivation_SetsASevenDayExpiry()
    {
        var token = await AdminTokenAsync();
        var (userId, _, _, _) = await ActivateAsync(token);

        using var scope = _factory.Services.CreateScope();
        var user = (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(userId.ToString()))!;
        Assert.NotNull(user.TemporaryPasswordExpiresAt);
        Assert.InRange(user.TemporaryPasswordExpiresAt!.Value - DateTimeOffset.UtcNow, TimeSpan.FromDays(6.9), TimeSpan.FromDays(7.1));
    }

    [Fact]
    public async Task Login_WithAnExpiredTemporaryPassword_IsRefused()
    {
        var token = await AdminTokenAsync();
        var (userId, _, email, password) = await ActivateAsync(token);
        await SetExpiryAsync(userId, DateTimeOffset.UtcNow.AddMinutes(-1));

        var response = await LoginAsync(email, password);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("TEMP_PASSWORD_EXPIRED", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Login_WithAValidTemporaryPassword_Works()
    {
        var token = await AdminTokenAsync();
        var (_, _, email, password) = await ActivateAsync(token);

        var response = await LoginAsync(email, password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task NewTemporaryPassword_ReplacesTheOldOne_AndResetsTheExpiry()
    {
        var token = await AdminTokenAsync();
        var (userId, memberId, email, oldPassword) = await ActivateAsync(token);
        await SetExpiryAsync(userId, DateTimeOffset.UtcNow.AddMinutes(-1));

        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/admin/legacy-members/{memberId}/temporary-password").WithBearer(token);
        var issued = await (await _client.SendAsync(request)).Content.ReadFromJsonAsync<AssistedActivationResponse>();

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(email, oldPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, issued!.TemporaryPassword)).StatusCode);
    }

    [Fact]
    public async Task NewTemporaryPassword_IsRefusedOnceTheMemberHasChangedTheirPassword()
    {
        var token = await AdminTokenAsync();
        var (userId, memberId, _, _) = await ActivateAsync(token);
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByIdAsync(userId.ToString()))!;
            user.MustChangePassword = false;
            user.TemporaryPasswordExpiresAt = null;
            await users.UpdateAsync(user);
        }

        var response = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/admin/legacy-members/{memberId}/temporary-password").WithBearer(token));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
```

Check `AuthTestHelpers.PostAsJsonFromNewClientIpAsync`'s exact signature and `LoginRequest`'s constructor in `AuthDtos.cs` before running; adjust the `LoginAsync` helper to match (the existing `AuthControllerTests` show the usage).

- [ ] **Step 2: Run to confirm failure**

Run: build, then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter TemporaryPasswordTests`
Expected: FAIL — no expiry set, expired password still signs in, `/temporary-password` 405.

- [ ] **Step 3: Set the expiry on assisted activation.** In `LegacyMembersController.AssistedActivation`, next to `user.MustChangePassword = true;` add:

```csharp
        user.TemporaryPasswordExpiresAt = now + LegacyAccount.TemporaryPasswordLifetime;
```

- [ ] **Step 4: New endpoint** — in `LegacyMembersController`:

```csharp
    /// <summary>For an assisted-activation member who hasn't changed their temporary password yet
    /// (typically because it expired): replaces it with a new 7-day one.</summary>
    [HttpPost("{memberId:guid}/temporary-password")]
    [RequirePermission(Permissions.Members.Manage)]
    public async Task<ActionResult<AssistedActivationResponse>> IssueTemporaryPassword(Guid memberId, CancellationToken cancellationToken)
    {
        var member = await db.Members.AsNoTracking().FirstOrDefaultAsync(m => m.Id == memberId, cancellationToken);
        var user = member is null ? null : await userManager.FindByIdAsync(member.UserId.ToString());
        if (member is null || user is null || !user.IsLegacyImport)
        {
            return NotFound();
        }

        if (user.LegacyClaimedAt is null || !user.MustChangePassword)
        {
            return Conflict(new { message = "Only a member still on a temporary password can be given a new one. Others use Forgot password.", code = "NOT_ON_TEMPORARY_PASSWORD" });
        }

        var temporaryPassword = TemporaryPasswordGenerator.Generate();
        var removed = await userManager.RemovePasswordAsync(user);
        if (!removed.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(removed.Errors.ToDictionary(e => e.Code, e => new[] { e.Description })));
        }

        user.TemporaryPasswordExpiresAt = DateTimeOffset.UtcNow + LegacyAccount.TemporaryPasswordLifetime;
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        var added = await userManager.AddPasswordAsync(user, temporaryPassword);
        if (!added.Succeeded)
        {
            return ValidationProblem(new ValidationProblemDetails(added.Errors.ToDictionary(e => e.Code, e => new[] { e.Description })));
        }

        await auditLog.RecordAsync("legacy.temporary_password_reissued", CallerId, actorIp: null, "Member", member.Id, null, cancellationToken);
        return Ok(new AssistedActivationResponse(user.Email!, temporaryPassword));
    }
```

- [ ] **Step 5: Refuse expired temporary passwords at sign-in.** In `AuthController.Login`, directly after `await userManager.ResetAccessFailedCountAsync(user);` add:

```csharp
        if (user.MustChangePassword && user.TemporaryPasswordExpiresAt is { } tempExpiry && tempExpiry < DateTimeOffset.UtcNow)
        {
            return StatusCode(403, new
            {
                message = "Your temporary password has expired. Please contact PSMPE staff for a new one.",
                code = "TEMP_PASSWORD_EXPIRED",
            });
        }
```

(After the password check on purpose: only someone holding the right temporary password learns that it expired.)

- [ ] **Step 6: Clear the expiry on password change.** In `AccountController.ChangeMyPassword`, change the existing block to:

```csharp
        if (user.MustChangePassword || user.TemporaryPasswordExpiresAt is not null)
        {
            user.MustChangePassword = false;
            user.TemporaryPasswordExpiresAt = null;
            await userManager.UpdateAsync(user);
        }
```

Also check `LegacyClaimController.Complete` and the reset-password endpoint in `AuthController`: if either sets a new password for a user who might still have `MustChangePassword` (a staff-activated member who later uses Forgot password), clear both fields there too, in the same update that already happens. If those endpoints don't touch `MustChangePassword` today, leave them alone and note it in the report.

- [ ] **Step 7: Run the tests**

Run: build, then `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --no-build --filter "TemporaryPasswordTests|LegacyMembersControllerTests|AuthControllerTests|AccountControllerTests"`
Expected: all pass.

- [ ] **Step 8: Run all three test projects**

Expected: all passing (Application 354; Infrastructure 24; WebAPI = 435 + the new tests).

- [ ] **Step 9: Commit**

```bash
git add src/PSMPE.Portal.WebAPI/Controllers tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/TemporaryPasswordTests.cs
git commit -m "feat(legacy-records): temporary passwords expire after 7 days; staff can issue a new one"
```

---

## Part C — Frontend

### Task 9: Types and API client

**Files:**
- Modify: `apps/web/src/core/types/legacy.ts`
- Modify: `apps/web/src/core/api/endpoints/legacyMembersApi.ts`

- [ ] **Step 1: Types.** In `core/types/legacy.ts`, replace the `LegacyAccount` interface with:

```ts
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
  membershipNo: string | null
  mustChangePassword: boolean
  temporaryPasswordExpiresAt: string | null
  validatedAt: string | null
  validatedByName: string | null
  hasChapter: boolean
  prcValidUntil: string | null
  renewalDueDate: string | null
}
```

and append:

```ts
/** Must match LegacyQueue on the server. */
export type LegacyQueue =
  | 'ReadyToContact'
  | 'NoEmail'
  | 'ContactedWaiting'
  | 'Unreachable'
  | 'ClaimedCheckValidity'
  | 'Validated'
  | 'Deceased'

export const LegacyQueues: { value: LegacyQueue; label: string; bulkSendable: boolean }[] = [
  { value: 'ReadyToContact', label: 'Ready to contact', bulkSendable: true },
  { value: 'NoEmail', label: 'No email', bulkSendable: false },
  { value: 'ContactedWaiting', label: 'Contacted, waiting', bulkSendable: true },
  { value: 'Unreachable', label: 'Unreachable', bulkSendable: false },
  { value: 'ClaimedCheckValidity', label: 'Claimed: check validity', bulkSendable: false },
  { value: 'Validated', label: 'Validated', bulkSendable: false },
  { value: 'Deceased', label: 'Deceased', bulkSendable: false },
]

export interface LegacyRecordRow {
  memberId: string
  membershipNo: string | null
  name: string
  legacyFullName: string | null
  email: string | null
  mobileNumber: string | null
  chapterName: string | null
  status: string
  claimedAt: string | null
  contactAttempts: number
  lastContactAt: string | null
  lastContactOutcome: string | null
  claimLinkQueued: boolean
  noResponseToEmail: boolean
  validatedAt: string | null
}

export interface LegacyRecordsSummary {
  queueCounts: Record<LegacyQueue, number>
  openCount: number
  claimLinksQueued: number
  claimLinksSentLast24h: number
  dailyLimit: number
}

/** Must match LegacyFollowUpChannel / LegacyFollowUpOutcome on the server. */
export const FollowUpChannels = [
  { value: 'Phone', label: 'Phone call' },
  { value: 'Sms', label: 'SMS' },
  { value: 'Email', label: 'Email' },
  { value: 'Chapter', label: 'Through the chapter' },
  { value: 'WalkIn', label: 'Walk-in' },
] as const

export const FollowUpOutcomes = [
  { value: 'NoAnswer', label: 'No answer' },
  { value: 'WrongNumber', label: 'Wrong number' },
  { value: 'WillSelfClaim', label: 'Will activate it themselves' },
  { value: 'ClaimLinkSent', label: 'Activation link sent' },
  { value: 'ReportedDeceased', label: 'Reported deceased' },
  { value: 'Declined', label: 'Declined' },
  { value: 'Bounced', label: 'Email bounced' },
  { value: 'ActivatedWithAssistance', label: 'Activated with assistance' },
] as const

export type FollowUpChannel = (typeof FollowUpChannels)[number]['value']
export type FollowUpOutcome = (typeof FollowUpOutcomes)[number]['value']

export const outcomeLabel = (value: string | null) =>
  FollowUpOutcomes.find((o) => o.value === value)?.label ?? value ?? ''
export const channelLabel = (value: string) => FollowUpChannels.find((c) => c.value === value)?.label ?? value

export interface LegacyFollowUp {
  id: string
  at: string
  byName: string | null
  channel: string
  outcome: string
  note: string | null
}

export interface LegacyValidationRequest {
  identityCheck: string
  prcValidUntil: string | null
  standing: 'Active' | 'NeedsRenewal'
  activeUntil: string | null
  detailsReviewed: boolean
}
```

- [ ] **Step 2: API client.** Replace `core/api/endpoints/legacyMembersApi.ts` with:

```ts
import { apiClient } from '../apiClient'
import type { PagedResult } from './adminApi'
import type {
  AssistedActivationResponse,
  FollowUpChannel,
  FollowUpOutcome,
  LegacyAccount,
  LegacyFollowUp,
  LegacyQueue,
  LegacyRecordRow,
  LegacyRecordsSummary,
  LegacyValidationRequest,
  SendLegacyClaimLinkResponse,
} from '../../types/legacy'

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

  issueTemporaryPassword: (memberId: string) =>
    apiClient
      .post<AssistedActivationResponse>(`/api/admin/legacy-members/${memberId}/temporary-password`)
      .then((res) => res.data),

  list: (params: { queue?: LegacyQueue; search?: string; page: number; pageSize: number }) =>
    apiClient.get<PagedResult<LegacyRecordRow>>('/api/admin/legacy-members', { params }).then((res) => res.data),

  summary: () => apiClient.get<LegacyRecordsSummary>('/api/admin/legacy-members/summary').then((res) => res.data),

  queueClaimLinks: (body: { memberIds?: string[]; queue?: LegacyQueue }) =>
    apiClient
      .post<{ queued: number; skipped: number }>('/api/admin/legacy-members/claim-links/queue', {
        memberIds: body.memberIds ?? null,
        queue: body.queue ?? null,
      })
      .then((res) => res.data),

  getFollowUps: (memberId: string) =>
    apiClient.get<LegacyFollowUp[]>(`/api/admin/legacy-members/${memberId}/follow-ups`).then((res) => res.data),

  addFollowUp: (memberId: string, channel: FollowUpChannel, outcome: FollowUpOutcome, note: string) =>
    apiClient.post(`/api/admin/legacy-members/${memberId}/follow-ups`, { channel, outcome, note: note || null }),

  validate: (memberId: string, body: LegacyValidationRequest) =>
    apiClient.post(`/api/admin/legacy-members/${memberId}/validation`, body),

  link: (targetMemberId: string, legacyMembershipNo: string, replaceMembershipNo: boolean) =>
    apiClient
      .post<{ memberId: string; membershipNo: string }>('/api/admin/legacy-members/link', {
        targetMemberId,
        legacyMembershipNo,
        replaceMembershipNo,
      })
      .then((res) => res.data),
}
```

The server binds enums from JSON by name only if `JsonStringEnumConverter` is registered. Check `Program.cs` (`AddJsonOptions`). If it is **not** registered, the follow-up request's `channel`/`outcome` and the queue request's `queue` would fail to bind from strings: in that case add `[JsonConverter(typeof(JsonStringEnumConverter))]` to the three enums in `LegacyFollowUpEnums.cs` and to `LegacyQueue`, and re-run Tasks 3–5's tests (they send enums through `JsonContent.Create`, which would then serialise names too).

- [ ] **Step 3: Check**

Run: `cd apps/web && npm run build && npm run lint`
Expected: both succeed.

- [ ] **Step 4: Commit**

```bash
git add apps/web/src/core/types/legacy.ts apps/web/src/core/api/endpoints/legacyMembersApi.ts
git commit -m "feat(legacy-records): frontend types and API client"
```

---

### Task 10: Legacy Records tab on the Members page

**Files:**
- Create: `apps/web/src/integrations/template/pages/legacyQueueGuides.ts`
- Create: `apps/web/src/integrations/template/pages/LegacyRecordsTab.tsx`
- Modify: `apps/web/src/integrations/template/index.ts`
- Modify: `apps/web/src/core/pages/MembersPage.tsx`

- [ ] **Step 1: Queue help copy** — create `integrations/template/pages/legacyQueueGuides.ts`

```ts
import type { LegacyQueue } from '../../../core/types/legacy'

/** "How to work this queue" (spec §8). Keep in step with docs/legacy-members-admin-guide.md. */
export const LegacyQueueGuides: Record<LegacyQueue, { summary: string; steps: string[] }> = {
  ReadyToContact: {
    summary: 'Imported members with an email on file whom nobody has contacted yet.',
    steps: [
      'Tick members (or use "Send to all in this queue") to queue activation emails. They go out in batches, up to the daily limit shown above.',
      'For members you know personally, a phone call first works better: open the record and use "Log follow-up".',
      'Once emailed, a member moves to "Contacted, waiting".',
    ],
  },
  NoEmail: {
    summary: 'Imported members with no email in the old directory.',
    steps: [
      'Call or SMS the member (mobile is in the list). Ask for an email they can open.',
      'Open the record: enter their email and press "Send link", or use "Activate for the member" if they need help.',
      'No mobile either? Ask their chapter and log it with channel "Through the chapter".',
    ],
  },
  ContactedWaiting: {
    summary: 'Contacted at least once but not activated yet.',
    steps: [
      '"No response to email" means the link went out 14+ days ago: phone them instead.',
      'Log every call or SMS with "Log follow-up" so the next person knows what happened.',
      'You can re-send links in bulk from here; members whose link is still queued are skipped.',
    ],
  },
  Unreachable: {
    summary: 'Three failed attempts in a row, or the member declined, or was reported deceased.',
    steps: [
      'Ask the member\'s chapter for a current number, then log what you learn.',
      'If a death is confirmed, edit the member and set the status to Deactivated. They move to "Deceased".',
      'If they declined, leave the record as it is; it stays here for reference.',
    ],
  },
  ClaimedCheckValidity: {
    summary: 'Members who activated their account. Check their membership is still valid.',
    steps: [
      'Open the record and complete "Validity check" with the member (phone or in person).',
      'Confirm their RMP license valid-until date. A lapsed license cannot be set Active.',
      'Choose "Active until…" only if dues are known to be paid; otherwise "Expired – needs renewal" and they pay through the portal.',
    ],
  },
  Validated: {
    summary: 'Validity check done. Nothing more to do.',
    steps: ['These records now behave like any other member.'],
  },
  Deceased: {
    summary: 'Records set to Deactivated. They are never emailed and cannot be activated.',
    steps: ['No action needed.'],
  },
}
```

- [ ] **Step 2: The tab** — create `integrations/template/pages/LegacyRecordsTab.tsx`

```tsx
import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { legacyMembersApi } from '../../../core/api/endpoints/legacyMembersApi'
import { SEARCH_DEBOUNCE_MS } from '../../../core/constants/searchDebounce'
import { LegacyQueues, outcomeLabel, type LegacyQueue, type LegacyRecordRow, type LegacyRecordsSummary } from '../../../core/types/legacy'
import { describeError } from '../../../core/utils/apiError'
import { ConfirmationModal } from '../components/shared/ConfirmationModal'
import { LegacyQueueGuides } from './legacyQueueGuides'

const PAGE_SIZE = 25

interface Props {
  canManage: boolean
  /** Called after anything that changes counts, so the Members tab badge refreshes. */
  onChanged?: () => void
}

/** Members → Legacy Records: queues of imported directory members (spec §8–9). */
export function LegacyRecordsTab({ canManage, onChanged }: Props) {
  const [queue, setQueue] = useState<LegacyQueue>('ReadyToContact')
  const [summary, setSummary] = useState<LegacyRecordsSummary | null>(null)
  const [rows, setRows] = useState<LegacyRecordRow[]>([])
  const [total, setTotal] = useState(0)
  const [page, setPage] = useState(1)
  const [searchInput, setSearchInput] = useState('')
  const [search, setSearch] = useState('')
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [message, setMessage] = useState<string | null>(null)
  const [confirmAll, setConfirmAll] = useState(false)
  const [busy, setBusy] = useState(false)

  const queueInfo = LegacyQueues.find((q) => q.value === queue)!
  const canBulkSend = canManage && queueInfo.bulkSendable
  const guide = LegacyQueueGuides[queue]
  const totalPages = Math.max(1, Math.ceil(total / PAGE_SIZE))

  useEffect(() => {
    const timer = setTimeout(() => {
      setSearch(searchInput)
      setPage(1)
    }, SEARCH_DEBOUNCE_MS)
    return () => clearTimeout(timer)
  }, [searchInput])

  const loadSummary = useCallback(() => {
    legacyMembersApi.summary().then(setSummary).catch(() => {})
  }, [])

  useEffect(loadSummary, [loadSummary])

  useEffect(() => {
    let cancelled = false
    setLoading(true)
    setError(null)
    legacyMembersApi
      .list({ queue, search: search || undefined, page, pageSize: PAGE_SIZE })
      .then((result) => {
        if (cancelled) return
        setRows(result.items)
        setTotal(result.totalCount)
      })
      .catch((err) => {
        if (!cancelled) setError(describeError(err, 'Could not load this list. Please try again.'))
      })
      .finally(() => {
        if (!cancelled) setLoading(false)
      })
    return () => {
      cancelled = true
    }
  }, [queue, search, page])

  const changeQueue = (value: LegacyQueue) => {
    if (value === queue) return
    setQueue(value)
    setPage(1)
    setSelected(new Set())
    setMessage(null)
  }

  const toggle = (id: string) =>
    setSelected((current) => {
      const next = new Set(current)
      if (next.has(id)) next.delete(id)
      else next.add(id)
      return next
    })

  const selectableOnPage = rows.filter((r) => r.email && !r.claimLinkQueued)
  const allOnPageSelected = selectableOnPage.length > 0 && selectableOnPage.every((r) => selected.has(r.memberId))
  const togglePage = () =>
    setSelected((current) => {
      const next = new Set(current)
      selectableOnPage.forEach((r) => (allOnPageSelected ? next.delete(r.memberId) : next.add(r.memberId)))
      return next
    })

  const queueLinks = async (body: { memberIds?: string[]; queue?: LegacyQueue }) => {
    setBusy(true)
    setMessage(null)
    try {
      const result = await legacyMembersApi.queueClaimLinks(body)
      setMessage(
        `${result.queued} activation email${result.queued === 1 ? '' : 's'} queued.` +
          (result.skipped > 0 ? ` ${result.skipped} skipped (no email, already queued, activated or deactivated).` : ''),
      )
      setSelected(new Set())
      loadSummary()
      onChanged?.()
      // Refresh the rows so "Queued" labels appear.
      const refreshed = await legacyMembersApi.list({ queue, search: search || undefined, page, pageSize: PAGE_SIZE })
      setRows(refreshed.items)
      setTotal(refreshed.totalCount)
    } catch (err) {
      setMessage(describeError(err, 'Could not queue the emails. Please try again.'))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="card">
      {/* Queue pills */}
      <div className="card-header flex flex-wrap items-center gap-2">
        {LegacyQueues.map((q) => {
          const isActive = q.value === queue
          const count = summary?.queueCounts[q.value]
          return (
            <button
              key={q.value}
              type="button"
              onClick={() => changeQueue(q.value)}
              aria-pressed={isActive}
              className={`btn btn-sm inline-flex items-center gap-2 ${
                isActive ? 'bg-primary text-white' : 'border border-default-200 text-default-700'
              }`}
            >
              {q.label}
              {count !== undefined && (
                <span className={`min-w-5 px-1.5 rounded-full text-xs font-semibold ${isActive ? 'bg-white/20' : 'bg-primary/10 text-primary'}`}>
                  {count}
                </span>
              )}
            </button>
          )
        })}
      </div>

      {/* How to work this queue */}
      <div className="card-header border-t border-default-200">
        <div className="rounded border border-info/30 bg-info/5 p-3 text-sm w-full">
          <p className="font-semibold mb-1">How to work this queue</p>
          <p className="text-default-600 mb-2">{guide.summary}</p>
          <ol className="list-decimal ms-5 space-y-1 text-default-700">
            {guide.steps.map((step) => (
              <li key={step}>{step}</li>
            ))}
          </ol>
        </div>
      </div>

      {/* Search + bulk send */}
      <div className="card-header flex flex-wrap items-center gap-3 border-t border-default-200">
        <input
          type="text"
          className="form-input max-w-xs"
          placeholder="Search name, PE no., email or mobile…"
          value={searchInput}
          onChange={(e) => setSearchInput(e.target.value)}
        />
        {canBulkSend && (
          <>
            <button
              type="button"
              className="btn btn-sm bg-primary text-white disabled:opacity-50"
              disabled={busy || selected.size === 0}
              onClick={() => queueLinks({ memberIds: [...selected] })}
            >
              Send activation email to selected ({selected.size})
            </button>
            <button
              type="button"
              className="btn btn-sm border border-default-200 disabled:opacity-50"
              disabled={busy || total === 0}
              onClick={() => setConfirmAll(true)}
            >
              Send to all in this queue
            </button>
          </>
        )}
        {summary && (
          <span className="text-xs text-default-500 ms-auto">
            Emails queued: {summary.claimLinksQueued} · sent in the last 24 h: {summary.claimLinksSentLast24h} of {summary.dailyLimit}
          </span>
        )}
      </div>

      {message && <p role="status" className="px-5 py-2 text-sm text-default-700">{message}</p>}
      {error && <p className="px-5 py-2 text-sm text-danger">{error}</p>}

      <div className="overflow-x-auto">
        <table className="min-w-full divide-y divide-default-200">
          <thead className="bg-default-150">
            <tr className="text-sm text-default-700 whitespace-nowrap text-start">
              {canBulkSend && (
                <th className="px-3.5 py-3 w-8">
                  <input type="checkbox" aria-label="Select all on this page" checked={allOnPageSelected} onChange={togglePage} />
                </th>
              )}
              <th className="px-3.5 py-3 text-start">Name</th>
              <th className="px-3.5 py-3 text-start">PE No.</th>
              <th className="px-3.5 py-3 text-start">Email / mobile</th>
              <th className="px-3.5 py-3 text-start">Chapter</th>
              <th className="px-3.5 py-3 text-start">Last contact</th>
              <th className="px-3.5 py-3 text-start"></th>
            </tr>
          </thead>
          <tbody className="divide-y divide-default-200 text-sm">
            {loading ? (
              <tr>
                <td colSpan={7} className="py-6 text-center text-default-500">Loading…</td>
              </tr>
            ) : rows.length === 0 ? (
              <tr>
                <td colSpan={7} className="py-6 text-center text-default-500">Nothing in this queue.</td>
              </tr>
            ) : (
              rows.map((row) => (
                <tr key={row.memberId}>
                  {canBulkSend && (
                    <td className="px-3.5 py-2.5">
                      <input
                        type="checkbox"
                        aria-label={`Select ${row.name}`}
                        disabled={!row.email || row.claimLinkQueued}
                        checked={selected.has(row.memberId)}
                        onChange={() => toggle(row.memberId)}
                      />
                    </td>
                  )}
                  <td className="px-3.5 py-2.5">
                    <div className="font-medium text-default-800">{row.name}</div>
                    {row.legacyFullName && <div className="text-xs text-default-500">As listed: {row.legacyFullName}</div>}
                  </td>
                  <td className="px-3.5 py-2.5 whitespace-nowrap">{row.membershipNo}</td>
                  <td className="px-3.5 py-2.5">
                    <div>{row.email ?? <em className="text-default-500">No email</em>}</div>
                    {row.mobileNumber && <div className="text-xs text-default-500">{row.mobileNumber}</div>}
                  </td>
                  <td className="px-3.5 py-2.5">{row.chapterName ?? '—'}</td>
                  <td className="px-3.5 py-2.5">
                    {row.lastContactAt ? (
                      <>
                        <div>{outcomeLabel(row.lastContactOutcome)}</div>
                        <div className="text-xs text-default-500">
                          {new Date(row.lastContactAt).toLocaleDateString()} · {row.contactAttempts} attempt{row.contactAttempts === 1 ? '' : 's'}
                        </div>
                      </>
                    ) : (
                      <span className="text-default-500">Never</span>
                    )}
                    <div className="flex gap-1 mt-1">
                      {row.claimLinkQueued && <span className="px-1.5 rounded text-[11px] bg-info/10 text-info">Email queued</span>}
                      {row.noResponseToEmail && <span className="px-1.5 rounded text-[11px] bg-warning/10 text-warning">No response to email</span>}
                    </div>
                  </td>
                  <td className="px-3.5 py-2.5 text-end">
                    <Link to={`/members/${row.memberId}`} className="btn btn-sm border border-default-200">Open</Link>
                  </td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>

      <div className="card-footer flex items-center justify-between">
        <span className="text-sm text-default-500">Page {page} of {totalPages} ({total} total)</span>
        <div className="flex items-center gap-1.5">
          <button type="button" className="btn btn-sm border border-default-200 disabled:opacity-50" disabled={page <= 1} onClick={() => setPage(page - 1)}>Previous</button>
          <button type="button" className="btn btn-sm border border-default-200 disabled:opacity-50" disabled={page >= totalPages} onClick={() => setPage(page + 1)}>Next</button>
        </div>
      </div>

      <ConfirmationModal
        isOpen={confirmAll}
        title={`Queue activation emails for everyone in "${queueInfo.label}"?`}
        message={`Up to ${total} members. Emails go out in batches of at most ${summary?.dailyLimit ?? 150} per 24 hours; members without an email, already queued, activated or deactivated are skipped.`}
        confirmLabel="Queue emails"
        onConfirm={() => {
          setConfirmAll(false)
          queueLinks({ queue })
        }}
        onCancel={() => setConfirmAll(false)}
      />
    </div>
  )
}
```

Before writing, open `components/shared/ConfirmationModal.tsx` and match its real prop names (`isOpen`, `title`, `message`, `confirmLabel`, `confirmVariant`, `onConfirm`, `onCancel` are what `MembersTable` uses; if `onCancel` is named differently, use that). Check `core/constants/searchDebounce` and `core/utils/apiError` export names against `MembersPage.tsx`'s imports.

- [ ] **Step 3: Export** — in `integrations/template/index.ts`, next to the `LegacyAccountPanel` export:

```ts
export { LegacyRecordsTab } from './pages/LegacyRecordsTab'
```

- [ ] **Step 4: Fifth tab on `MembersPage.tsx`.**

1. Import: add `LegacyRecordsTab` to the `'../../integrations/template'` import list, and `import { legacyMembersApi } from '../api/endpoints/legacyMembersApi'`.
2. Widen the tab key: `type TabKey = MembersView | 'payments' | 'legacy'`.
3. Add to `TABS` after Payments:
   ```ts
     { key: 'legacy', queueParam: 'legacy', label: 'Legacy Records', filter: {} },
   ```
4. Add to `DEFAULT_SORT`:
   ```ts
     // Unused - the Legacy Records tab sorts server-side.
     legacy: { sortBy: 'lastName', sortDir: 'asc' },
   ```
5. Add `const isLegacy = tabKey === 'legacy'` under `isPayments`.
6. In `fetchList`, at the very top: `if (isLegacy) return` (the tab loads its own data). Add `isLegacy` is derived from `queueParam`, already a dependency.
7. Counts: change the `counts` state to `{ pendingApproval: 0, pendingRmp: 0, payments: 0, legacy: 0 }` and in `fetchCounts` fetch the legacy summary separately so a failure there never hides the other badges:
   ```ts
    const legacySummary = await legacyMembersApi.summary().catch(() => null)
    setCounts({
      pendingApproval: approval.totalCount,
      pendingRmp: rmp.totalCount,
      payments: pendingPayments.totalCount,
      legacy: legacySummary?.openCount ?? 0,
    })
   ```
8. `countFor`: add `: key === 'legacy' ? counts.legacy` before the final `: null`.
9. Render: change the `loading ? … : isPayments ? … : <MembersTable…/>` chain so the legacy tab is checked **first** (it has its own loading state):
   ```tsx
        {isLegacy ? (
          <LegacyRecordsTab canManage={canManageMembers} onChanged={() => fetchCounts().catch(() => {})} />
        ) : loading ? (
   ```
   and close the extra branch accordingly.
10. The page-level `loading` effect still runs for the legacy tab; because `fetchList` returns immediately, it just flips `loading` off — harmless.
11. `<MembersTable view={tabKey} …>` now receives a `TabKey` that includes `'legacy'`. If TypeScript complains, pass `view={tabKey as MembersView}` — that branch is only reached for the three member views.

- [ ] **Step 5: Check**

Run: `cd apps/web && npm run build && npm run lint`
Expected: both succeed.

- [ ] **Step 6: Commit**

```bash
git add apps/web/src/integrations/template apps/web/src/core/pages/MembersPage.tsx
git commit -m "feat(legacy-records): Legacy Records tab with queues, help and bulk activation emails"
```

---

### Task 11: Member page — follow-ups, validity check, new temporary password, link to legacy record

**Files:**
- Create: `apps/web/src/integrations/template/pages/LegacyFollowUpSection.tsx`
- Create: `apps/web/src/integrations/template/pages/LegacyValiditySection.tsx`
- Create: `apps/web/src/integrations/template/pages/LinkLegacyRecordPanel.tsx`
- Modify: `apps/web/src/integrations/template/pages/LegacyAccountPanel.tsx`

- [ ] **Step 1: Follow-up section** — create `integrations/template/pages/LegacyFollowUpSection.tsx`

```tsx
import { useCallback, useEffect, useState } from 'react'
import { legacyMembersApi } from '../../../core/api/endpoints/legacyMembersApi'
import {
  FollowUpChannels,
  FollowUpOutcomes,
  channelLabel,
  outcomeLabel,
  type FollowUpChannel,
  type FollowUpOutcome,
  type LegacyFollowUp,
} from '../../../core/types/legacy'
import { describeError } from '../../../core/utils/apiError'

interface Props {
  memberId: string
  canManage: boolean
  /** Bumped by the parent after actions that add follow-ups automatically (links, activation). */
  refreshKey: number
}

/** Contact history for a legacy member, newest first, with a form to log a new attempt. */
export function LegacyFollowUpSection({ memberId, canManage, refreshKey }: Props) {
  const [items, setItems] = useState<LegacyFollowUp[]>([])
  const [channel, setChannel] = useState<FollowUpChannel>('Phone')
  const [outcome, setOutcome] = useState<FollowUpOutcome | ''>('')
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)

  const load = useCallback(() => {
    legacyMembersApi.getFollowUps(memberId).then(setItems).catch(() => {})
  }, [memberId])

  useEffect(load, [load, refreshKey])

  const save = async () => {
    if (!outcome) return
    setBusy(true)
    setMessage(null)
    try {
      await legacyMembersApi.addFollowUp(memberId, channel, outcome, note.trim())
      setOutcome('')
      setNote('')
      load()
    } catch (err) {
      setMessage(describeError(err, 'Could not save. Please try again.'))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="border-t border-default-200 pt-3">
      <p className="font-semibold mb-2">Follow-ups</p>
      {canManage && (
        <div className="grid grid-cols-1 md:grid-cols-3 gap-2 mb-3">
          <select aria-label="How you contacted them" className="form-input" value={channel} onChange={(e) => setChannel(e.target.value as FollowUpChannel)}>
            {FollowUpChannels.map((c) => <option key={c.value} value={c.value}>{c.label}</option>)}
          </select>
          <select aria-label="What happened" className="form-input" value={outcome} onChange={(e) => setOutcome(e.target.value as FollowUpOutcome)}>
            <option value="">What happened?</option>
            {FollowUpOutcomes.filter((o) => o.value !== 'ActivatedWithAssistance').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
          </select>
          <input aria-label="Note" className="form-input" maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} placeholder="Note (optional)" />
          <button type="button" className="btn btn-sm bg-primary text-white md:col-span-3 justify-self-start disabled:opacity-50" disabled={busy || !outcome} onClick={save}>
            Log follow-up
          </button>
        </div>
      )}
      {message && <p role="status" className="text-danger mb-2">{message}</p>}
      {items.length === 0 ? (
        <p className="text-default-500">No follow-ups yet.</p>
      ) : (
        <ul className="space-y-2">
          {items.map((f) => (
            <li key={f.id} className="rounded border border-default-200 p-2">
              <div className="flex flex-wrap justify-between gap-2">
                <span className="font-medium">{outcomeLabel(f.outcome)}</span>
                <span className="text-xs text-default-500">
                  {new Date(f.at).toLocaleString()} · {channelLabel(f.channel)}{f.byName ? ` · ${f.byName}` : ''}
                </span>
              </div>
              {f.note && <p className="text-default-600 mt-1 whitespace-pre-wrap">{f.note}</p>}
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
```

- [ ] **Step 2: Validity section** — create `integrations/template/pages/LegacyValiditySection.tsx`

```tsx
import { useState } from 'react'
import { legacyMembersApi } from '../../../core/api/endpoints/legacyMembersApi'
import { IdentityChecks, type LegacyAccount } from '../../../core/types/legacy'
import { describeError } from '../../../core/utils/apiError'

interface Props {
  memberId: string
  account: LegacyAccount
  canManage: boolean
  onSaved: () => void
}

const today = () => new Date().toISOString().slice(0, 10)

/** Spec §10 validity check: identity, RMP license, membership standing, details reviewed. */
export function LegacyValiditySection({ memberId, account, canManage, onSaved }: Props) {
  const [identityCheck, setIdentityCheck] = useState('')
  const [prcValidUntil, setPrcValidUntil] = useState(account.prcValidUntil ?? '')
  const [standing, setStanding] = useState<'Active' | 'NeedsRenewal' | ''>('')
  const [activeUntil, setActiveUntil] = useState('')
  const [detailsReviewed, setDetailsReviewed] = useState(false)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)

  if (account.validatedAt) {
    return (
      <div className="border-t border-default-200 pt-3">
        <p className="font-semibold mb-1">Validity check</p>
        <p className="text-success">
          Done {new Date(account.validatedAt).toLocaleDateString()}{account.validatedByName ? ` by ${account.validatedByName}` : ''}.
        </p>
      </div>
    )
  }

  if (!canManage || account.memberStatus === 'Deactivated') return null

  const rmpLapsed = prcValidUntil !== '' && prcValidUntil < today()

  const save = async () => {
    if (!standing) return
    setBusy(true)
    setMessage(null)
    try {
      await legacyMembersApi.validate(memberId, {
        identityCheck,
        prcValidUntil: prcValidUntil || null,
        standing,
        activeUntil: standing === 'Active' ? activeUntil || null : null,
        detailsReviewed,
      })
      onSaved()
    } catch (err) {
      setMessage(describeError(err, 'Could not save the validity check.'))
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="border-t border-default-200 pt-3">
      <p className="font-semibold mb-1">Validity check</p>
      <p className="text-default-500 mb-2">Complete this with the member, by phone or in person.</p>
      {!account.hasChapter && <p className="text-warning mb-2">Set the member's chapter first (Edit member, above).</p>}

      <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
        <label className="flex flex-col gap-1">
          <span>1. How did you confirm their identity?</span>
          <select className="form-input" value={identityCheck} onChange={(e) => setIdentityCheck(e.target.value)}>
            <option value="">Choose…</option>
            {IdentityChecks.map((c) => <option key={c.value} value={c.value}>{c.label}</option>)}
          </select>
        </label>

        <label className="flex flex-col gap-1">
          <span>2. RMP license valid until</span>
          <input type="date" className="form-input" value={prcValidUntil} onChange={(e) => setPrcValidUntil(e.target.value)} />
          {rmpLapsed && <span className="text-danger text-xs">Lapsed: the member can't be set Active.</span>}
        </label>

        <fieldset className="flex flex-col gap-1 md:col-span-2">
          <legend className="mb-1">3. Membership standing</legend>
          <label className="flex items-center gap-2">
            <input type="radio" name="standing" checked={standing === 'Active'} disabled={rmpLapsed} onChange={() => setStanding('Active')} />
            <span>Active until</span>
            <input type="date" className="form-input max-w-44" value={activeUntil} disabled={standing !== 'Active'} onChange={(e) => setActiveUntil(e.target.value)} />
            <span className="text-default-500 text-xs">(dues known to be paid)</span>
          </label>
          <label className="flex items-center gap-2">
            <input type="radio" name="standing" checked={standing === 'NeedsRenewal'} onChange={() => setStanding('NeedsRenewal')} />
            <span>Expired – needs renewal (the member pays through the portal)</span>
          </label>
        </fieldset>

        <label className="flex items-start gap-2 md:col-span-2">
          <input type="checkbox" className="mt-1" checked={detailsReviewed} onChange={(e) => setDetailsReviewed(e.target.checked)} />
          <span>4. I checked the name split (compare with "Name as listed"), chapter, address fields and mobile number.</span>
        </label>
      </div>

      <button
        type="button"
        className="btn bg-success text-white mt-3 disabled:opacity-50"
        disabled={busy || !identityCheck || !standing || !detailsReviewed || !account.hasChapter || (standing === 'Active' && !activeUntil)}
        onClick={save}
      >
        Save validity check
      </button>
      {message && <p role="status" className="text-danger mt-2">{message}</p>}
    </div>
  )
}
```

- [ ] **Step 3: Link panel** — create `integrations/template/pages/LinkLegacyRecordPanel.tsx`

```tsx
import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { legacyMembersApi } from '../../../core/api/endpoints/legacyMembersApi'
import type { LegacyRecordRow } from '../../../core/types/legacy'
import { describeError } from '../../../core/utils/apiError'

interface Props {
  memberId: string
  /** The member's current Membership No., if any — linking replaces it (after confirmation). */
  currentMembershipNo: string | null
}

/**
 * Shown on a member who did NOT come from the import. If they turn out to be in the old directory
 * (they registered with a new email), staff find the legacy record by PE number and merge it in.
 */
export function LinkLegacyRecordPanel({ memberId, currentMembershipNo }: Props) {
  const navigate = useNavigate()
  const [open, setOpen] = useState(false)
  const [peNo, setPeNo] = useState('')
  const [match, setMatch] = useState<LegacyRecordRow | null>(null)
  const [confirmed, setConfirmed] = useState(false)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState<string | null>(null)

  const find = async () => {
    setBusy(true)
    setMessage(null)
    setMatch(null)
    try {
      const result = await legacyMembersApi.list({ search: peNo.trim(), page: 1, pageSize: 10 })
      const exact = result.items.find((r) => r.membershipNo?.toLowerCase() === peNo.trim().toLowerCase())
      if (!exact) setMessage('No imported legacy record has that PE number.')
      else if (exact.claimedAt) setMessage('That legacy record has already been activated, so it cannot be merged.')
      else setMatch(exact)
    } catch (err) {
      setMessage(describeError(err, 'Search failed.'))
    } finally {
      setBusy(false)
    }
  }

  const link = async () => {
    if (!match?.membershipNo) return
    setBusy(true)
    setMessage(null)
    try {
      await legacyMembersApi.link(memberId, match.membershipNo, currentMembershipNo !== null)
      navigate(0) // reload this member page with the merged data
    } catch (err) {
      setMessage(describeError(err, 'Could not link the records.'))
      setBusy(false)
    }
  }

  if (!open) {
    return (
      <div className="card max-w-3xl mb-6">
        <div className="card-body text-sm flex flex-wrap items-center justify-between gap-2">
          <span className="text-default-600">Is this person in the old PSMPE directory (they registered with a new email)?</span>
          <button type="button" className="btn btn-sm border border-default-200" onClick={() => setOpen(true)}>Link to legacy record</button>
        </div>
      </div>
    )
  }

  return (
    <div className="card max-w-3xl mb-6">
      <div className="card-header"><h4 className="card-title">Link to legacy record</h4></div>
      <div className="card-body text-sm grid gap-3">
        <div className="flex gap-2">
          <input aria-label="Legacy PE number" className="form-input flex-1" value={peNo} onChange={(e) => setPeNo(e.target.value)} placeholder="PE number from the old directory, e.g. PE0123" />
          <button type="button" className="btn btn-sm bg-primary text-white disabled:opacity-50" disabled={busy || !peNo.trim()} onClick={find}>Find</button>
        </div>

        {match && (
          <div className="rounded border border-default-200 p-3">
            <p><strong>{match.name}</strong> — {match.membershipNo}</p>
            {match.legacyFullName && <p className="text-default-500">As listed: {match.legacyFullName}</p>}
            <p className="text-default-500">{match.chapterName ?? 'No chapter'} · {match.email ?? 'no email'}</p>
            <p className="mt-2">
              Linking gives this member PE number <strong>{match.membershipNo}</strong>
              {currentMembershipNo ? <> (replacing <strong>{currentMembershipNo}</strong>)</> : null}, moves the old record's notes and
              contact history here, and deletes the old, never-activated record.
            </p>
            <label className="flex items-start gap-2 mt-2">
              <input type="checkbox" className="mt-1" checked={confirmed} onChange={(e) => setConfirmed(e.target.checked)} />
              <span>I confirmed this is the same person (name, birthdate or PRC license).</span>
            </label>
            <button type="button" className="btn btn-sm bg-success text-white mt-2 disabled:opacity-50" disabled={busy || !confirmed} onClick={link}>
              Link records
            </button>
          </div>
        )}
        {message && <p role="status" className="text-default-700">{message}</p>}
      </div>
    </div>
  )
}
```

- [ ] **Step 4: Wire it into `LegacyAccountPanel.tsx`.**

1. Imports:
   ```tsx
   import { LegacyFollowUpSection } from './LegacyFollowUpSection'
   import { LegacyValiditySection } from './LegacyValiditySection'
   import { LinkLegacyRecordPanel } from './LinkLegacyRecordPanel'
   ```
2. State: `const [refreshKey, setRefreshKey] = useState(0)`.
3. In `load`'s success path add nothing; in `sendLink` and `activate` success paths, after `load()`, add `setRefreshKey((k) => k + 1)` (they log follow-ups server-side).
4. Replace `if (!account?.isLegacy) return null` with:
   ```tsx
   if (!account) return null
   if (!account.isLegacy) {
     return canManage ? <LinkLegacyRecordPanel memberId={memberId} currentMembershipNo={account.membershipNo} /> : null
   }
   ```
5. New temporary password: add a handler next to `activate`:
   ```tsx
   const reissue = async () => {
     setBusy(true)
     setMessage(null)
     try {
       const result = await legacyMembersApi.issueTemporaryPassword(memberId)
       setTemporaryPassword(result.temporaryPassword)
       setMessage(`New temporary password issued for ${result.email}.`)
       load()
     } catch (err) {
       setMessage(apiError(err))
     } finally {
       setBusy(false)
     }
   }
   ```
   and render, just before the `{temporaryPassword && (` block:
   ```tsx
        {canManage && account.isClaimed && account.mustChangePassword && (
          <div className="border-t border-default-200 pt-3">
            <p className="font-semibold mb-1">Temporary password</p>
            <p className="text-default-500 mb-2">
              The member hasn't set their own password yet.
              {account.temporaryPasswordExpiresAt &&
                (new Date(account.temporaryPasswordExpiresAt) < new Date()
                  ? ' Their temporary password has expired.'
                  : ` It expires ${new Date(account.temporaryPasswordExpiresAt).toLocaleDateString()}.`)}
            </p>
            <button type="button" className="btn btn-sm border border-default-200" disabled={busy} onClick={reissue}>Issue a new temporary password</button>
          </div>
        )}
   ```
   Also update the existing temporary-password note to: `They must change it the first time they sign in. It expires in 7 days and won't be shown again.`
6. After the temporary-password block and before `{message && …}`, render:
   ```tsx
        {account.isClaimed && <LegacyValiditySection memberId={memberId} account={account} canManage={canManage} onSaved={load} />}
        <LegacyFollowUpSection memberId={memberId} canManage={canManage && account.memberStatus !== 'Deactivated'} refreshKey={refreshKey} />
   ```
   (Validity is for activated records — the "Claimed: check validity" queue. Follow-ups show for every legacy record.)

- [ ] **Step 5: Check**

Run: `cd apps/web && npm run build && npm run lint`
Expected: both succeed.

- [ ] **Step 6: Commit**

```bash
git add apps/web/src/integrations/template/pages
git commit -m "feat(legacy-records): follow-ups, validity check, temporary password and linking on the member page"
```

---

## Part D — Guide, docs and rehearsal

### Task 12: Admin guide, runbook and spec

**Files:**
- Create: `docs/legacy-members-admin-guide.md`
- Modify: `docs/legacy-import-runbook.md`, `docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md`

- [ ] **Step 1: Write `docs/legacy-members-admin-guide.md`** for PSMPE office staff (plain language, no code). Sections, in order:
  1. **What the legacy records are** — the old directory was imported; each member has a portal record with their PE number but cannot sign in until it is activated. Having a PE number means they were verified once; the validity check confirms they still are.
  2. **Where to work** — Members → Legacy Records. The seven queues in a table (name, who is in it, what to do) matching `legacyQueueGuides.ts`. The tab number = records still needing work.
  3. **Sending activation emails** — single (member page → "Send link", optionally to a new email) and bulk (tick / "Send to all in this queue"); the daily limit (150 per 24 hours, changeable in System Settings → `LegacyClaimDailySendLimit`); links last 14 days; after 14 days without activation the row says "No response to email" → phone.
  4. **Phone script for senior members** — short script: introduce PSMPE, confirm name + PE number + birthdate or PRC license number, ask for an email they can open (a family member's is fine if they agree), explain the email and the "Claim your membership" page, offer assisted activation if they struggle. Never ask for or say a password other than a temporary one you issue.
  5. **Checking identity** — what counts: PRC ID seen (walk-in / photo), phone call with birthdate + PRC license number matching the record, video call. Never activate on an email request alone.
  6. **Activating for the member (assisted)** — steps on the member page; read the temporary password to them by phone or SMS; it expires in 7 days; "Issue a new temporary password" if it lapses; they must choose their own at first sign-in.
  7. **Logging follow-ups** — every call/SMS/chapter contact; what each outcome means; three no-answer/wrong-number/bounced in a row → Unreachable.
  8. **Reported deceased** — log it; confirm with the chapter; then edit the member and set status Deactivated (they move to Deceased and are never emailed).
  9. **Validity check** — the four steps; Active only when dues are known paid and the RMP license is current; otherwise "Expired – needs renewal" and they pay in the portal.
  10. **Duplicates** — (a) someone registered fresh with a new email while their old record is unclaimed: open the *new* member → "Link to legacy record" → enter the PE number → confirm → link; (b) the 20 members whose email already had a portal account were not imported: the import report lists them as `EXISTS_IN_PORTAL`; open that member and, if their Membership No. is empty or different, enter the PE number from the report (ask the developer if a different number is already there).
  11. **When to involve chapters** — no email and no working mobile; unreachable; deceased reports.
  12. **Privacy** — don't share the clean workbook or reports outside the office; don't paste member details into chat groups; delete the import report after sign-off.

- [ ] **Step 2: Runbook** — in `docs/legacy-import-runbook.md` §6 "Helping members activate", replace any "Plan 3 will add…" wording with a pointer to the guide and the Legacy Records tab, and add a "Bulk emails" paragraph: the hourly job sends at most `LegacyClaimDailySendLimit` per rolling 24 hours; on staging with `--mask-emails` all go to the test inbox; check the job in the backend logs (`Legacy claim queue: N sent…`).

- [ ] **Step 3: Spec** — in §6 change the delivered note to: "`LegacyValidatedAt`, `LegacyValidatedByUserId`, `LegacyFollowUp`, plus the contact-summary columns (`LegacyContactAttempts`, `LegacyLastContactAt`, `LegacyLastContactOutcome`, `LegacyUnreachableStreak`), `LegacyClaimSend` and `TemporaryPasswordExpiresAt` were delivered in Plan 3." In §8 add the queue-precedence rule and that Declined / ReportedDeceased go to Unreachable. In §9 replace `LegacyClaim:DailySendLimit` with `LegacyClaimDailySendLimit` (rolling 24 h, hourly job) and state there is no bounce handling (SMTP gives none).

- [ ] **Step 4: Commit**

```bash
git add docs/legacy-members-admin-guide.md docs/legacy-import-runbook.md docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md
git commit -m "docs(legacy-records): admin guide; runbook and spec updated for Plan 3"
```

---

### Task 13: Rehearsal in the shadow environment

Done by the controller (not a subagent): it needs Docker, the real (git-ignored) workbook and a browser.

- [ ] **Step 1: Rebuild the shadow** from the feature branch (`docker compose -f docker-compose.prod-copy.yml -p psmpe-prodcopy up -d --build`), with `scratch/legacy-import/devlinks.override.yml` (sets `Smtp__Host: ""` and `ASPNETCORE_ENVIRONMENT: Staging` so emails go to the console). The database starts from `psmpe_prod_restore_preimport`; migrations apply on startup.
- [ ] **Step 2: Import Pass 1** (runbook §2) — expect 1,820 created.
- [ ] **Step 3: Check the tab** — Legacy Records badge ≈ 1,820; queue counts add up to 1,820; Ready to contact + No email = 1,820 before any contact.
- [ ] **Step 4: Bulk send** — set `LegacyClaimDailySendLimit` to 5 in the shadow DB, tick 3 rows → queued 3; "Send to all" on Ready to contact → queued N; restart the backend (startup tick) → exactly 5 sent (backend log + 5 `ClaimLinkSent` follow-ups); rows moved to Contacted, waiting; summary shows `sent in the last 24 h: 5 of 5`.
- [ ] **Step 5: Follow-ups and Unreachable** — log 3 × No answer on one record → it moves to Unreachable.
- [ ] **Step 6: Claim + validity** — self-claim one record using the console link → it appears in Claimed: check validity; set its chapter; run the validity check with a lapsed RMP date (Active is blocked) then with NeedsRenewal → Validated.
- [ ] **Step 7: Assisted activation + expiry** — activate one record; set its `TemporaryPasswordExpiresAt` to the past in SQL; sign-in shows the expired message; "Issue a new temporary password" → sign-in works and forces a change.
- [ ] **Step 8: Link** — register a new account with a fresh email, then link it to an unclaimed PE number → the new member has the PE number and history; the old record is gone.
- [ ] **Step 9: Reset the shadow** (stop backend; `DROP DATABASE psmpe_prod_restore; CREATE DATABASE psmpe_prod_restore TEMPLATE psmpe_prod_restore_preimport;`; remove `devlinks.override.yml`) and record the results in the runbook's rehearsal log (counts only, no member data).
