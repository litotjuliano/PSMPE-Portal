# Legacy Member Import — Runbook

Spec: `docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md`.
All working files live in `scratch/legacy-import/` (git-ignored). They contain personal data:
never commit, attach or share them.

## 0. Prerequisites
- The target database has been migrated and seeded by a normal backend start (that creates the Member role and the legacy columns). Startup applies migrations when `Seed:Enabled` is true (the docker-compose default), and the release containing the `AddLegacyImportFields` migration must be deployed first. The import does not migrate the database itself; on a database that was never started, every row fails.
- Node 20+ for the extract step.
- Production runs with `ASPNETCORE_ENVIRONMENT=Production` (check with `docker exec <backend> printenv ASPNETCORE_ENVIRONMENT`). Any other value makes the API return claim/reset links in its responses.

## 1. Extract (any machine with the source file)
Close the source file in Excel, then:
```bash
cd scripts/legacy-import && npm install
node extract.js "<path>/PSMPE DIRECTORY OF MEMBERS1.xlsx" ../../scratch/legacy-import
```
Hand `scratch/legacy-import/PSMPE-legacy-members-clean.xlsx` to the reviewing admin:
- `Chapters` tab: fill `PortalChapter` with the exact portal chapter name (blank = no chapter).
- Optional for Pass 1: set `Status` = `Active` + `RenewalDueDate` for members known to be paid up.
- `Review`/`Duplicates` tabs: fix rows on the `Members` tab (split names, fix emails/birthdates,
  put `Y` in `Keep` on the right version of a duplicate). Those rows go in Pass 2.

## 2. Local rehearsal in the shadow environment (production copy)
The shadow (`docker-compose.prod-copy.yml`, project `psmpe-prodcopy`) uses its own database
`psmpe_prod_restore` and uploads volume, with email pointed at a dead address. Your normal dev
database is never touched. Prerequisites and restore: see the header of that file and
`docs/backup-sop.md`.

**2a. Save a clean starting point (once, before the first import).** In the dev Postgres container:
```bash
docker compose exec postgres psql -U psmpe_user -d postgres \
  -c "CREATE DATABASE psmpe_prod_restore_preimport TEMPLATE psmpe_prod_restore;"
```
(Stop the shadow backend first: a template copy needs no open connections to the source.)

**2b. Import, check, undo, repeat.**
```bash
P="docker compose -p psmpe-prodcopy -f docker-compose.yml -f docker-compose.prod-copy.yml"
$P up -d --build
$P run --rm -v "$PWD/scratch/legacy-import:/legacy" backend legacy-import \
  --file /legacy/PSMPE-legacy-members-clean.xlsx --photos /legacy/photos --batch pass1 --dry-run
# read scratch/legacy-import/legacy-import-report-*.xlsx, then the same command without --dry-run
```
Check in the shadow web app (http://localhost:5173): the Members count rose by the number of
`Created`; 20 random imported members match the original cards; photos show on their profiles.
To try again after fixing the workbook or code:
```bash
$P run --rm backend legacy-import --rollback pass1
```

**2c. Final rehearsal from a clean state.** Reset the shadow database to the saved starting point,
then run 2b once more end to end, exactly as production will be run:
```bash
$P stop backend
docker compose exec postgres psql -U psmpe_user -d postgres \
  -c "DROP DATABASE psmpe_prod_restore;" \
  -c "CREATE DATABASE psmpe_prod_restore TEMPLATE psmpe_prod_restore_preimport;"
$P up -d backend
```
Photos left in the shadow uploads volume by earlier runs are harmless (new runs use new account ids).

## 3. Staging
Copy `scratch/legacy-import/` to the staging host (e.g. `/opt/psmpe/legacy-import`), then:
(Use the same project name and compose files as the running stack (production: see `scripts/backup-production.sh` for the project name), so the command cannot create a separate stack.)
```bash
docker compose -p <project> -f docker-compose.yml [-f <env override>] run --rm \
  -v /opt/psmpe/legacy-import:/legacy backend legacy-import \
  --file /legacy/PSMPE-legacy-members-clean.xlsx --photos /legacy/photos --batch pass1 \
  --mask-emails <test-inbox@yourdomain> --dry-run
```
Dry runs also check that each row's photo file exists; a row whose photo is missing is reported Failed, so fix it before the real run.
Repeat without `--dry-run`. **`--mask-emails` is mandatory on staging** so no real member can be
emailed from it.

## 4. Production
**Run the production import only after the release containing the claim flow (Plan 2) is deployed — that release also starts storing data-protection keys in the database, which invalidates links issued before it once. After the import, set `SHOW_CLAIM_LINK` to `true` in `LoginPage.tsx` (the Login link is hidden until then), release, and announce the *Claim your membership* page (`/claim-membership`) to members.**

Use the full compose pattern from §3 with the production project name and compose files.

1. Full backup: `scripts/backup-production.sh` (database + uploads). Confirm both files exist.
2. Dry run (same command as staging, **without** `--mask-emails`), review the report. Dry runs also check that each row's photo file exists; a missing photo shows as Failed.
3. Real run. Keep the report until staff sign off, then delete it.

## 5. Pass 2
After the Review tab is cleaned: backup → dry run → real run with `--batch pass2`. As in Pass 1, the dry run also checks photo files and reports a row with a missing photo as Failed. Rows already
imported are skipped automatically.

## 6. Helping members activate

- **Self-claim:** members use the **Claim your membership** page (`/claim-membership`). The emailed link is valid for 14 days; each address can request at most one email per hour, up to three times.
- **Staff help:** open the member, then the **Legacy membership record** panel.
  - **Send link** — leave the email blank to use the one on file, or enter a corrected email. Links sent to an old address stop working.
  - **Activate for the member** — needs the email they will sign in with, how their identity was confirmed, and their verbal agreement to the privacy notice. Read out the temporary password, which is shown once. The member must change it at first sign-in.
- Login and Register point unactivated legacy members to the claim page.

## Rollback
```bash
docker compose -p <project> -f docker-compose.yml [-f <env override>] run --rm backend legacy-import --rollback pass1
```
Removes only that batch's accounts that are still unclaimed. Members with payments, event registrations or RMP-verification history are kept and counted, never deleted.
Restoring the backup is the last resort, and only right after a run.
