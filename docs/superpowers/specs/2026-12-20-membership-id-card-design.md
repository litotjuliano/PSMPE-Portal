# Membership ID Card (JPEG) + Membership Certificate (PDF) + Running Numbers - Design

Status: APPROVED by owner 2026-12-20, including the layouts in `mockups/` (owner: temporary, a
new design may replace them later - keep layout code easy to swap). Size: a project.

## Intent
Admins must print an ID card and a membership certificate for each paid member, generated
together. Both are rebuilt sharp from today's pixelated templates. Membership ID numbers and
certificate numbers are typed by hand today; after the legacy migration they become running numbers.

Templates and assets:
- ID: `C:\Users\User\Downloads\PSMPE ASSOCIATE MEMBER ID.jpg` (1014x634, pixelated).
- Certificate: `C:\Users\User\Downloads\PSMPE MEM-CERT (REGULAR MEMBER).docx` (supersedes the
  PDF). Letter landscape. Its `word/media/` holds the signature PNGs and a logo.
- Logo: `E:\LitXus System Documentation\PSMPE\Logo\psmpe-logo.png` (1588x1600; use this, not the
  small logo inside the docx). White background, so clip to a circle on the card.

## Goals
- ID card: 1011x638 px JPEG (CR80 at 300 dpi), layout close to the template.
- Certificate: vector PDF (QuestPDF, already a dependency) so text stays sharp; same layout as the
  template: double blue border, header (logo, name, "Formerly" line, red PRC CPD accreditation
  line), "NO. MC####", pale PSMPE watermark, "Be it known that [NAME] is a Bonafide [CLASS] ..."
  paragraph with the certificate number, issue line (ordinal day, month, year, PSMPE Office
  address), two signature blocks (MP Joenhel T. Villagarcia, National Secretary; MP Ricardo D.
  Taytay, National President), theme line.
- One admin action produces both files for an eligible member.
- After cutover, membership ID and certificate numbers are assigned automatically as running
  numbers, with no duplicates even under concurrent approvals.

## Non-goals
Back of the card, bulk / zip download, member self-download, the profile's "Download Digital ID"
(stays "not available yet"), renumbering existing members.

## Anti-goals
A printed card or certificate with a stale date or wrong class; documents for unpaid / expired
members; a running number that collides with a hand-typed or migrated one.

## Approaches (documents)
A. draw on demand; B. browser-side drawing (rejected: font drift, new dependency); C. store at
approval. **Chosen: A + C** - one generator per document; approval stores a copy
(`UploadKind.IdCard`, `UploadKind.MembershipCertificate`); the download endpoint always re-draws
from current data and overwrites the stored copy, so what is printed is never stale. The stored
copy is mostly convenience / audit.

## Design - documents
- `MembershipIdCardGenerator` and `MembershipCertificateGenerator` (Application/Members), pure
  functions: data in, bytes out. Same pattern as `ReceiptGenerator`.
- `GET /api/members/{id}/id-card` and `GET /api/members/{id}/certificate`,
  `[RequirePermission(Permissions.Members.View)]`; reject members who are not Active or are expired.
  Web: one "Download ID + certificate" row action in the members table for eligible members.
- Band / class text, both documents: `LegacyMemberClass` if set (migrated members, from the Excel
  file), else "Regular Member" (portal registrations). Uppercase.
- ID card fields: last / first / middle name, address, `MembershipNo` (also the Code 128 barcode),
  member since = `ApprovedAt`, valid until = `RenewalDueDate`, `dd/MM/yyyy`, photo or placeholder.
- Certificate fields: full name uppercase (no middle name, as in the template), class, `CertificateNo`
  (shown twice), issue date = `ApprovedAt` with an ordinal day.
- Signatures: the PNGs from the docx are low resolution (about 220-520 px wide). They are line art,
  so they are usable at signature size; ask for originals if print shows softness. They ship as
  embedded assets, not in the database.
- Signatory names / titles and the yearly theme line: stored as settings (SystemConfig), not
  hard-coded, so a change of officers or theme needs no deploy. (Builder: signature image choice
  stays in code until officers change.)

## DECISION (owner, 2026-12-20): build Phase 1 only
The legacy Excel has no certificate numbers. For now `CertificateNo` is a plain input field the
admin keys in; it stays blank for migrated members until an admin types it. Auto-numbering
(Phases 2-3 and the `NumberSequence` table below) is **deferred** - a later, separate change once
the owner decides to switch. This build must not paint that change into a corner: keep number
assignment behind one small place in the approval code so the later switch is local.
In this build:
- `Member.CertificateNo` (nullable, <= 32, unique case-insensitively, same pattern as
  `MembershipNo`); **required in the approve dialog** (typed by the admin before approval, like the
  Membership ID) and editable on the admin member edit form (blank / unchanged = leave alone, never
  a way to clear it, as with `MembershipNo`). Migrated members, approved before this existed, have it
  blank until an admin types it on the edit form.
- ID card: needs only `MembershipNo` (+ Active, not expired).
- Certificate: also needs `CertificateNo`; if blank the endpoint returns a clear message
  ("Enter the certificate number on the member's edit form first") and the web action offers the ID
  card alone. At approval the certificate copy is always stored, since the number is required.
- Migrated members can have documents regenerated any time after their number is keyed in.

## Design - running numbers (the cutover) - DEFERRED, kept for the later change
Today `MembershipNo` is free text typed by an admin at approval (unique, case-insensitive,
<= 32 chars); migrated members keep their old numbers. There is no certificate number at all.
- New `Member.CertificateNo` (nullable, unique case-insensitively, same pattern as `MembershipNo`).
- New `NumberSequence` table: key (`MembershipNo`, `CertificateNo`), prefix, pad width, last value,
  `IsActive`. Incremented atomically in the approval transaction (single `UPDATE ... RETURNING`
  on PostgreSQL), so two concurrent approvals never get the same number. Skip forward if a
  candidate already exists (guards against hand-typed numbers above the counter).
- **Phase 1 - before cutover (current behaviour, extended):** sequences are inactive. Approval
  still requires a typed `MembershipNo`, and now also a typed `CertificateNo`. Legacy members get
  their numbers from the import where the Excel has them. Documents can be generated once both
  numbers exist.
- **Phase 2 - cutover (one admin action, run once after migration is complete):** an admin screen
  shows the highest existing membership number and certificate number (computed from the data,
  numeric part after the prefix), proposes "next = highest + 1", lets the admin confirm or
  correct each, then activates the sequences. Irreversible except by an admin reset; audit-logged.
- **Phase 3 - after cutover:** approval assigns both numbers automatically; the typed fields
  disappear from the approve dialog. Editing a number later (typo correction) still works through
  the existing edit form, with the same uniqueness check.
- Prefix and padding: `MC` + 4 digits for certificates per the template; membership number format
  to be confirmed from the legacy data (see questions).

## Left to the builder
Pixel coordinates and colours (render samples, compare to the templates); Code 128 encoder (small,
hand-written); whether the new `UploadKind` values and `CertificateNo` need migrations (they do for
the column / table; check how the enum is stored); long-name fitting; missing-number handling
(reject with a clear message); fonts for Linux (the certificate's serif face must be bundled -
Docker has fontconfig and DejaVu only); a backup before the production cutover (full backup SOP:
database + uploaded images, `scripts/backup-production.sh`).

## Testing
Generators: ID is a 1011x638 JPEG, certificate is a one-page PDF with the expected text; long
names and missing photo render. Code 128 checksum known value. Endpoints: 200 for active, rejected
for expired / pending / unknown, forbidden without permission. Numbering: sequential increments,
concurrent approvals produce distinct numbers, skip-forward on a collision, cutover proposes
highest + 1, Phase 1 still requires typed numbers.
