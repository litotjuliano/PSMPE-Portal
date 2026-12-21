# Membership ID Card + Certificate Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Admins download a sharp ID card (JPEG) and membership certificate (PDF) for each Active, non-expired member; admins type the certificate number for now.

**Architecture:** Two pure generators in `PSMPE.Portal.Application/Members` (SkiaSharp for the card, QuestPDF for the certificate), fronted by one `MembershipDocumentService` that checks eligibility, loads the photo, generates, and stores a copy as a `MemberUpload` (same mechanism as the receipt). Two admin GET endpoints always re-generate from current data; approval also stores copies. React admin members table gets one "ID & Certificate" action.

**Tech Stack:** .NET 8, EF Core + Npgsql, SkiaSharp 2.88.8, QuestPDF 2024.12.3, PDFtoImage 4.1.0 (already referenced in Application), xUnit, React + Vite + TypeScript.

**Spec:** `docs/superpowers/specs/2026-12-20-membership-id-card-design.md`. Approved layouts: `docs/superpowers/specs/mockups/` (`preview-id-card.jpg`, `preview-certificate.png`). **Reference renderer source for both layouts:** `docs/superpowers/specs/mockups/preview-src/{IdCard,Cert,Code128}.cs.txt` (a throwaway that produced the approved images; port it, do not redesign). Cleaned signature PNGs: `.../preview-src/sig-sec.png` (secretary), `sig-pres.png` (president).

## Global Constraints

- ID card: **1011x638 px JPEG** (CR80 at 300 dpi). Certificate: **Letter landscape (792x612 pt) PDF, one page**.
- Eligible = `Status == MembershipStatus.Active` and `IsExpired == false` and `MembershipNo` not blank. Certificate additionally needs `CertificateNo` not blank.
- Class text (band and certificate): `LegacyMemberClass` if non-blank, else `"Regular Member"`; rendered uppercase on the band, uppercase in the certificate paragraph.
- Dates `dd/MM/yyyy`: member since = `ApprovedAt`, valid until = `RenewalDueDate`. Certificate issue line = `ApprovedAt` with ordinal day: `Issued this 23rd day of November, 2026`.
- `CertificateNo`: nullable, max 32, unique case-insensitively (index on `lower("CertificateNo")`, raw SQL like `20260808120147_MembershipNoCaseInsensitiveUnique`). Blank on the edit form means "leave alone", never "clear".
- Download endpoints: `GET /api/members/{id}/id-card`, `GET /api/members/{id}/certificate`, `[RequirePermission(Permissions.Members.View)]`, hidden / system-account members return 404 (reuse `IsHiddenMemberAsync` / `IsSystemAccountAsync`).
- Stored `UploadKind` values: `IdCard`, `MembershipCertificate` (column is a string, max 32; no migration needed for them).
- No new NuGet / npm packages. Code 128-B encoder is hand-written.
- Auto-numbering is **out of scope** (deferred). Keep number assignment in `MemberService.ApproveAsync` only.
- Layout code stays in the two generator files so a future redesign replaces only them.
- Windows dev fonts: Arial / Arial Narrow / Times New Roman; Linux image gets `fonts-liberation` (Task 9).
- Every task ends with `dotnet build` clean and the listed tests green; commit per task (git needs `git config --global --add safe.directory 'E:/LitXus System/PSMPE Portal'` first).

## Review Focus

- Member with **no photo** -> card draws the grey placeholder, no exception (Task 6 test).
- **Very long** name / address / class -> text shrinks to fit, never overflows or throws (Tasks 6, 7 tests).
- Member whose `MembershipNo` contains characters Code 128-B cannot encode (non-ASCII, e.g. `PÉ0012`) -> clear failure message, not a 500 (Task 5 + Task 8 tests).
- **Expired / Deactivated / pending** member asking for documents -> 400 with a plain message, never a card (Task 8 tests).
- **Migrated members** (approved before this feature, Excel has no certificate numbers, so `CertificateNo` is blank) -> certificate request returns 400 "Enter the certificate number...", ID card still works; typing the number on the edit form unblocks it (Task 8 test). New applicants always have one: it is required at approval.
- **Duplicate certificate number** typed on edit or approval (differing only by case) -> 409 (Task 2 tests).
- Approval must still succeed if document generation fails (best-effort, like the receipt) (Task 8 test).

---

## File Structure

- Create `src/PSMPE.Portal.Application/Members/Code128.cs` - barcode encoder.
- Create `src/PSMPE.Portal.Application/Members/MembershipDocumentRules.cs` - eligibility, class label, address lines, date formatting (pure).
- Create `src/PSMPE.Portal.Application/Members/MembershipAssets.cs` + `Members/Assets/{psmpe-logo.png,sig-secretary.png,sig-president.png}` (embedded resources).
- Create `src/PSMPE.Portal.Application/Members/MembershipIdCardGenerator.cs`, `MembershipCertificateGenerator.cs`, `CertificateSettings.cs`.
- Create `src/PSMPE.Portal.Application/Members/IMembershipDocumentService.cs` + `MembershipDocumentService.cs`; register in `Application/DependencyInjection.cs`.
- Modify `Domain/Entities/Member.cs`, `Domain/Enums/UploadKind.cs`, `Infrastructure/Persistence/Configurations/MemberConfiguration.cs`, new migration, `Application/Members/Dtos/MemberDto.cs`, `MemberService.cs`, `IMemberService.cs`, `MemberUploadService.cs`, `WebAPI/Controllers/MembersController.cs`, `WebAPI/Dockerfile`.
- Frontend: `apps/web/src/core/types/member.ts`, `core/api/endpoints/memberApi.ts`, `core/pages/MemberFormPage.tsx`, `integrations/template/components/shared/ApproveApplicationWizard.tsx`, `integrations/template/pages/MembersTable.tsx`.
- Tests: `tests/PSMPE.Portal.Application.UnitTests/Members/{Code128Tests,MembershipDocumentRulesTests,MembershipIdCardGeneratorTests,MembershipCertificateGeneratorTests,CertificateNoTests,MembershipDocumentServiceTests}.cs`; `tests/PSMPE.Portal.WebAPI.IntegrationTests/Members/MembershipDocumentsControllerTests.cs`.

---

### Task 1: CertificateNo + UploadKind + DTO fields

**Files:**
- Modify: `src/PSMPE.Portal.Domain/Entities/Member.cs` (next to `MembershipNo`, line 67), `src/PSMPE.Portal.Domain/Enums/UploadKind.cs`, `src/PSMPE.Portal.Infrastructure/Persistence/Configurations/MemberConfiguration.cs:18`, `src/PSMPE.Portal.Application/Members/Dtos/MemberDto.cs`, `src/PSMPE.Portal.Application/Members/MemberService.cs` (`ToDto`, ~line 85)
- Create: migration `AddMemberCertificateNo` in `src/PSMPE.Portal.Infrastructure/Persistence/Migrations/`
- Test: `tests/PSMPE.Portal.Application.UnitTests/Members/CertificateNoTests.cs`

**Interfaces:**
- Produces: `Member.CertificateNo: string?`; `UploadKind.IdCard`, `UploadKind.MembershipCertificate` (append at end of enum, after `Receipt`); `MemberDto` gains trailing optional params `string? LegacyMemberClass = null, string? CertificateNo = null` (after `IsLegacyClaimed`).

- [ ] **Step 1: Write failing test** `MemberDto_exposes_CertificateNo_and_LegacyMemberClass` in `CertificateNoTests` - seed a `TestDbContext` member with `CertificateNo = "MC0001"`, `LegacyMemberClass = "Associate"`, call `new MemberService(db).GetByIdAsync(id)`, assert `dto.CertificateNo == "MC0001"` and `dto.LegacyMemberClass == "Associate"` (follow `MembershipGracePeriodComputationTests.BuildMember` for seeding).
- [ ] **Step 2: Run** `dotnet test tests/PSMPE.Portal.Application.UnitTests --filter CertificateNoTests` -> FAIL (does not compile).
- [ ] **Step 3: Implement** the entity property, enum values, `HasMaxLength(32)` for `CertificateNo` in `MemberConfiguration`, the two DTO params, and pass `m.LegacyMemberClass, m.CertificateNo` at the end of `ToDto`.
- [ ] **Step 4: Migration.** `dotnet ef migrations add AddMemberCertificateNo -p src/PSMPE.Portal.Infrastructure -s src/PSMPE.Portal.WebAPI`. In `Up`, after the generated `AddColumn`, add `migrationBuilder.Sql("""CREATE UNIQUE INDEX "IX_Members_CertificateNo_Lower" ON "Members" (lower("CertificateNo"));""")`; in `Down` drop that index before `DropColumn`. Mirror the explanatory comment style of the MembershipNo migration; keep the index out of `MemberConfiguration` (comment there, as for MembershipNo).
- [ ] **Step 5: Run** the filtered test -> PASS; `dotnet build` clean.
- [ ] **Step 6: Commit** `feat: add Member.CertificateNo, IdCard/MembershipCertificate upload kinds`.

### Task 2: Admin can type and correct the certificate number

**Files:**
- Modify: `MemberDto.cs` (`ApproveMemberRequest`, `UpdateMemberRequest`), `IMemberService.cs`, `MemberService.cs` (new `CertificateNoExistsAsync`; `UpdateAsync` near line 425; `ApproveAsync` near line 538-562), the 9 `ApproveMemberRequest(...)` constructions in `tests/.../Members/MemberServiceTests.cs` and `tests/.../Members/MembersControllerTests.cs` (add a unique certificate number to each)
- Test: `CertificateNoTests.cs`

**Interfaces:**
- Consumes: Task 1 `Member.CertificateNo`.
- Produces: `ApproveMemberRequest(string MembershipNo, RecordPaymentRequest? Payment = null, string? CertificateNo = null)` (trailing-optional only so old callers compile; `ApproveAsync` **requires** it, exactly like `MembershipNo`); `UpdateMemberRequest(..., string? MembershipNo = null, string? CertificateNo = null)` (new param last); `Task<bool> IMemberService.CertificateNoExistsAsync(string certificateNo, Guid? excludeMemberId = null, CancellationToken ct = default)` (trim + case-insensitive, same shape as `MembershipNoExistsAsync`).

- [ ] **Step 1: Write failing tests** in `CertificateNoTests` (names exact): `Update_sets_CertificateNo_when_supplied`; `Update_blank_CertificateNo_leaves_existing_value`; `Update_rejects_duplicate_CertificateNo_case_insensitively` (existing `MC0001`, other member submits `mc0001` -> `ResultErrorType.Conflict`); `Update_rejects_CertificateNo_over_32_chars` (Validation); `Approve_stores_CertificateNo`; `Approve_requires_CertificateNo` (blank or null -> Validation `"A Certificate No. is required to approve this application."`, member stays unapproved, no payment applied); `Approve_rejects_duplicate_CertificateNo` (Conflict, member stays unapproved); `Reapproving_an_already_approved_member_without_CertificateNo_still_succeeds` (idempotent short-circuit stays before the new check).
- [ ] **Step 2: Run** `--filter CertificateNoTests` -> FAIL.
- [ ] **Step 3: Implement.** Copy the `MembershipNo` blocks in `UpdateAsync` / `ApproveAsync` for `CertificateNo` (trim, <=32 -> `Result.Failure("Certificate No. must be 32 characters or fewer.")`, duplicate -> `Result.Conflict($"Certificate No. '{x}' is already in use.")`, blank = not supplied). In `ApproveAsync` the check sits right after the `MembershipNo` checks and **after** the already-approved short-circuit, and runs **before** the payment is resolved/applied so a missing or duplicate number leaves nothing changed. Required for approval, optional on `UpdateAsync` (blank = leave alone). Add `CertificateNo` to the `membership.approved` audit metadata only when supplied.
- [ ] **Step 4: Run** -> PASS; run `--filter MemberServiceTests` to confirm no regression (all `new UpdateMemberRequest(...)` / `ApproveMemberRequest(...)` callers still compile thanks to trailing optionals).
- [ ] **Step 5: Commit** `feat: admin-entered certificate number on edit and approve`.

### Task 3: Pure document rules

**Files:**
- Create: `src/PSMPE.Portal.Application/Members/MembershipDocumentRules.cs`
- Test: `tests/PSMPE.Portal.Application.UnitTests/Members/MembershipDocumentRulesTests.cs`

**Interfaces:**
- Consumes: `MemberDto` (Task 1).
- Produces (all `public static` on `MembershipDocumentRules`):
  - `string? IdCardBlocker(MemberDto m)` - null when eligible, else the message: `"Only active members can have an ID card."` (status not Active or `IsExpired`), `"This member has no Membership ID yet."`.
  - `string? CertificateBlocker(MemberDto m)` - `IdCardBlocker` first, then `"Enter the certificate number on the member's edit form first."`.
  - `string ClassLabel(MemberDto m)` -> legacy class trimmed, else `MemberTypes.Regular` ("Regular Member").
  - `string[] AddressLines(MemberDto m)` -> at most 2 uppercase lines: line 1 = non-blank of house no, street, barangay joined by `, `; line 2 = city/municipality, province, zip joined by `, ` (zip appended with a space, e.g. `QUEZON CITY, METRO MANILA 1016`); empty parts skipped; never returns blank lines.
  - `string IdDate(DateOnly? d)` -> `dd/MM/yyyy` or `"-"` when null.
  - `string OrdinalIssueDate(DateTimeOffset d)` -> `"Issued this 23rd day of November, 2026"` (st/nd/rd/th with 11-13 -> th).

- [ ] **Step 1: Write failing tests**: `Blocker_is_null_for_active_member_with_number`; `Blocker_for_expired_pending_deactivated_blank_number` (Theory); `CertificateBlocker_requires_CertificateNo`; `ClassLabel_prefers_legacy_class_else_regular`; `AddressLines_skips_blank_parts`; `OrdinalIssueDate` Theory over 1st, 2nd, 3rd, 4th, 11th, 12th, 13th, 21st, 22nd, 23rd, 31st.
- [ ] **Step 2: Run** -> FAIL. **Step 3: Implement.** **Step 4: Run** -> PASS.
- [ ] **Step 5: Commit** `feat: membership document eligibility and formatting rules`.

### Task 4: Embedded assets

**Files:**
- Create: `src/PSMPE.Portal.Application/Members/Assets/psmpe-logo.png` (copy of `E:\LitXus System Documentation\PSMPE\Logo\psmpe-logo.png`), `sig-secretary.png` (= `mockups/preview-src/sig-sec.png`), `sig-president.png` (= `sig-pres.png`), `src/PSMPE.Portal.Application/Members/MembershipAssets.cs`
- Modify: `src/PSMPE.Portal.Application/PSMPE.Portal.Application.csproj` (`<EmbeddedResource Include="Members\Assets\*.png" />`)
- Test: add `MembershipAssetsTests` to `MembershipDocumentRulesTests.cs` file or its own file

**Interfaces:**
- Produces: `static class MembershipAssets { static byte[] Logo; static byte[] SecretarySignature; static byte[] PresidentSignature; }` (lazy, read once from the assembly manifest, throw `InvalidOperationException` naming the missing resource).

- [ ] **Step 1: Write failing test** `Assets_load_and_decode`: each of the three decodes with `SKBitmap.Decode`; logo width == 1588 and height == 1600; signature PNGs have `AlphaType != Opaque`.
- [ ] **Step 2: Run** -> FAIL. **Step 3: Copy files, add `EmbeddedResource`, implement `MembershipAssets`.** **Step 4: Run** -> PASS. Note the logo is 1.8 MB; that is accepted (embedded once).
- [ ] **Step 5: Commit** `feat: embed PSMPE logo and signatory signatures`.

### Task 5: Code 128-B encoder

**Files:**
- Create: `src/PSMPE.Portal.Application/Members/Code128.cs`
- Test: `Code128Tests.cs`

**Interfaces:**
- Produces: `public static class Code128 { public static string Encode(string value); }` - returns the bar/space widths string (digits, alternating bar, space, starting with a bar), start B + data + checksum + stop. Throws `ArgumentException` for empty input or any char outside 32..126. Port from `preview-src/Code128.cs.txt`.

- [ ] **Step 1: Write failing tests**: `Encode_A_is_start_B_then_A_then_checksum_then_stop` asserting `Encode("A") == "211214" + "111323" + "131123" + "2331112"` (checksum (104 + 1*33) mod 103 = 34); `Every_symbol_pattern_totals_11_modules_and_stop_13` (iterate the table through a test-visible `internal static IReadOnlyList<string> Patterns` + `InternalsVisibleTo` or by encoding every printable char and checking each 6-digit chunk sums to 11); `Encode_rejects_non_ascii` (`"PÉ0012"`); `Encode_rejects_empty`.
- [ ] **Step 2: Run** -> FAIL. **Step 3: Implement.** **Step 4: Run** -> PASS.
- [ ] **Step 5: Commit** `feat: Code 128-B encoder`.

### Task 6: ID card generator

**Files:**
- Create: `src/PSMPE.Portal.Application/Members/MembershipIdCardGenerator.cs`
- Test: `MembershipIdCardGeneratorTests.cs`

**Interfaces:**
- Consumes: `Code128.Encode`, `MembershipAssets.Logo`.
- Produces: `public record IdCardData(string LastName, string FirstName, string? MiddleName, string[] AddressLines, string IdNumber, string MemberSince, string ValidUntil, string ClassLabel, byte[]? Photo);` and `public static byte[] MembershipIdCardGenerator.Generate(IdCardData data)` - JPEG quality 95, exactly 1011x638. Layout, colours and coordinates: port `preview-src/IdCard.cs.txt` (approved). Additions over the preview: draw `Photo` (when non-null) cover-cropped into the frame `(51,183,214x260)` with rounded clip; font fallback via `SKTypeface.FromFamilyName("Arial Narrow")` etc. unchanged; uppercase names (`ToUpperInvariant`) done by the generator, not the caller.

- [ ] **Step 1: Write failing tests**: `Generate_returns_1011x638_jpeg` (decode; check size and JPEG magic `FF D8`); `Generate_without_photo_uses_placeholder` (no throw; pixel at (160, 300) is not white); `Generate_with_photo_draws_it` (solid red 100x130 JPEG photo -> pixel at (160, 300) is red-dominant); `Generate_with_very_long_name_and_address_does_not_throw_and_keeps_size`; `Generate_barcode_region_has_dark_pixels` (some pixel in rows 545..610 is near black); `Generate_throws_ArgumentException_for_unencodable_id_number`.
- [ ] **Step 2: Run** -> FAIL. **Step 3: Implement.** **Step 4: Run** -> PASS.
- [ ] **Step 5: Eyeball.** Render with the sample data from the mockup (CRUZ / JUAN / DELA / "SAN FRANCISCO DEL MONTE," "QUEZON CITY 1016" / 0000 / 07/02/2026 / 07/02/2029 / Regular Member) to a temp file and compare against `mockups/preview-id-card.jpg`; they should be visually the same.
- [ ] **Step 6: Commit** `feat: membership ID card generator`.

### Task 7: Certificate generator + settings

**Files:**
- Create: `src/PSMPE.Portal.Application/Members/MembershipCertificateGenerator.cs`, `CertificateSettings.cs`
- Test: `MembershipCertificateGeneratorTests.cs`

**Interfaces:**
- Consumes: `MembershipAssets`.
- Produces: `public record CertificateSettings(string SecretaryName, string SecretaryTitle, string PresidentName, string PresidentTitle, string Theme)` with `static CertificateSettings Defaults` = the template values (`MP JOENHEL T. VILLAGARCIA` / `National Secretary` / `MP RICARDO D. TAYTAY` / `National President` / theme text from the docx); `static Task<CertificateSettings> GetAsync(IApplicationDbContext db, CancellationToken ct)` reading SystemConfig keys `Certificate.SecretaryName`, `.SecretaryTitle`, `.PresidentName`, `.PresidentTitle`, `.Theme`, each falling back to the default when absent/blank (no cache, no UI - edit the row directly, as with the grace period).
  `public record CertificateData(string FullName, string ClassLabel, string CertificateNo, string IssuedLine, CertificateSettings Settings)` and `public static byte[] MembershipCertificateGenerator.Generate(CertificateData data)` - one-page Letter-landscape PDF. Port layout from `preview-src/Cert.cs.txt`; set `QuestPDF.Settings.License = LicenseType.Community` once (check how `CertificatePdfGenerator` in Events already does it and reuse that call site); fonts `FontFamily("Times New Roman", "Liberation Serif")`. Full name = `UPPER(first [middle initial?] last [suffix])` - **no middle name, as in the template**: `"{First} {Last}"` plus suffix when present.

- [ ] **Step 1: Write failing tests**: `Generate_returns_single_page_pdf` (starts `%PDF`; `PDFtoImage.Conversion.GetPageCount` == 1); `Generate_renders_name_and_number` (render page to bitmap; assert not blank - blue name pixels exist in the middle band); `Generate_very_long_name_and_class_still_one_page`; `Settings_GetAsync_returns_defaults_when_no_rows`; `Settings_GetAsync_uses_SystemConfig_override` (seed `Certificate.Theme`).
- [ ] **Step 2: Run** -> FAIL. **Step 3: Implement.** **Step 4: Run** -> PASS.
- [ ] **Step 5: Eyeball** against `mockups/preview-certificate.png` (same sample data).
- [ ] **Step 6: Commit** `feat: membership certificate PDF generator`.

### Task 8: Document service, endpoints, approval hook

**Files:**
- Create: `IMembershipDocumentService.cs`, `MembershipDocumentService.cs` (Application/Members)
- Modify: `Application/DependencyInjection.cs` (scoped registration), `MemberUploadService.cs:29` (add `UploadKind.MembershipCertificate` to `PdfAllowedKinds`; update the error text at line 113 accordingly), `MembersController.cs` (inject service; two endpoints; call from `Approve` after the receipt)
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/Members/MembershipDocumentsControllerTests.cs` (follow `MembersControllerTests` setup: `IClassFixture<CustomWebApplicationFactory>`, direct controller construction); unit test for service in `MembershipDocumentServiceTests.cs` if the service is easier to test directly.

**Interfaces:**
- Consumes: Tasks 3, 5-7; `IMemberService.GetByIdAsync(Guid, CT) -> MemberDto?`; `IMemberUploadService.GetAsync(userId, UploadKind.Photo, CT)` and `.UploadAsync(...)`; `IApplicationDbContext`.
- Produces:
  ```csharp
  public record GeneratedDocument(byte[] Content, string ContentType, string FileName);
  public interface IMembershipDocumentService {
      Task<Result<GeneratedDocument>> GetIdCardAsync(Guid memberId, CancellationToken ct = default);
      Task<Result<GeneratedDocument>> GetCertificateAsync(Guid memberId, CancellationToken ct = default);
      /// best-effort: stores IdCard (if eligible) and MembershipCertificate (if eligible + number); never throws
      Task IssueStoredCopiesAsync(MemberDto member, CancellationToken ct = default);
  }
  ```
  Behaviour: unknown member -> `Result.NotFound`; blockers from `MembershipDocumentRules` -> `Result.Failure(message)`; unencodable `MembershipNo` -> `Result.Failure("This member's Membership ID contains characters that cannot be printed on the ID card barcode.")`. `Get*Async` regenerates, **overwrites the stored copy** via `UploadAsync` (file names `id-card.jpg`, `membership-certificate.pdf`), returns `image/jpeg` / `application/pdf`; file names for download: `PSMPE-ID-{MembershipNo}.jpg`, `PSMPE-Certificate-{CertificateNo}.pdf` (sanitised). A failure to store the copy is logged-and-swallowed, the freshly generated bytes are still returned. Photo is read from the member's `UploadKind.Photo` (null if none).
  Controller maps failures exactly as the existing private `ToActionResult(Result)` does (404/409/400 with `{ message }`), success -> `File(bytes, contentType, fileName)`.

- [ ] **Step 1: Write failing integration tests** (names exact): `IdCard_returns_jpeg_for_active_member`; `IdCard_400_for_expired_member`; `IdCard_400_for_pending_member`; `IdCard_404_for_unknown_member`; `IdCard_400_for_unencodable_membership_no`; `Certificate_returns_pdf_when_number_present`; `Certificate_400_with_enter_number_message_for_migrated_member_without_CertificateNo`; `IdCard_still_works_for_migrated_member_without_CertificateNo`; `Download_overwrites_stored_copy` (second call, then `IMemberUploadService.GetAsync(userId, UploadKind.IdCard)` is non-null); `Approve_stores_IdCard_copy_and_certificate_copy`; `Approve_succeeds_even_if_document_generation_throws` (swap the service with one that throws, as `MembersControllerTests` does for other collaborators); `Upload_of_pdf_allowed_for_MembershipCertificate_kind`. Controller `[RequirePermission]` check: add `IdCard_requires_Members_View` following `MembersControllerAuthTests`.
- [ ] **Step 2: Run** `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --filter MembershipDocumentsControllerTests` -> FAIL.
- [ ] **Step 3: Implement** service, DI registration, `PdfAllowedKinds` change, controller endpoints, and the `Approve` hook (inside the existing receipt `try`, after `IssueApprovalReceiptAsync`; separate `try/catch` so a document failure cannot skip the receipt email, and vice versa).
- [ ] **Step 4: Run** the filtered tests -> PASS; then full `dotnet test` for the three test projects -> all green.
- [ ] **Step 5: Commit** `feat: ID card and certificate download endpoints, stored copies on approval`.

### Task 9: Frontend

**Files:**
- Modify: `apps/web/src/core/types/member.ts` (add `certificateNo: string | null`, `legacyMemberClass: string | null` to `Member`), `apps/web/src/core/api/endpoints/memberApi.ts` (`certificateNo` in the update/approve payloads; `downloadIdCard(id)`, `downloadCertificate(id)` using `responseType: 'blob'` like `paymentApi.ts:131`), `apps/web/src/core/pages/MemberFormPage.tsx` (new "Certificate No." text input beside Membership No., state default `''`, sent as `certificateNo: state.certificateNo || null` at the two places `membershipNo` is sent, lines ~177 and ~228), `apps/web/src/integrations/template/components/shared/ApproveApplicationWizard.tsx` (**required** "Certificate No." input beside the membership no. field line ~503, Approve button disabled while blank, passed through `approve(...)`), `apps/web/src/integrations/template/pages/MembersTable.tsx` (in the `view === 'all'` actions, for `member.status === 'Active' && !member.isExpired && member.membershipNo`: an "ID & Certificate" icon button, `LuIdCard`).
- Verification only (no JS test runner exists): `cd apps/web && npm run build && npm run lint`.

**Interfaces:**
- Consumes: Task 8 endpoints. `memberApi.downloadIdCard(id: string): Promise<void>` and `downloadCertificate` trigger a browser download of the blob using the `Content-Disposition` file name (fallback `PSMPE-ID.jpg` / `PSMPE-Certificate.pdf`).
- Row action behaviour: click -> download the ID card; then, if `member.certificateNo` is set, also download the certificate; if not (migrated members until an admin types it), show an info toast "ID card downloaded. Enter a certificate number on the member's edit form to get the certificate." Errors show the server `message` in an error toast (use the toast pattern already used in `MembersTable`/members pages).

- [ ] **Step 1: Implement** the above.
- [ ] **Step 2: Run** `npm run build` -> succeeds, no TypeScript errors; `npm run lint` -> no new errors.
- [ ] **Step 3: Manual check** (record what you saw): run the stack (`run.bat` or docker compose), open Members, edit a member -> enter a certificate number -> Save -> reload shows it; click the row action for an Active member with and without a number; confirm the two files open and look like the mockups. Check an Expired member shows no action.
- [ ] **Step 4: Commit** `feat(web): certificate number field and ID & certificate download`.

### Task 10: Linux fonts, changelog, final verification

**Files:**
- Modify: `src/PSMPE.Portal.WebAPI/Dockerfile` (line ~23: add `fonts-liberation` to the `apt-get install` list), `CHANGELOG.md`
- Create: none

- [ ] **Step 1: Dockerfile + changelog** entry ("Membership ID card (JPEG) and certificate (PDF) downloads; admin-entered certificate number; auto-numbering deferred").
- [ ] **Step 2: Build the Docker image** (`docker compose build` for the API service) and request both endpoints against it with a seeded active member; confirm fonts render (not boxes / DejaVu fallback) by eyeballing both files.
- [ ] **Step 3: Full run:** `dotnet test` for all three test projects and `npm run build` -> all green. Report counts.
- [ ] **Step 4: Backup reminder** (not a code step): before the production deploy that carries migration `AddMemberCertificateNo`, take a full backup with `scripts/backup-production.sh` (database + uploaded images, per the backup SOP).
- [ ] **Step 5: Commit** `chore: Linux fonts for documents, changelog`.

---

## Self-Review (done)

- **Spec coverage:** ID card (T6), certificate (T7), shared class rule / eligibility (T3), `CertificateNo` field + edit/approve entry + uniqueness (T1-2), stored copies at approval and overwrite on download (T8), admin button (T9), settings for signatories/theme (T7, no UI by design), assets (T4), fonts/Docker (T10), non-goals (bulk, back side, self-download, auto-numbering) deliberately absent.
- **Type consistency:** `MemberDto.CertificateNo` / `LegacyMemberClass` (T1) used in T3, T8; `IdCardData` / `CertificateData` defined in T6/T7, built in T8; `GeneratedDocument` defined and consumed in T8 only.
- **Proportion:** generator bodies are not transcribed; they are ported from the approved reference source.
