# Legacy Member Migration — Design

**Date:** 2026-11-29
**Status:** Approved in brainstorming, pending spec review
**Source:** `E:\LitXus System Documentation\PSMPE\Database November\PSMPE DIRECTORY OF MEMBERS1.xlsx`

## 1. Goal

Bring the PSMPE legacy member directory (~2,268 unique PE-numbered members) into the portal as
**claimable accounts**: each legacy member gets a dormant, pre-filled account that they (or staff on
their behalf) activate, after which staff confirm the membership is still valid.

A PSMPE number (PE####) means the member was already verified when it was issued. Legacy members
therefore skip Pending Approval and RMP Verification. What remains is checking **current validity**
(RMP license still valid, dues standing, person reachable/alive).

Expected to run once, possibly twice (Pass 1 + Pass 2). Not a reusable import feature.

### Out of scope

- `2-PROMO-MEMBERSHIP-Responses.xlsx` and `OATHTAKING-2026-Responses.xlsx` (later, separately).
- A web UI for uploading/importing workbooks.
- Automatic splitting of free-text addresses into barangay/city/province.

## 2. Source data findings

The file is a printed directory, not a table: cards laid out 4 across, each with a name line and
labelled rows (`I.D.NO.`, `Position`, `Licenses`, `PRC No.`, `Chapter`, `Address (res)`,
`Address (off)`, `Birthday`, `Tel. Nos. (Res.)`, `Ofc.`, `Fax No`, `Cellphone`/`Cellfone`,
`E-mail Add.`, `YM Add`).

| Sheet | Cards | Notes |
|---|---|---|
| `pspe 2010 directory` | ~2,300 filled + blank templates | Main list; ~118 embedded photos anchored to cards |
| `pspe 2011 directory` | 32 | Overlaps main sheet |
| `Sheet2` | ~45 | Name + I.D. + date only (PE1477–1518) |

Coverage: email ~2,130, birthdate ~2,280, residence address ~2,240, PRC No. ~1,890, chapter ~230.
80 duplicate PE numbers. ~87% of names follow `SURNAME, GIVEN NAMES M.`; ~320 do not.

## 3. Overview

```
original .xlsx ──extract.js──► clean workbook + photos/ ──(admin review)──► LegacyImport tool ──► portal DB
                                     │                                            │
                                     └── Review tab (questionable rows) ──fix──► Pass 2
```

Then in the portal: announce → bulk claim emails (batched) → one-by-one follow-up → claim /
assisted activation → validity check.

## 4. Stage 1 — Extract to a clean workbook

**`scripts/legacy-import/extract.js`** (Node + `exceljs` dev-dependency).

- Reads a copy of the source (Excel locks the original while open). Never modifies the source.
- Locates each card by its `I.D.NO.` label cell, reads the name above and the labelled rows below
  (value cell is the first non-`:` cell to the right of the label).
- Extracts embedded images from `pspe 2010 directory`, maps each to the card whose cell range
  contains the image anchor, writes them to `photos/PE####.jpg`.
- Writes `PSMPE-legacy-members-clean.xlsx` + `photos/` into a working folder **outside the repo**
  (personal data). That folder is also added to `.gitignore` as a safety net.

### Tab `Members` (one row per card)

| Column | Rule |
|---|---|
| `MembershipNo` | `PE 0565` → `PE0565` |
| `JoinedOn` | date after the ID (`PE0565 3/6/17` → 2017-03-06) |
| `FullNameAsListed` | name exactly as on the card, always filled |
| `LastName`, `FirstName`, `MiddleInitial`, `Suffix` | filled **only** when the name matches the clean pattern; otherwise empty + `NAME_CHECK` |
| `NameNote` | non-name text removed from the name (`ABROAD JAN. 24, 2014`, `deceased Feb. 2012`) |
| `Deceased`, `DeceasedOn` | from `(+)`, `+ 9/25/15`, `(†)`, `(deceased …)` |
| `EmailAsListed` | the raw email cell as printed, kept so the validator can tell a bad email from no email |
| `Email` | lowercased, syntax-checked, repaired (`http://www.x@yahoo.com` → `x@yahoo.com`, `mailto:` stripped) |
| `Mobile`, `HousePhone`, `OfficePhone`, `Fax` | as written |
| `BirthdateAsListed` | the raw birthday cell as printed, kept for the same reason (an unparseable date vs. none) |
| `Birthdate` | Excel serial or text (`MAY. 21, 1978`) → ISO date |
| `PrcLicenseNo` | the RMP number, taken from `PRC No.` at the same position as `RMP` in `Licenses` |
| `OtherLicenses` | remaining license/number pairs as text (`CE 57419; ARCH 27297`) |
| `MemberClass` | normalized Position: Full / Associate / Affiliate / Special / Student |
| `ResidenceAddress`, `OfficeAddress` | card lines joined with `, ` |
| `ChapterRaw` | as written |
| `Status` | **staff-editable**; default `Expired`, `Deactivated` if deceased; may be set `Active` |
| `RenewalDueDate` | **staff-editable**; required when `Status = Active` |
| `Photo` | photo filename, if any; may list several files separated by "; " (the import uses the first) |
| `Keep` | `Y` on the chosen card when a PE number repeats. When all versions of a PE number have the same name, the most complete one gets `Keep = Y`. When names differ, none does and the group waits for an admin (`DUP_ID` / `DUP_ID_NO_KEEP`). |
| `SourceSheet`, `SourceRow` | traceability |
| `Flags` | see below |

### Other tabs

- **`Review`** — a read-only checklist of every row that had a blocking flag at extract time: kept rows with a blocking flag, `DUP_ID` groups, and rows with no PE number (`MISSING_ID`).
  Admins make corrections on the `Members` row itself. The `Flags` column is informational only:
  the import tool recomputes every blocking check from the row's current values, so a corrected
  row imports even if its old flag text is still there.
- **`Duplicates`** — every repeated PE number with all versions side by side.
- **`Chapters`** — each distinct `ChapterRaw` with a `PortalChapter` column for staff to map to an
  existing portal chapter name. Unmapped → blank chapter.
- **`Summary`** — counts per flag and per sheet.

### Flags

| Blocking (row waits for Pass 2) | Warning (row imports) |
|---|---|
| `DUP_ID` — PE number repeats and no single `Keep = Y` | `NO_EMAIL` — imports with placeholder email; claim only via admin |
| `DUP_EMAIL` — same email on two kept rows | `NO_RMP` |
| `BAD_EMAIL` — present but unrepairable | `NO_BIRTHDATE` |
| `NAME_CHECK` — split-name columns empty | `UNMAPPED_CHAPTER` |
| `BAD_BIRTHDATE` — unparseable or implausible (year < 1900 or > 2010) | |
| `MISSING_ID` — no MembershipNo | |
| `ACTIVE_NO_DATE` — `Status = Active` without `RenewalDueDate` | |
| `EXISTS_IN_PORTAL` — PE number or email already in the portal (set by the import tool's dry run) | |
| `BAD_STATUS` — Status is not blank/Active/Expired/Deactivated | |
| `DUP_ID_NO_KEEP` — PE number repeats and no version has `Keep = Y` | |

**Confirmed records** (no blocking flag) import in Pass 1. **Questionable records** stay for admin
review in the workbook and import in Pass 2 after correction.

## 5. Stage 2 — Import tool

A `legacy-import` command mode on the WebAPI binary (`dotnet PSMPE.Portal.WebAPI.dll legacy-import ...`, or
`docker compose run --rm backend legacy-import ...`), so it uses the same configuration, database and
uploads volume as the running app. See `docs/legacy-import-runbook.md`.

For each `Members` row with `Keep = Y` and no blocking flag — one transaction per row:

1. Skip if a Member with that `MembershipNo` exists (makes reruns safe), or if the email belongs to
   an existing user (reported as `EXISTS_IN_PORTAL`).
2. Create `ApplicationUser`: `Email`/`UserName` = legacy email, or placeholder
   `legacy-PE0565@invalid.local` when none; `EmailConfirmed = false`; no password; no consent;
   `DisplayName` = "First Last"; role `Member`; `IsLegacyImport = true`;
   `LegacyImportBatch = <batch>`.
3. Create `Member`: names, `LegacyFullName`, birthdate, mobile, house phone,
   `Street` = residence line, `Country` = "Philippines", `BusinessAddress` = office line,
   `PrcLicenseNo`, `PrcIdVerified = true`, `MembershipNo`, `MemberType = "Regular Member"`,
   `ChapterId` via `Chapters` tab, `Status`/`RenewalDueDate` from the workbook,
   `SubmittedAt = ApprovedAt = JoinedOn` (or import time), `HasPortalAccess = false`,
   `LegacyMemberClass`, `LegacyNotes` (other licenses, office phone, fax, name note, deceased date).
4. Photo, if any → `IFileStorageService.SaveAsync` + `MemberUpload { Kind = Photo }`.
5. Audit log `legacy.import`.

`--dry-run` performs every check and writes nothing. `--mask-emails` (staging only) rewrites every
real email to a plus-addressed test inbox. Output: `import-report-<timestamp>.xlsx` with every row
as Created / Skipped (reason) / Failed (error).

`--rollback <batch>` deletes that batch's users, members, uploads and stored photos **only where
`LegacyClaimedAt` is null**. Claimed members are kept.

## 6. Schema changes

| Entity | Column | Type | Purpose |
|---|---|---|---|
| `ApplicationUser` | `IsLegacyImport` | bool | marks imported accounts |
| `ApplicationUser` | `LegacyImportBatch` | string? (64) | rollback scope |
| `ApplicationUser` | `LegacyClaimedAt` | DateTimeOffset? | null = unclaimed |
| `ApplicationUser` | `MustChangePassword` | bool | set by assisted activation |
| `Member` | `LegacyFullName` | string? (256) | original name as listed |
| `Member` | `LegacyMemberClass` | string? (32) | FM / Associate / … |
| `Member` | `LegacyNotes` | string? (2000) | other licenses, phones, notes |
| `Member` | `LegacyValidatedAt` | DateTimeOffset? | validity check done |
| `Member` | `LegacyValidatedByUserId` | Guid? | who did it |
| new `LegacyFollowUp` | `MemberId`, `At`, `ByUserId`, `Channel`, `Outcome`, `Note` | | contact history |

**Delivered in Plan 1:** `IsLegacyImport`, `LegacyImportBatch`, `LegacyClaimedAt`, `LegacyFullName`, `LegacyMemberClass`, `LegacyNotes`.
`MustChangePassword` was delivered in Plan 2. `LegacyValidatedAt`, `LegacyValidatedByUserId` and `LegacyFollowUp` arrive with Plan 3.

`Channel`: Phone, SMS, Email, Chapter, WalkIn.
`Outcome`: ClaimLinkSent, NoAnswer, WrongNumber, WillSelfClaim, ActivatedWithAssistance,
ReportedDeceased, Declined, Bounced.

## 7. Claim flow (member self-service)

1. **Claim your membership** page (linked from Login and Register): member enters email.
2. `POST /api/auth/legacy-claim` always returns the same generic message. A link is sent only when
   the user is `IsLegacyImport`, `LegacyClaimedAt == null`, member not `Deactivated`, and the email
   is not a placeholder. Same rate-limit policy and send throttle as Forgot Password.
3. Link carries an Identity token and the user id. It comes from a dedicated 14-day `LegacyClaim` token provider, so it outlives reset links and a reset token cannot be replayed as a claim token. `POST /api/auth/legacy-claim/preview` checks the link and shows the name and PE number.
4. **Set up your account** page shows name + PE number read-only; member sets password and gives
   data-privacy consent.
5. `POST /api/auth/legacy-claim/complete`: validates token, sets password, `EmailConfirmed = true`,
   consent time/version, `LegacyClaimedAt`; audit `legacy.claimed`; returns a login token. Member
   lands on My Profile with a banner asking them to review address, chapter and RMP details.

**Register:** an email belonging to an unclaimed legacy account returns a response that sends the
user to the Claim page instead of the generic "already exists" conflict.

## 8. Admin: Legacy Records tab

A fifth tab on Members: `All Members · Pending Approval · RMP Verification · Payments ·
**Legacy Records (n)**`, where *n* = records not yet Validated and not Deceased.

Legacy members also appear in **All Members** with a "Legacy" badge; they never appear in Pending
Approval or RMP Verification.

### Queues (status filter)

| Filter | Rule | Staff action |
|---|---|---|
| Ready to contact | real email, unclaimed, no follow-up | send claim link (bulk or single), or call |
| No email | placeholder email, unclaimed | call / SMS / chapter |
| Contacted, waiting | ≥1 follow-up, unclaimed, last outcome not terminal | follow up again |
| Unreachable | unclaimed, and the 3 most recent follow-ups are all NoAnswer / WrongNumber / Bounced | ask the chapter |
| Claimed: check validity | `LegacyClaimedAt` set, `LegacyValidatedAt` null | run validity check |
| Validated | `LegacyValidatedAt` set | none |
| Deceased | `Status = Deactivated` | none |

Each filter shows a **"How to work this queue"** box with 2–4 steps for that queue.

### Actions on a legacy member's admin page

- **Log follow-up** — adds a `LegacyFollowUp`. History shown newest first.
- **Set email & send claim link** — admin enters a current, unused email (identity checked offline
  against PRC ID / birthdate); replaces the legacy or placeholder email and sends the claim link.
- **Activate for member (assisted)** — admin sets email, marks it confirmed, sets a temporary
  password (given by phone/SMS), sets `MustChangePassword = true`, records consent as
  "verbal, recorded by <staff>" with date, sets `LegacyClaimedAt`; audit `legacy.assisted_activation`.
- **Link to legacy record** — on a newly registered member who turns out to be a legacy member:
  moves `MembershipNo` and legacy fields onto the new member, marks it claimed, deletes the
  unclaimed legacy shell. Audit `legacy.linked`.
- **Validity check** panel (see §10).

### Admin endpoints (Plan 2)

`GET /api/admin/legacy-members/{memberId}`, `POST /api/admin/legacy-members/{memberId}/claim-link`, `POST /api/admin/legacy-members/{memberId}/assisted-activation`.

### Login with `MustChangePassword`

Login succeeds but the response flags it; the frontend forces the Change Password page before any
other page. Changing the password clears the flag.

## 9. Bulk claim emails

- **"Send claim link to selected"** and **"…to all in this filter"** on the Ready to contact and
  Contacted, waiting queues.
- Requests are queued, not sent inline. A background job sends up to `LegacyClaim:DailySendLimit`
  (default 150, in `SystemConfig`) per day, oldest queued first.
- Each successful send logs a `LegacyFollowUp { Channel = Email, Outcome = ClaimLinkSent }`;
  failures are retried next day, up to 3 times.
- Records whose last claim link is 14 days old and still unclaimed surface in Contacted, waiting
  with a "No response to email" label so staff move to phone follow-up.
- If the mail provider exposes bounces, a bounce logs `Outcome = Bounced`; otherwise only the
  14-day rule applies.
- Skips placeholder emails, Deactivated members and already-claimed accounts.
- Admin sees queued / sent today / remaining counts on the tab.

## 10. Validity check

Panel on the legacy member's admin page, completed by staff with the member:

1. **Identity confirmed** — how: PRC ID seen / phone / walk-in.
2. **RMP license** — current PRC valid-until date (writes `PrcValidUntilDate`). If lapsed, the
   member cannot be set Active and is flagged.
3. **Membership standing** — **Active until <date>** (dues known paid; sets `Status` and
   `RenewalDueDate`) or **Expired – needs renewal** (member pays via the normal Renewal payment,
   which sets Active through existing `PaymentVerification`).
4. **Details reviewed** — name split correct (compare with "As listed"), chapter set, address
   split into proper fields, mobile current.

Saving sets `LegacyValidatedAt` / `LegacyValidatedByUserId`, audit `legacy.validated`.

## 11. Guards against unintended email

- Admin bulk resend-verification (`AdminController`, unconfirmed-users query) excludes
  `IsLegacyImport && LegacyClaimedAt == null`.
- Forgot Password and admin single resend-verification: for unclaimed legacy users, send nothing
  (same generic response); staff use the claim link instead.
- Renewal reminders (`MembershipLifecycleService`) skip unclaimed legacy members.
- Nothing is ever sent to `@invalid.local`.
- Deactivated (deceased) records cannot be claimed or bulk-emailed.

## 12. Admin guide

- **In-app:** the per-queue "How to work this queue" box (§8).
- **Document:** `docs/legacy-members-admin-guide.md` — the whole process: queues, phone script for
  senior members, identity checks, bulk sending, assisted activation, validity check, linking
  duplicates, when to involve chapters. Optionally published as a shareable page for PSMPE staff.

## 13. Member communication

PSMPE announces on Facebook, chapter group chats and events: *"Existing members: go to the portal →
Claim your membership and enter the email you gave PSMPE. No email? Contact your chapter or the
PSMPE office."* Self-claim works from day one without waiting for a bulk email.

## 14. Testing

- **Extract (Node):** fixture cards copied from the real file — name split and `NAME_CHECK`, both
  birthdate formats, email repair, RMP/PRC pairing, deceased markers, duplicate selection, photo
  anchoring.
- **Import (.NET unit/integration):** creates user + member correctly; rerun skips existing;
  blocking rows skipped; placeholder email; photo → `MemberUpload`; dry run writes nothing;
  rollback removes only unclaimed.
- **Claim + guards (.NET integration):** identical response for known/unknown email; deceased
  refused; expired/reused token refused; bulk resend and reminders skip unclaimed legacy;
  assisted activation sets `MustChangePassword`; bulk send respects daily limit.

## 15. Rollout

1. **Local dev** — against a production copy (`docker-compose.prod-copy.yml`): dry run → Pass 1 →
   review report → hand-compare 20 random records with the original cards → exercise every queue
   and action.
2. **Staging** — same, with `--mask-emails`; PSMPE staff walk through the queues using the admin
   guide.
3. **Production** — full backup (`scripts/backup-production.sh`, database + uploads) → dry run →
   Pass 1 → spot-check → staff sign-off → announcement.
4. **Pass 2** — after the Review tab is cleaned: backup → dry run → import.

## 16. Privacy

The source file, clean workbook, photos and reports contain personal data. They stay outside the
git repository (working folder git-ignored), are never attached to tickets or chat, and the
import report is deleted after sign-off.

Data-protection keys, which sign claim, reset and verification links, are stored in the database (`DataProtectionKeys`). Delete them from any restored non-production copy (see `docs/backup-sop.md`).
