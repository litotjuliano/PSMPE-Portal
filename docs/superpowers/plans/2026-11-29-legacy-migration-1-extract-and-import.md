# Legacy Migration — Plan 1: Extract, Schema, Import Tool, Email Guards

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Turn the legacy PSMPE directory workbook into a clean, reviewable workbook, and import its confirmed rows into the portal as dormant, unclaimed legacy accounts — without any existing feature emailing them.

**Architecture:** A Node script (`scripts/legacy-import/`) parses the printed-card layout into a flat `PSMPE-legacy-members-clean.xlsx` + `photos/`. The .NET side adds legacy marker columns, a pure Application-layer reader/validator/mapper, an Infrastructure `LegacyImportService` (Identity + EF + file storage), and a `legacy-import` command mode on the existing WebAPI binary so it runs with the same config, database and uploads volume (locally via `dotnet run`, in Docker via `docker compose run backend legacy-import …`). Guards stop bulk/single verification resends, manual verify-email and renewal reminders from touching unclaimed legacy accounts.

**Tech Stack:** Node 24 + `exceljs` + `node:test`; .NET 8, EF Core 8 (Npgsql), ASP.NET Core Identity, ClosedXML (already referenced by Application), xUnit.

**Spec:** `docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md`
**Later plans:** Plan 2 — claim flow (self-claim, assisted activation, `MustChangePassword`, Register redirect). Plan 3 — admin Legacy Records tab (queues, follow-ups, bulk claim emails, validity check, link duplicates, admin guide).

**Git note:** this repo sits on a drive without ownership info. If git reports "dubious ownership", prefix commands with `git -c safe.directory="E:/LitXus System/PSMPE Portal"` (or add it globally once).

**Personal data rule:** the source file, clean workbook, photos and reports live in `scratch/legacy-import/` (already git-ignored via `scratch/`). Never commit them. Test fixtures use invented names only.

---

## File Structure

**Node extract (new, `scripts/legacy-import/`)**
- `package.json` — exceljs dependency, `npm test`.
- `lib/columns.js` — the clean-workbook column list (single source of truth for header names).
- `lib/normalize.js` — pure value parsers: ID cell, name, email, birthdate, licenses, member class.
- `lib/cards.js` — finds cards in a sheet grid and reads their labelled fields.
- `lib/photos.js` — assigns image anchors to cards.
- `lib/rows.js` — card → row, flags, duplicate/Keep handling, chapter list, summary.
- `extract.js` — CLI: read source with exceljs, run the above, write the clean workbook + photos.
- `test/*.test.js` — node:test suites.

**.NET (modified/new)**
- Modify `src/PSMPE.Portal.Domain/Entities/ApplicationUser.cs` — `IsLegacyImport`, `LegacyImportBatch`, `LegacyClaimedAt`.
- Modify `src/PSMPE.Portal.Domain/Entities/Member.cs` — `LegacyFullName`, `LegacyMemberClass`, `LegacyNotes`.
- Create `src/PSMPE.Portal.Infrastructure/Persistence/Configurations/ApplicationUserConfiguration.cs`.
- Modify `src/PSMPE.Portal.Infrastructure/Persistence/Configurations/MemberConfiguration.cs`.
- Generated migration `…_AddLegacyImportFields.cs`.
- Create `src/PSMPE.Portal.Application/LegacyImport/` — `LegacyMemberRow.cs`, `LegacyRowValidator.cs`, `LegacyMemberMapper.cs`, `LegacyWorkbookReader.cs`, `LegacyImportReportWriter.cs`, `ILegacyImportService.cs` (+ option/outcome records).
- Create `src/PSMPE.Portal.Infrastructure/Services/LegacyImportService.cs`; register in `DependencyInjection.cs`.
- Create `src/PSMPE.Portal.WebAPI/Commands/LegacyImportCommand.cs`; hook in `Program.cs`.
- Modify `src/PSMPE.Portal.WebAPI/Controllers/AdminController.cs` — three guards.
- Modify `src/PSMPE.Portal.Infrastructure/Services/MembershipLifecycleService.cs` — reminder guard.
- Tests: `tests/PSMPE.Portal.Application.UnitTests/LegacyImport/*`, `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/*`, additions to `Admin/AdminControllerTests.cs` and `Infrastructure.UnitTests/Services/MembershipLifecycleServiceTests.cs`.
- Docs: `docs/legacy-import-runbook.md`; spec amendments.

---

## Part A — Extract script (Node)

### Task 1: Scaffold the extract package and parse ID cells

**Files:**
- Create: `scripts/legacy-import/package.json`
- Create: `scripts/legacy-import/lib/normalize.js`
- Test: `scripts/legacy-import/test/normalize.test.js`

- [ ] **Step 1: Create the package**

`scripts/legacy-import/package.json`:
```json
{
  "name": "psmpe-legacy-import",
  "private": true,
  "type": "commonjs",
  "scripts": {
    "test": "node --test test/",
    "extract": "node extract.js"
  },
  "dependencies": {
    "exceljs": "^4.4.0"
  }
}
```

Run: `cd scripts/legacy-import && npm install`
Expected: `added N packages`, a `package-lock.json` appears (commit it; `node_modules/` is already git-ignored).

- [ ] **Step 2: Write the failing test**

`scripts/legacy-import/test/normalize.test.js`:
```js
const test = require('node:test');
const assert = require('node:assert/strict');
const n = require('../lib/normalize');

test('parseIdCell: spaced id with join date', () => {
  assert.deepEqual(n.parseIdCell('PE 0565 3/6/17'), { membershipNo: 'PE0565', joinedOn: '2017-03-06' });
});

test('parseIdCell: compact id, 4-digit year, extra spaces', () => {
  assert.deepEqual(n.parseIdCell('PE1184  05/24/2024'), { membershipNo: 'PE1184', joinedOn: '2024-05-24' });
});

test('parseIdCell: id only, short number is zero-padded', () => {
  assert.deepEqual(n.parseIdCell('PE 15'), { membershipNo: 'PE0015', joinedOn: '' });
});

test('parseIdCell: blank or junk', () => {
  assert.deepEqual(n.parseIdCell(''), { membershipNo: '', joinedOn: '' });
  assert.deepEqual(n.parseIdCell('N/A'), { membershipNo: '', joinedOn: '' });
});
```

- [ ] **Step 3: Run test to verify it fails**

Run: `cd scripts/legacy-import && npm test`
Expected: FAIL — `Cannot find module '../lib/normalize'`.

- [ ] **Step 4: Write minimal implementation**

`scripts/legacy-import/lib/normalize.js`:
```js
'use strict';

const pad2 = (x) => String(x).padStart(2, '0');

function isoDate(year, month, day) {
  const d = new Date(Date.UTC(year, month - 1, day));
  if (d.getUTCFullYear() !== year || d.getUTCMonth() !== month - 1 || d.getUTCDate() !== day) return '';
  return `${year}-${pad2(month)}-${pad2(day)}`;
}

function expandYear(y) {
  const n = Number(y);
  if (String(y).length === 4) return n;
  return n <= 30 ? 2000 + n : 1900 + n;
}

/** "PE 0565 3/6/17" -> { membershipNo: "PE0565", joinedOn: "2017-03-06" } (dates are M/D/Y). */
function parseIdCell(raw) {
  const s = String(raw ?? '').trim();
  const id = s.match(/P\.?\s*E\.?\s*-?\s*(\d{1,4})\b/i);
  if (!id) return { membershipNo: '', joinedOn: '' };
  const membershipNo = 'PE' + id[1].padStart(4, '0');
  const rest = s.slice(id.index + id[0].length);
  const d = rest.match(/(\d{1,2})\/(\d{1,2})\/(\d{2,4})/);
  const joinedOn = d ? isoDate(expandYear(d[3]), Number(d[1]), Number(d[2])) : '';
  return { membershipNo, joinedOn };
}

module.exports = { isoDate, expandYear, parseIdCell };
```

- [ ] **Step 5: Run test to verify it passes**

Run: `cd scripts/legacy-import && npm test`
Expected: PASS (4 tests).

- [ ] **Step 6: Commit**

```bash
git add scripts/legacy-import/package.json scripts/legacy-import/package-lock.json scripts/legacy-import/lib/normalize.js scripts/legacy-import/test/normalize.test.js
git commit -m "feat(legacy-import): scaffold extract package with ID cell parser"
```

---

### Task 2: Email normalization

**Files:**
- Modify: `scripts/legacy-import/lib/normalize.js`
- Test: `scripts/legacy-import/test/normalize.test.js`

- [ ] **Step 1: Write the failing test** (append)

```js
test('normalizeEmail: lowercases and trims', () => {
  assert.deepEqual(n.normalizeEmail('  Juan.DelaCruz@Yahoo.com '), { asListed: 'Juan.DelaCruz@Yahoo.com', email: 'juan.delacruz@yahoo.com' });
});

test('normalizeEmail: repairs hyperlink-style values', () => {
  assert.equal(n.normalizeEmail('http://www.someone_x@yahoo.com/').email, 'someone_x@yahoo.com');
  assert.equal(n.normalizeEmail('mailto:a.b@gmail.com').email, 'a.b@gmail.com');
});

test('normalizeEmail: takes the first of several', () => {
  assert.equal(n.normalizeEmail('first@gmail.com / second@yahoo.com').email, 'first@gmail.com');
});

test('normalizeEmail: invalid stays empty but keeps asListed', () => {
  assert.deepEqual(n.normalizeEmail('juan at yahoo'), { asListed: 'juan at yahoo', email: '' });
  assert.deepEqual(n.normalizeEmail(''), { asListed: '', email: '' });
});
```

- [ ] **Step 2: Run test to verify it fails**

Run: `cd scripts/legacy-import && npm test`
Expected: FAIL — `n.normalizeEmail is not a function`.

- [ ] **Step 3: Implement** (add to `normalize.js`, export it)

```js
const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

function normalizeEmail(raw) {
  const asListed = String(raw ?? '').trim();
  let s = asListed
    .replace(/^mailto:/i, '')
    .replace(/^https?:\/\//i, '')
    .replace(/^www\./i, '')
    .replace(/\/+$/, '');
  s = (s.split(/[\s/;,]+/).find((t) => t.includes('@')) || '').toLowerCase();
  return { asListed, email: EMAIL_RE.test(s) ? s : '' };
}
```
Update the export line: `module.exports = { isoDate, expandYear, parseIdCell, normalizeEmail };`

- [ ] **Step 4: Run test to verify it passes**

Run: `cd scripts/legacy-import && npm test`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add scripts/legacy-import/lib/normalize.js scripts/legacy-import/test/normalize.test.js
git commit -m "feat(legacy-import): normalize and repair legacy emails"
```

---

### Task 3: Name parsing (safe split only)

Split only when the name matches `SURNAME, GIVEN NAMES M.` (optionally with a suffix). Everything else keeps the split fields empty. Deceased markers and trailing notes are removed into their own fields first.

**Files:**
- Modify: `scripts/legacy-import/lib/normalize.js`
- Test: `scripts/legacy-import/test/normalize.test.js`

- [ ] **Step 1: Write the failing test** (append)

```js
test('parseName: clean pattern splits and title-cases', () => {
  const r = n.parseName('SANTOS, MARIA CLARA B.');
  assert.equal(r.fullNameAsListed, 'SANTOS, MARIA CLARA B.');
  assert.equal(r.lastName, 'Santos');
  assert.equal(r.firstName, 'Maria Clara');
  assert.equal(r.middleInitial, 'B.');
  assert.equal(r.suffix, '');
  assert.equal(r.deceased, false);
});

test('parseName: multi-word surname', () => {
  const r = n.parseName('DELA CRUZ, JUAN P.');
  assert.equal(r.lastName, 'Dela Cruz');
  assert.equal(r.firstName, 'Juan');
});

test('parseName: suffix in surname part or given part', () => {
  const a = n.parseName('REYES JR., PEDRO L.');
  assert.equal(a.lastName, 'Reyes'); assert.equal(a.suffix, 'Jr.'); assert.equal(a.firstName, 'Pedro');
  const b = n.parseName('REYES, JR. PEDRO L.');
  assert.equal(b.lastName, 'Reyes'); assert.equal(b.suffix, 'Jr.'); assert.equal(b.firstName, 'Pedro');
});

test('parseName: deceased markers are removed and recorded', () => {
  const a = n.parseName('SANTOS, JOSE R. (+) 9/29/12');
  assert.equal(a.deceased, true); assert.equal(a.deceasedOn, '9/29/12'); assert.equal(a.lastName, 'Santos');
  const b = n.parseName('SANTOS JR., JOSE R. + 9/25/15');
  assert.equal(b.deceased, true); assert.equal(b.deceasedOn, '9/25/15'); assert.equal(b.suffix, 'Jr.');
  const c = n.parseName('SANTOS, JOSE R.  (\u2020)');
  assert.equal(c.deceased, true); assert.equal(c.deceasedOn, '');
  const d = n.parseName('SANTOS, JOSE  (deceased Feb. 2012)');
  assert.equal(d.deceased, true); assert.equal(d.deceasedOn, 'Feb. 2012');
});

test('parseName: trailing suffix is a suffix, not a note', () => {
  const r = n.parseName('REYES, PEDRO L. JR.');
  assert.equal(r.suffix, 'Jr.'); assert.equal(r.nameNote, ''); assert.equal(r.middleInitial, 'L.');
});

test('parseName: trailing note after a clean name goes to nameNote', () => {
  const r = n.parseName('SANTOS, JOSE R. ABROAD JAN. 24, 2014');
  assert.equal(r.lastName, 'Santos'); assert.equal(r.middleInitial, 'R.');
  assert.equal(r.nameNote, 'ABROAD JAN. 24, 2014');
});

test('parseName: ambiguous names are not split', () => {
  for (const raw of ['SANTOS, JUAN DE VERA', 'SANTOS, JUAN', 'SANTOS JUAN P.', 'SANTOS, JUAN, P.']) {
    const r = n.parseName(raw);
    assert.equal(r.lastName, '', raw); assert.equal(r.firstName, '', raw); assert.equal(r.middleInitial, '', raw);
    assert.equal(r.fullNameAsListed, raw);
  }
});
```

- [ ] **Step 2: Run test to verify it fails**

Run: `cd scripts/legacy-import && npm test`
Expected: FAIL — `n.parseName is not a function`.

- [ ] **Step 3: Implement** (add to `normalize.js`, export `parseName`)

```js
const SUFFIX_RE = /^(JR|SR|II|III|IV|V)\.?$/i;

function titleCase(s) {
  return s.toLowerCase().replace(/(^|[\s\-'])([a-zñ])/g, (m, p, c) => p + c.toUpperCase());
}

function formatSuffix(s) {
  const u = s.replace(/\./g, '').toUpperCase();
  return u === 'JR' ? 'Jr.' : u === 'SR' ? 'Sr.' : u;
}

const DECEASED_PATTERNS = [
  /\(\s*(?:\+|\u2020)\s*\)\s*(\d{1,2}\/\d{1,2}\/\d{2,4})?/, // "(+) 9/29/12", "(†)"
  /\(\s*deceased\s*([^)]*)\)/i,                           // "(deceased Feb. 2012)"
  /\s\+\s*(\d{1,2}\/\d{1,2}\/\d{2,4})\s*$/,                // "+ 9/25/15"
];

const NAME_PART = "[A-ZÑ][A-ZÑ'.\\- ]*?";
const CLEAN_RE = new RegExp(`^(${NAME_PART}),\\s*(${NAME_PART})\\s+([A-ZÑ])\\.?$`, 'i');
const CLEAN_WITH_NOTE_RE = new RegExp(`^(${NAME_PART},\\s*${NAME_PART}\\s+[A-ZÑ]\\.)\\s+(.+)$`, 'i');

function parseName(raw) {
  const fullNameAsListed = String(raw ?? '').replace(/\s+/g, ' ').trim();
  const out = {
    fullNameAsListed, lastName: '', firstName: '', middleInitial: '', suffix: '',
    nameNote: '', deceased: false, deceasedOn: '',
  };

  let s = fullNameAsListed;
  for (const re of DECEASED_PATTERNS) {
    const m = s.match(re);
    if (m) {
      out.deceased = true;
      out.deceasedOn = (m[1] || '').trim();
      s = (s.slice(0, m.index) + s.slice(m.index + m[0].length)).trim();
    }
  }

  // Suffix in the surname part ("REYES JR., PEDRO L."), at the start of the given part
  // ("REYES, JR. PEDRO L.") or at the very end ("REYES, PEDRO L. JR."). Handled before note
  // extraction so a trailing suffix is not mistaken for a note.
  let suffix = '';
  s = s.replace(/^([^,]+?)\s+(JR|SR|II|III|IV|V)\.?\s*,/i, (m, sur, suf) => { suffix = suf; return `${sur},`; });
  s = s.replace(/,\s*(JR|SR|II|III|IV|V)\.?\s+/i, (m, suf) => { suffix = suffix || suf; return ', '; });
  s = s.replace(/\s+(JR|SR|II|III|IV)\.?$/i, (m, suf) => { suffix = suffix || suf; return ''; });

  const noted = s.match(CLEAN_WITH_NOTE_RE);
  if (noted) {
    s = noted[1];
    out.nameNote = noted[2].trim();
  }

  const m = s.match(CLEAN_RE);
  if (!m || (s.match(/,/g) || []).length !== 1) return out;

  const given = m[2].trim();
  if (given.split(/\s+/).some((w) => SUFFIX_RE.test(w))) return out;

  out.lastName = titleCase(m[1].trim());
  out.firstName = titleCase(given);
  out.middleInitial = `${m[3].toUpperCase()}.`;
  out.suffix = suffix ? formatSuffix(suffix) : '';
  return out;
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `cd scripts/legacy-import && npm test`
Expected: PASS. If `SANTOS, JUAN DE VERA` splits, check that `CLEAN_RE` requires a single-letter middle initial at the end — it must stay unsplit.

- [ ] **Step 5: Commit**

```bash
git add scripts/legacy-import/lib/normalize.js scripts/legacy-import/test/normalize.test.js
git commit -m "feat(legacy-import): safe name split with deceased and note extraction"
```

---

### Task 4: Birthdate, licenses and member class

**Files:**
- Modify: `scripts/legacy-import/lib/normalize.js`
- Test: `scripts/legacy-import/test/normalize.test.js`

- [ ] **Step 1: Write the failing test** (append)

```js
test('parseBirthdate: Excel serial number, numeric string, Date and text', () => {
  assert.equal(n.parseBirthdate(23836), '1965-04-04');
  assert.equal(n.parseBirthdate('23836'), '1965-04-04');
  assert.equal(n.parseBirthdate(new Date(Date.UTC(1978, 4, 21))), '1978-05-21');
  assert.equal(n.parseBirthdate('MAY. 21, 1978'), '1978-05-21');
  assert.equal(n.parseBirthdate('SEPT. 22, 1991'), '1991-09-22');
  assert.equal(n.parseBirthdate('MARCH. 28, 1989'), '1989-03-28');
  assert.equal(n.parseBirthdate('5/21/1978'), '1978-05-21');
});

test('parseBirthdate: unreadable or blank gives empty', () => {
  assert.equal(n.parseBirthdate('sometime in 1970'), '');
  assert.equal(n.parseBirthdate(''), '');
  assert.equal(n.parseBirthdate(null), '');
});

test('pairLicenses: RMP number picked by position, rest kept', () => {
  assert.deepEqual(n.pairLicenses('RMP/ME', '9952/57419'), { prcLicenseNo: '9952', otherLicenses: 'ME 57419' });
  assert.deepEqual(n.pairLicenses('CE/RMP', '111/222'), { prcLicenseNo: '222', otherLicenses: 'CE 111' });
  assert.deepEqual(n.pairLicenses('RMP/ ARCH.', '3112/19179'), { prcLicenseNo: '3112', otherLicenses: 'ARCH 19179' });
});

test('pairLicenses: no RMP, or counts that do not line up', () => {
  assert.deepEqual(n.pairLicenses('ME', '38827'), { prcLicenseNo: '', otherLicenses: 'ME 38827' });
  assert.deepEqual(n.pairLicenses('RMP/CE/SE', '1766'), { prcLicenseNo: '1766', otherLicenses: 'CE; SE' });
  assert.deepEqual(n.pairLicenses('', ''), { prcLicenseNo: '', otherLicenses: '' });
});

test('normalizeMemberClass', () => {
  assert.equal(n.normalizeMemberClass('FM'), 'Full');
  assert.equal(n.normalizeMemberClass('FULL MEMBER - '), 'Full');
  assert.equal(n.normalizeMemberClass('MEMBER 4/1/11'), 'Member');
  assert.equal(n.normalizeMemberClass('AM'), 'Associate');
  assert.equal(n.normalizeMemberClass('ASSOCIATE MEMBER-'), 'Associate');
  assert.equal(n.normalizeMemberClass('AFFILIATE-'), 'Affiliate');
  assert.equal(n.normalizeMemberClass('SPECIAL MEMBER-'), 'Special');
  assert.equal(n.normalizeMemberClass('STUDENT'), 'Student');
  assert.equal(n.normalizeMemberClass('Chairman BOMP'), '');
});
```

- [ ] **Step 2: Run test to verify it fails**

Run: `cd scripts/legacy-import && npm test`
Expected: FAIL — `n.parseBirthdate is not a function`.

- [ ] **Step 3: Implement** (add to `normalize.js`; export `parseBirthdate`, `pairLicenses`, `normalizeMemberClass`)

```js
const MONTHS = { JAN: 1, FEB: 2, MAR: 3, APR: 4, MAY: 5, JUN: 6, JUL: 7, AUG: 8, SEP: 9, OCT: 10, NOV: 11, DEC: 12 };

function fromExcelSerial(serial) {
  const d = new Date(Date.UTC(1899, 11, 30) + Math.round(serial) * 86400000);
  return isoDate(d.getUTCFullYear(), d.getUTCMonth() + 1, d.getUTCDate());
}

function parseBirthdate(v) {
  if (v === null || v === undefined || v === '') return '';
  if (v instanceof Date) return isoDate(v.getUTCFullYear(), v.getUTCMonth() + 1, v.getUTCDate());
  if (typeof v === 'number') return fromExcelSerial(v);
  const s = String(v).trim();
  if (/^\d{4,5}$/.test(s)) return fromExcelSerial(Number(s));
  const text = s.match(/^([A-Z]{3})[A-Z]*\.?\s*(\d{1,2}),?\s*(\d{4})$/i);
  if (text && MONTHS[text[1].toUpperCase()]) return isoDate(Number(text[3]), MONTHS[text[1].toUpperCase()], Number(text[2]));
  const mdy = s.match(/^(\d{1,2})\/(\d{1,2})\/(\d{2,4})$/);
  if (mdy) return isoDate(expandYear(mdy[3]), Number(mdy[1]), Number(mdy[2]));
  return '';
}

function splitTokens(s) {
  return String(s ?? '').split('/').map((t) => t.trim().replace(/\.+$/, '')).filter(Boolean);
}

function pairLicenses(licenses, prcNos) {
  const names = splitTokens(licenses).map((t) => t.toUpperCase());
  const nums = splitTokens(prcNos);
  const rmpIndex = names.indexOf('RMP');
  const aligned = names.length === nums.length;

  let prcLicenseNo = '';
  if (rmpIndex >= 0) {
    if (aligned) prcLicenseNo = nums[rmpIndex];
    else if (rmpIndex === 0 && nums.length >= 1) prcLicenseNo = nums[0];
  }

  const others = [];
  names.forEach((name, i) => {
    if (i === rmpIndex) return;
    others.push(aligned ? `${name} ${nums[i]}` : name);
  });
  if (rmpIndex < 0 && !aligned && nums.length) others.push(`PRC No. ${nums.join('/')}`);
  return { prcLicenseNo, otherLicenses: others.join('; ') };
}

function normalizeMemberClass(position) {
  const s = String(position ?? '').toUpperCase().replace(/[\d/()\-]+/g, ' ').replace(/\s+/g, ' ').trim();
  if (/\bSTUDENT\b/.test(s)) return 'Student';
  if (/\bSPECIAL\b/.test(s)) return 'Special';
  if (/\bAFFILIATE\b/.test(s)) return 'Affiliate';
  if (/\bASSOCIATE\b/.test(s) || /^AM\b/.test(s)) return 'Associate';
  if (/^FM\b/.test(s) || /\bFULL\b/.test(s)) return 'Full';
  if (/^MEMBER\b/.test(s)) return 'Member';
  return '';
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `cd scripts/legacy-import && npm test`
Expected: PASS. (Serial 23836 = 1965-04-04 because Excel's day 0 is 1899-12-30.)

- [ ] **Step 5: Commit**

```bash
git add scripts/legacy-import/lib/normalize.js scripts/legacy-import/test/normalize.test.js
git commit -m "feat(legacy-import): parse birthdates, RMP license pairing, member class"
```

---

### Task 5: Find cards in a sheet grid

A grid is a `Map` from `"row,col"` (1-based) to the raw cell value. Cards start at an `I.D.NO.` label; the name is the first non-label text 1–3 rows above in the same column; values sit between the label column and the next card's label column.

**Files:**
- Create: `scripts/legacy-import/lib/cards.js`
- Test: `scripts/legacy-import/test/cards.test.js`

- [ ] **Step 1: Write the failing test**

`scripts/legacy-import/test/cards.test.js`:
```js
const test = require('node:test');
const assert = require('node:assert/strict');
const { parseCards } = require('../lib/cards');

function grid(cells) {
  const g = new Map();
  for (const [r, c, v] of cells) g.set(`${r},${c}`, v);
  return g;
}

// Two cards side by side: labels in col 1 and col 4, values in col 3 and col 6 (col 2/5 hold ":").
const twoCards = grid([
  [1, 1, 'SANTOS, JUAN P.'], [1, 4, 'REYES, ANA M.'],
  [2, 1, 'I.D.NO.'], [2, 2, ':'], [2, 3, 'PE 0001'], [2, 4, 'I.D.NO.'], [2, 5, ':'], [2, 6, 'PE 0002 3/6/17'],
  [3, 1, 'Position  '], [3, 3, 'FM'], [3, 4, 'Position'], [3, 6, 'AM'],
  [4, 1, 'Address   (res)'], [4, 3, '12 Mabini St.'], [4, 4, 'Address   (res)'], [4, 6, 'Blk 1 Lot 2'],
  [5, 1, 'SORSOGON 4700'], // stray text in the label column = continuation of the address, not a new card
  [5, 6, 'Naga City'],
  [6, 1, 'Birthday    '], [6, 3, 23836], [6, 4, 'Birthday'], [6, 6, 'MAY. 21, 1978'],
  [8, 1, 'E-mail Add.'], [8, 3, 'juan@example.com'], [8, 4, 'E-mail Add.'],
  [10, 1, 'CRUZ, PEDRO L.'],
  [11, 1, 'I.D.NO.'], [11, 3, 'PE 0003'],
]);

test('parseCards finds every card with name, id and fields', () => {
  const cards = parseCards(twoCards, 'main');
  assert.equal(cards.length, 3);
  const [a, b, c] = cards;
  assert.equal(a.nameRaw, 'SANTOS, JUAN P.'); assert.equal(a.idRaw, 'PE 0001');
  assert.equal(a.fields.position, 'FM');
  assert.equal(a.fields.residence, '12 Mabini St., SORSOGON 4700');
  assert.equal(a.raw.birthday, 23836);
  assert.equal(a.fields.email, 'juan@example.com');
  assert.equal(b.nameRaw, 'REYES, ANA M.'); assert.equal(b.idRaw, 'PE 0002 3/6/17');
  assert.equal(b.fields.residence, 'Blk 1 Lot 2, Naga City');
  assert.equal(b.fields.email ?? '', '');
  assert.equal(c.nameRaw, 'CRUZ, PEDRO L.');
  assert.deepEqual([a.sheet, a.row, a.col], ['main', 2, 1]);
});

test('parseCards skips blank template cards', () => {
  const g = grid([[2, 1, 'I.D.NO.'], [3, 1, 'Position']]);
  assert.equal(parseCards(g, 's').length, 0);
});
```

- [ ] **Step 2: Run test to verify it fails**

Run: `cd scripts/legacy-import && npm test`
Expected: FAIL — `Cannot find module '../lib/cards'`.

- [ ] **Step 3: Implement**

`scripts/legacy-import/lib/cards.js`:
```js
'use strict';

const LABELS = [
  [/^I\.?D\.?\s*NO/i, 'id'],
  [/^Position/i, 'position'],
  [/^Licen/i, 'licenses'],
  [/^PRC/i, 'prcNo'],
  [/^Chapter/i, 'chapter'],
  [/^Address\s*\(res/i, 'residence'],
  [/^Address\s*\(off/i, 'office'],
  [/^Birth/i, 'birthday'],
  [/^Tel/i, 'telRes'],
  [/^(Ofc|\(Off)/i, 'ofc'],
  [/^Fax/i, 'fax'],
  [/^Cell/i, 'cell'],
  [/^E-?\s*mail/i, 'email'],
  [/^YM/i, 'ym'],
];

function text(v) {
  if (v === null || v === undefined) return '';
  if (v instanceof Date) return v.toISOString().slice(0, 10);
  if (typeof v === 'object') {
    if (Array.isArray(v.richText)) return v.richText.map((t) => t.text).join('').trim();
    if (v.text !== undefined) return text(v.text);
    if (v.result !== undefined) return text(v.result);
    return '';
  }
  return String(v).replace(/\s+/g, ' ').trim();
}

function labelOf(v) {
  const t = text(v);
  for (const [re, key] of LABELS) if (re.test(t)) return key;
  return null;
}

function parseCards(grid, sheetName) {
  const get = (r, c) => grid.get(`${r},${c}`);
  const idCells = [];
  for (const [key, v] of grid) {
    if (labelOf(v) === 'id') {
      const [r, c] = key.split(',').map(Number);
      idCells.push([r, c]);
    }
  }
  const labelCols = [...new Set(idCells.map(([, c]) => c))].sort((a, b) => a - b);
  const nextLabelCol = (c) => labelCols.find((x) => x > c) ?? c + 3;

  function valueAt(r, c) {
    const parts = [];
    for (let cc = c + 1; cc < nextLabelCol(c); cc++) {
      const t = text(get(r, cc));
      if (t && t !== ':') parts.push(t);
    }
    return parts.join(' ');
  }
  function rawValueAt(r, c) {
    for (let cc = c + 1; cc < nextLabelCol(c); cc++) {
      const v = get(r, cc);
      if (text(v) && text(v) !== ':') return v;
    }
    return undefined;
  }
  const hasIdBelow = (r, c) => [1, 2, 3].some((d) => labelOf(get(r + d, c)) === 'id');

  const cards = [];
  for (const [idRow, c] of idCells.sort((a, b) => a[0] - b[0] || a[1] - b[1])) {
    let nameRaw = '';
    for (const d of [1, 2, 3]) {
      const t = text(get(idRow - d, c));
      if (t && !labelOf(t)) { nameRaw = t; break; }
      if (labelOf(t)) break;
    }
    const idRaw = valueAt(idRow, c);
    const fields = {};
    const raw = {};
    let current = null;
    for (let r = idRow + 1; r <= idRow + 25; r++) {
      const labelText = text(get(r, c));
      const key = labelOf(labelText);
      if (key === 'id') break;
      if (labelText && !key && hasIdBelow(r, c)) break; // next card's name
      const value = valueAt(r, c);
      if (key) {
        current = key;
        fields[key] = value;
        raw[key] = rawValueAt(r, c);
        continue;
      }
      const extra = [labelText, value].filter(Boolean).join(' ');
      if (current && extra) fields[current] = [fields[current], extra].filter(Boolean).join(', ');
    }
    if (!nameRaw && !idRaw) continue; // blank template
    cards.push({ sheet: sheetName, row: idRow, col: c, nameRow: idRow - 1, nameRaw, idRaw, fields, raw });
  }
  return cards;
}

module.exports = { parseCards, text, labelOf };
```

- [ ] **Step 4: Run test to verify it passes**

Run: `cd scripts/legacy-import && npm test`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add scripts/legacy-import/lib/cards.js scripts/legacy-import/test/cards.test.js
git commit -m "feat(legacy-import): parse directory cards from a sheet grid"
```

---

### Task 6: Assign photos to cards

In the real file every photo is a one-cell anchor sitting inside a card's column band, a few rows below that card's name. Rule: a photo belongs to the card on the same sheet whose `col <= anchorCol < col + 3` and whose `row` (I.D.NO. row) is the largest one `<= anchorRow + 1`.

**Files:**
- Create: `scripts/legacy-import/lib/photos.js`
- Test: `scripts/legacy-import/test/photos.test.js`

- [ ] **Step 1: Write the failing test**

`scripts/legacy-import/test/photos.test.js`:
```js
const test = require('node:test');
const assert = require('node:assert/strict');
const { assignPhotos } = require('../lib/photos');

const cards = [
  { sheet: 's', row: 3, col: 1 }, { sheet: 's', row: 3, col: 4 },
  { sheet: 's', row: 24, col: 1 }, { sheet: 's', row: 24, col: 4 },
];

test('assignPhotos picks the card in the same column band and nearest block above', () => {
  const result = assignPhotos(cards, [
    { sheet: 's', row: 15, col: 3, imageId: 'a' },
    { sheet: 's', row: 34, col: 6, imageId: 'b' },
  ]);
  assert.equal(result.get('a'), cards[0]);
  assert.equal(result.get('b'), cards[3]);
});

test('assignPhotos ignores anchors with no card', () => {
  const result = assignPhotos(cards, [{ sheet: 's', row: 1, col: 30, imageId: 'x' }]);
  assert.equal(result.has('x'), false);
});
```

- [ ] **Step 2: Run test to verify it fails**

Run: `cd scripts/legacy-import && npm test`
Expected: FAIL — `Cannot find module '../lib/photos'`.

- [ ] **Step 3: Implement**

`scripts/legacy-import/lib/photos.js`:
```js
'use strict';

/** @returns {Map<imageId, card>} */
function assignPhotos(cards, anchors) {
  const result = new Map();
  for (const a of anchors) {
    let best = null;
    for (const card of cards) {
      if (card.sheet !== a.sheet) continue;
      if (a.col < card.col || a.col >= card.col + 3) continue;
      if (card.row > a.row + 1) continue;
      if (!best || card.row > best.row) best = card;
    }
    if (best) result.set(a.imageId, best);
  }
  return result;
}

module.exports = { assignPhotos };
```

- [ ] **Step 4: Run test to verify it passes**

Run: `cd scripts/legacy-import && npm test`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add scripts/legacy-import/lib/photos.js scripts/legacy-import/test/photos.test.js
git commit -m "feat(legacy-import): assign embedded photos to cards"
```

---

### Task 7: Rows, flags, duplicates, chapters, summary

Duplicate rule (refines the spec, following the "duplicates are pending admin review" decision): when a PE number repeats and **all** versions have the same normalized name, the most complete version gets `Keep = Y` (it's the same person on two sheets). When the names differ, **no** version gets `Keep` — the group blocks until an admin chooses.

**Files:**
- Create: `scripts/legacy-import/lib/columns.js`
- Create: `scripts/legacy-import/lib/rows.js`
- Test: `scripts/legacy-import/test/rows.test.js`

- [ ] **Step 1: Create the column list**

`scripts/legacy-import/lib/columns.js`:
```js
'use strict';

/** Header names of the Members tab. The .NET LegacyWorkbookReader reads these exact names. */
module.exports = [
  'MembershipNo', 'JoinedOn', 'FullNameAsListed', 'LastName', 'FirstName', 'MiddleInitial', 'Suffix',
  'NameNote', 'Deceased', 'DeceasedOn', 'EmailAsListed', 'Email', 'Mobile', 'HousePhone', 'OfficePhone',
  'Fax', 'BirthdateAsListed', 'Birthdate', 'PrcLicenseNo', 'OtherLicenses', 'MemberClass',
  'ResidenceAddress', 'OfficeAddress', 'ChapterRaw', 'Status', 'RenewalDueDate', 'Photo', 'Keep',
  'SourceSheet', 'SourceRow', 'Flags',
];
```

- [ ] **Step 2: Write the failing test**

`scripts/legacy-import/test/rows.test.js`:
```js
const test = require('node:test');
const assert = require('node:assert/strict');
const { cardToRow, finalizeRows, BLOCKING } = require('../lib/rows');

const card = (over = {}) => ({
  sheet: 'main', row: 2, col: 1,
  nameRaw: 'SANTOS, JUAN P.', idRaw: 'PE 0001 3/6/17',
  fields: { position: 'FM', licenses: 'RMP/CE', prcNo: '1234/5678', chapter: 'Naga', residence: '12 Mabini St., Naga City',
            office: '', ofc: '', telRes: '', fax: '', cell: '0917-0000000', email: 'juan@example.com', ...(over.fields || {}) },
  raw: { birthday: 'MAY. 21, 1978', ...(over.raw || {}) },
  ...over,
});

test('cardToRow maps every column', () => {
  const r = cardToRow(card());
  assert.equal(r.MembershipNo, 'PE0001');
  assert.equal(r.JoinedOn, '2017-03-06');
  assert.equal(r.LastName, 'Santos');
  assert.equal(r.Email, 'juan@example.com');
  assert.equal(r.Birthdate, '1978-05-21');
  assert.equal(r.BirthdateAsListed, 'MAY. 21, 1978');
  assert.equal(r.PrcLicenseNo, '1234');
  assert.equal(r.OtherLicenses, 'CE 5678');
  assert.equal(r.MemberClass, 'Full');
  assert.equal(r.Status, 'Expired');
  assert.equal(r.SourceSheet, 'main');
  assert.equal(r.SourceRow, '2');
});

test('deceased cards default to Deactivated', () => {
  const r = cardToRow(card({ nameRaw: 'SANTOS, JUAN P. (+) 1/2/15' }));
  assert.equal(r.Deceased, 'Y');
  assert.equal(r.Status, 'Deactivated');
});

test('finalizeRows flags blocking and warning problems', () => {
  const rows = finalizeRows([
    cardToRow(card({ nameRaw: 'SANTOS, JUAN DE VERA', idRaw: 'PE 0002' })),
    cardToRow(card({ idRaw: 'PE 0003', fields: { email: 'not an email' } })),
    cardToRow(card({ idRaw: 'PE 0004', raw: { birthday: 'someday' }, fields: { email: '', licenses: 'ME', prcNo: '1' } })),
  ]);
  const flags = (no) => rows.find((r) => r.MembershipNo === no).Flags.split(',');
  assert.ok(flags('PE0002').includes('NAME_CHECK'));
  assert.ok(flags('PE0003').includes('BAD_EMAIL'));
  assert.ok(flags('PE0004').includes('BAD_BIRTHDATE'));
  assert.ok(flags('PE0004').includes('NO_EMAIL'));
  assert.ok(flags('PE0004').includes('NO_RMP'));
  assert.ok(BLOCKING.has('NAME_CHECK') && !BLOCKING.has('NO_EMAIL'));
});

test('same person on two sheets: most complete version kept', () => {
  const thin = cardToRow(card({ sheet: 'other', fields: { residence: '', cell: '' } }));
  const full = cardToRow(card());
  const rows = finalizeRows([thin, full]);
  assert.equal(rows.find((r) => r.SourceSheet === 'main').Keep, 'Y');
  assert.equal(rows.find((r) => r.SourceSheet === 'other').Keep, '');
});

test('different people sharing a PE number: nobody kept, all flagged', () => {
  const rows = finalizeRows([cardToRow(card()), cardToRow(card({ nameRaw: 'REYES, ANA M.', fields: { email: 'ana@example.com' } }))]);
  assert.ok(rows.every((r) => r.Keep === ''));
  assert.ok(rows.every((r) => r.Flags.split(',').includes('DUP_ID')));
});

test('two kept rows with the same email are both flagged', () => {
  const rows = finalizeRows([cardToRow(card()), cardToRow(card({ idRaw: 'PE 0009', nameRaw: 'REYES, ANA M.' }))]);
  assert.ok(rows.every((r) => r.Flags.split(',').includes('DUP_EMAIL')));
});
```

- [ ] **Step 3: Run test to verify it fails**

Run: `cd scripts/legacy-import && npm test`
Expected: FAIL — `Cannot find module '../lib/rows'`.

- [ ] **Step 4: Implement**

`scripts/legacy-import/lib/rows.js`:
```js
'use strict';

const n = require('./normalize');
const { text } = require('./cards');

const BLOCKING = new Set(['MISSING_ID', 'NAME_CHECK', 'BAD_EMAIL', 'BAD_BIRTHDATE', 'DUP_ID', 'DUP_EMAIL', 'ACTIVE_NO_DATE']);
const COMPLETENESS_FIELDS = ['Email', 'Birthdate', 'Mobile', 'ResidenceAddress', 'PrcLicenseNo', 'ChapterRaw', 'OfficeAddress', 'HousePhone', 'Photo'];

function cardToRow(card) {
  const f = card.fields;
  const id = n.parseIdCell(card.idRaw);
  const name = n.parseName(card.nameRaw);
  const email = n.normalizeEmail(f.email);
  const birthRaw = card.raw.birthday;
  const lic = n.pairLicenses(f.licenses, f.prcNo);
  return {
    MembershipNo: id.membershipNo,
    JoinedOn: id.joinedOn,
    FullNameAsListed: name.fullNameAsListed,
    LastName: name.lastName,
    FirstName: name.firstName,
    MiddleInitial: name.middleInitial,
    Suffix: name.suffix,
    NameNote: name.nameNote,
    Deceased: name.deceased ? 'Y' : '',
    DeceasedOn: name.deceasedOn,
    EmailAsListed: email.asListed,
    Email: email.email,
    Mobile: f.cell || '',
    HousePhone: f.telRes || '',
    OfficePhone: f.ofc || '',
    Fax: f.fax || '',
    BirthdateAsListed: text(birthRaw),
    Birthdate: n.parseBirthdate(birthRaw),
    PrcLicenseNo: lic.prcLicenseNo,
    OtherLicenses: lic.otherLicenses,
    MemberClass: n.normalizeMemberClass(f.position),
    ResidenceAddress: f.residence || '',
    OfficeAddress: f.office || '',
    ChapterRaw: (f.chapter || '').trim(),
    Status: name.deceased ? 'Deactivated' : 'Expired',
    RenewalDueDate: '',
    Photo: '',
    Keep: '',
    SourceSheet: card.sheet,
    SourceRow: String(card.row),
    Flags: '',
  };
}

function rowFlags(r) {
  const flags = [];
  if (!/^PE\d{4}$/.test(r.MembershipNo)) flags.push('MISSING_ID');
  if (!r.LastName || !r.FirstName) flags.push('NAME_CHECK');
  if (r.EmailAsListed && !r.Email) flags.push('BAD_EMAIL');
  if (!r.EmailAsListed) flags.push('NO_EMAIL');
  const year = r.Birthdate ? Number(r.Birthdate.slice(0, 4)) : null;
  if ((r.BirthdateAsListed && !r.Birthdate) || (year !== null && (year < 1900 || year > 2010))) flags.push('BAD_BIRTHDATE');
  if (!r.BirthdateAsListed) flags.push('NO_BIRTHDATE');
  if (!r.PrcLicenseNo) flags.push('NO_RMP');
  if (r.Status === 'Active' && !r.RenewalDueDate) flags.push('ACTIVE_NO_DATE');
  return flags;
}

const completeness = (r) => COMPLETENESS_FIELDS.filter((k) => r[k]).length;
const nameKey = (r) => r.FullNameAsListed.toUpperCase().replace(/[^A-ZÑ]/g, '');

function finalizeRows(rows) {
  const flagsByRow = new Map(rows.map((r) => [r, rowFlags(r)]));

  const byId = new Map();
  for (const r of rows) {
    if (!r.MembershipNo) continue;
    if (!byId.has(r.MembershipNo)) byId.set(r.MembershipNo, []);
    byId.get(r.MembershipNo).push(r);
  }
  for (const group of byId.values()) {
    if (group.length === 1) { group[0].Keep = 'Y'; continue; }
    const samePerson = new Set(group.map(nameKey)).size === 1;
    if (samePerson) {
      const best = [...group].sort((a, b) => completeness(b) - completeness(a))[0];
      best.Keep = 'Y';
    } else {
      group.forEach((r) => flagsByRow.get(r).push('DUP_ID'));
    }
  }

  const byEmail = new Map();
  for (const r of rows) {
    if (r.Keep !== 'Y' || !r.Email) continue;
    if (!byEmail.has(r.Email)) byEmail.set(r.Email, []);
    byEmail.get(r.Email).push(r);
  }
  for (const group of byEmail.values()) {
    if (group.length > 1) group.forEach((r) => flagsByRow.get(r).push('DUP_EMAIL'));
  }

  for (const r of rows) r.Flags = flagsByRow.get(r).join(',');
  return rows;
}

const isBlocked = (r) => r.Flags.split(',').some((f) => BLOCKING.has(f));

function chapterList(rows) {
  const counts = new Map();
  for (const r of rows) if (r.ChapterRaw) counts.set(r.ChapterRaw, (counts.get(r.ChapterRaw) || 0) + 1);
  return [...counts].sort((a, b) => b[1] - a[1]).map(([ChapterRaw, Count]) => ({ ChapterRaw, Count, PortalChapter: '' }));
}

function summary(rows) {
  const out = [['Cards', rows.length], ['Kept', rows.filter((r) => r.Keep === 'Y').length],
               ['Kept and clean (Pass 1)', rows.filter((r) => r.Keep === 'Y' && !isBlocked(r)).length]];
  const counts = new Map();
  for (const r of rows) for (const f of r.Flags.split(',').filter(Boolean)) counts.set(f, (counts.get(f) || 0) + 1);
  for (const [f, c] of [...counts].sort()) out.push([`Flag ${f}${BLOCKING.has(f) ? ' (blocking)' : ''}`, c]);
  return out;
}

module.exports = { cardToRow, finalizeRows, isBlocked, chapterList, summary, BLOCKING };
```

- [ ] **Step 5: Run test to verify it passes**

Run: `cd scripts/legacy-import && npm test`
Expected: PASS (all suites).

- [ ] **Step 6: Commit**

```bash
git add scripts/legacy-import/lib/columns.js scripts/legacy-import/lib/rows.js scripts/legacy-import/test/rows.test.js
git commit -m "feat(legacy-import): build rows with flags, duplicate and chapter handling"
```

---

### Task 8: Extract CLI and a real run

**Files:**
- Create: `scripts/legacy-import/extract.js`

- [ ] **Step 1: Implement the CLI**

`scripts/legacy-import/extract.js`:
```js
'use strict';
// Usage: node extract.js "<source.xlsx>" <outDir>
// Reads the legacy directory (never modifies it) and writes <outDir>/PSMPE-legacy-members-clean.xlsx + <outDir>/photos/.

const fs = require('fs');
const path = require('path');
const ExcelJS = require('exceljs');
const COLUMNS = require('./lib/columns');
const { parseCards } = require('./lib/cards');
const { assignPhotos } = require('./lib/photos');
const { cardToRow, finalizeRows, isBlocked, chapterList, summary } = require('./lib/rows');

async function main() {
  const [source, outDir] = process.argv.slice(2);
  if (!source || !outDir) {
    console.error('Usage: node extract.js "<source.xlsx>" <outDir>');
    process.exit(2);
  }
  fs.mkdirSync(path.join(outDir, 'photos'), { recursive: true });

  const src = new ExcelJS.Workbook();
  await src.xlsx.readFile(source);

  const rows = [];
  src.eachSheet((ws) => {
    const grid = new Map();
    ws.eachRow({ includeEmpty: false }, (row, r) => {
      row.eachCell({ includeEmpty: false }, (cell, c) => grid.set(`${r},${c}`, cell.value));
    });
    const cards = parseCards(grid, ws.name);
    const cardRows = new Map(cards.map((card) => [card, cardToRow(card)]));

    const anchors = ws.getImages().map((img) => ({
      sheet: ws.name,
      row: img.range.tl.nativeRow + 1,
      col: img.range.tl.nativeCol + 1,
      imageId: img.imageId,
    }));
    for (const [imageId, card] of assignPhotos(cards, anchors)) {
      const image = src.getImage(imageId);
      const row = cardRows.get(card);
      const file = `${row.MembershipNo || 'NOID'}_${ws.id}-${card.row}-${card.col}.${image.extension}`;
      fs.writeFileSync(path.join(outDir, 'photos', file), image.buffer);
      row.Photo = file;
    }
    rows.push(...cardRows.values());
  });

  finalizeRows(rows);

  const out = new ExcelJS.Workbook();
  const addTable = (name, columns, data) => {
    const ws = out.addWorksheet(name);
    ws.columns = columns.map((k) => ({ header: k, key: k, width: Math.min(Math.max(k.length + 2, 12), 40) }));
    data.forEach((d) => ws.addRow(d));
    ws.getRow(1).font = { bold: true };
    ws.views = [{ state: 'frozen', ySplit: 1 }];
    return ws;
  };
  addTable('Members', COLUMNS, rows);
  addTable('Review', COLUMNS, rows.filter((r) => (r.Keep === 'Y' && isBlocked(r)) || r.Flags.includes('DUP_ID')));
  const dupIds = new Set(rows.filter((r, i) => rows.findIndex((x) => x.MembershipNo === r.MembershipNo) !== i).map((r) => r.MembershipNo));
  addTable('Duplicates', COLUMNS, rows.filter((r) => dupIds.has(r.MembershipNo)).sort((a, b) => a.MembershipNo.localeCompare(b.MembershipNo)));
  addTable('Chapters', ['ChapterRaw', 'Count', 'PortalChapter'], chapterList(rows));
  addTable('Summary', ['Item', 'Count'], summary(rows).map(([Item, Count]) => ({ Item, Count })));

  const target = path.join(outDir, 'PSMPE-legacy-members-clean.xlsx');
  await out.xlsx.writeFile(target);
  console.log(`Wrote ${target}`);
  for (const [item, count] of summary(rows)) console.log(`${item}: ${count}`);
}

main().catch((err) => { console.error(err); process.exit(1); });
```

- [ ] **Step 2: Run against the real file**

Close the file in Excel first. Then:
```bash
cd scripts/legacy-import
node extract.js "E:/LitXus System Documentation/PSMPE/Database November/PSMPE DIRECTORY OF MEMBERS1.xlsx" ../../scratch/legacy-import
```
Expected (approximate — brainstorming measured these): `Cards` ≈ 2,380, `Kept` ≈ 2,270, `photos/` holds ≈ 118 files, `Flag NAME_CHECK` ≈ 300+, `Flag NO_EMAIL` ≈ 250. If the counts are far off (e.g. Cards < 2,000 or 0 photos), stop and inspect before continuing.

- [ ] **Step 3: Spot-check by hand**

Open `scratch/legacy-import/PSMPE-legacy-members-clean.xlsx`. Find PE0565 and PE0566 on `Members`; compare every column against the original cards (sheet `pspe 2010 directory`, around row 2921). Open 3 files in `photos/` and confirm each face matches the name in that file's row (compare with the original sheet). Note any mismatch as a bug before moving on.

- [ ] **Step 4: Commit (code only — never the output)**

```bash
git status --short scratch/   # must print nothing: scratch/ is ignored
git add scripts/legacy-import/extract.js
git commit -m "feat(legacy-import): extract CLI writing the clean review workbook"
```

---

## Part B — Schema

### Task 9: Legacy marker columns and migration

**Files:**
- Modify: `src/PSMPE.Portal.Domain/Entities/ApplicationUser.cs`
- Modify: `src/PSMPE.Portal.Domain/Entities/Member.cs`
- Create: `src/PSMPE.Portal.Infrastructure/Persistence/Configurations/ApplicationUserConfiguration.cs`
- Modify: `src/PSMPE.Portal.Infrastructure/Persistence/Configurations/MemberConfiguration.cs`
- Generated: `src/PSMPE.Portal.Infrastructure/Persistence/Migrations/<timestamp>_AddLegacyImportFields.cs`

- [ ] **Step 1: Add properties to `ApplicationUser`** (append inside the class)

```csharp
    /// <summary>Created by the legacy directory import (see docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md),
    /// not by registration. Such an account starts with no password and an unconfirmed email.</summary>
    public bool IsLegacyImport { get; set; }

    /// <summary>The --batch name of the import run that created this account; scopes --rollback.</summary>
    public string? LegacyImportBatch { get; set; }

    /// <summary>When the legacy member (or staff on their behalf) activated the account. Null = unclaimed:
    /// nothing may email the account except the legacy claim flow.</summary>
    public DateTimeOffset? LegacyClaimedAt { get; set; }
```

- [ ] **Step 2: Add properties to `Member`** (append inside the class)

```csharp
    /// <summary>The name exactly as printed in the legacy directory, kept permanently so staff can
    /// compare it with the split FirstName/MiddleName/LastName. Null for non-legacy members.</summary>
    public string? LegacyFullName { get; set; }

    /// <summary>Legacy membership class from the directory (Full, Associate, Affiliate, Special, Student, Member).</summary>
    public string? LegacyMemberClass { get; set; }

    /// <summary>Directory data with no structured home: other licenses, office phone, fax, name notes, deceased date.</summary>
    public string? LegacyNotes { get; set; }
```

- [ ] **Step 3: Configure lengths**

`src/PSMPE.Portal.Infrastructure/Persistence/Configurations/ApplicationUserConfiguration.cs`:
```csharp
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PSMPE.Portal.Domain.Entities;

namespace PSMPE.Portal.Infrastructure.Persistence.Configurations;

public class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.Property(u => u.LegacyImportBatch).HasMaxLength(64);
        builder.HasIndex(u => u.LegacyImportBatch);
    }
}
```

In `MemberConfiguration.Configure`, after the `PrcVerificationRejectedReason` line, add:
```csharp
        builder.Property(m => m.LegacyFullName).HasMaxLength(256);
        builder.Property(m => m.LegacyMemberClass).HasMaxLength(32);
        builder.Property(m => m.LegacyNotes).HasMaxLength(2000);
```

- [ ] **Step 4: Generate the migration**

Run:
```bash
dotnet ef migrations add AddLegacyImportFields --project src/PSMPE.Portal.Infrastructure --startup-project src/PSMPE.Portal.WebAPI
```
Expected: `Done.` Open the generated file and confirm it only adds the 6 columns + the `IX_AspNetUsers_LegacyImportBatch` index (no drops). `IsLegacyImport` must be `nullable: false, defaultValue: false`.

- [ ] **Step 5: Build and run the existing test suites**

Run: `dotnet test`
Expected: all existing tests PASS (the new columns are optional).

- [ ] **Step 6: Commit**

```bash
git add src/PSMPE.Portal.Domain src/PSMPE.Portal.Infrastructure/Persistence
git commit -m "feat(legacy-import): add legacy marker columns to users and members"
```

---

## Part C — Import

### Task 10: Row model and validator (Application)

The validator recomputes every blocking rule from the row's current values, so a row an admin corrected imports even if its old `Flags` text is still there.

**Files:**
- Create: `src/PSMPE.Portal.Application/LegacyImport/LegacyMemberRow.cs`
- Create: `src/PSMPE.Portal.Application/LegacyImport/LegacyRowValidator.cs`
- Test: `tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyRowValidatorTests.cs`

- [ ] **Step 1: Create the row model**

`src/PSMPE.Portal.Application/LegacyImport/LegacyMemberRow.cs`:
```csharp
namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>One row of the Members tab of PSMPE-legacy-members-clean.xlsx (columns written by
/// scripts/legacy-import/lib/columns.js). Plain data; validation lives in LegacyRowValidator.</summary>
public sealed class LegacyMemberRow
{
    public string MembershipNo { get; init; } = "";
    public DateOnly? JoinedOn { get; init; }
    public string FullNameAsListed { get; init; } = "";
    public string LastName { get; init; } = "";
    public string FirstName { get; init; } = "";
    public string MiddleInitial { get; init; } = "";
    public string Suffix { get; init; } = "";
    public string NameNote { get; init; } = "";
    public bool Deceased { get; init; }
    public string DeceasedOn { get; init; } = "";
    public string EmailAsListed { get; init; } = "";
    public string Email { get; init; } = "";
    public string Mobile { get; init; } = "";
    public string HousePhone { get; init; } = "";
    public string OfficePhone { get; init; } = "";
    public string Fax { get; init; } = "";
    public string BirthdateAsListed { get; init; } = "";
    public DateOnly? Birthdate { get; init; }
    public string PrcLicenseNo { get; init; } = "";
    public string OtherLicenses { get; init; } = "";
    public string MemberClass { get; init; } = "";
    public string ResidenceAddress { get; init; } = "";
    public string OfficeAddress { get; init; } = "";
    public string ChapterRaw { get; init; } = "";
    public string Status { get; init; } = "";
    public DateOnly? RenewalDueDate { get; init; }
    public string Photo { get; init; } = "";
    public bool Keep { get; init; }
    public string SourceSheet { get; init; } = "";
    public int SourceRow { get; init; }

    public string SourceRef => $"{SourceSheet}!{SourceRow}";
}
```

- [ ] **Step 2: Write the failing test**

`tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyRowValidatorTests.cs`:
```csharp
using PSMPE.Portal.Application.LegacyImport;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class LegacyRowValidatorTests
{
    private static LegacyMemberRow Row(string no = "PE0001", string email = "juan@example.com", bool keep = true,
        string last = "Santos", string first = "Juan", string emailAsListed = "x", string birthAsListed = "",
        DateOnly? birth = null, string status = "Expired", DateOnly? renewal = null) => new()
    {
        MembershipNo = no, Email = email, EmailAsListed = emailAsListed == "x" ? email : emailAsListed, Keep = keep,
        LastName = last, FirstName = first, BirthdateAsListed = birthAsListed, Birthdate = birth,
        Status = status, RenewalDueDate = renewal,
    };

    [Fact]
    public void CleanRow_HasNoProblems()
    {
        var problems = LegacyRowValidator.Validate([Row()]);
        Assert.Empty(problems[0]);
    }

    [Theory]
    [InlineData("", "MISSING_ID")]
    [InlineData("PE12", "MISSING_ID")]
    public void BadMembershipNo_IsBlocked(string no, string expected) =>
        Assert.Contains(expected, LegacyRowValidator.Validate([Row(no: no)])[0]);

    [Fact]
    public void MissingSplitName_IsBlocked() =>
        Assert.Contains("NAME_CHECK", LegacyRowValidator.Validate([Row(first: "")])[0]);

    [Fact]
    public void EmailListedButUnusable_IsBlocked()
    {
        Assert.Contains("BAD_EMAIL", LegacyRowValidator.Validate([Row(email: "", emailAsListed: "juan at yahoo")])[0]);
        Assert.Contains("BAD_EMAIL", LegacyRowValidator.Validate([Row(email: "juan@nodot")])[0]);
    }

    [Fact]
    public void NoEmailAtAll_IsAllowed() =>
        Assert.Empty(LegacyRowValidator.Validate([Row(email: "", emailAsListed: "")])[0]);

    [Fact]
    public void BirthdateProblems_AreBlocked()
    {
        Assert.Contains("BAD_BIRTHDATE", LegacyRowValidator.Validate([Row(birthAsListed: "someday")])[0]);
        Assert.Contains("BAD_BIRTHDATE", LegacyRowValidator.Validate([Row(birthAsListed: "x", birth: new DateOnly(2015, 1, 1))])[0]);
        Assert.Empty(LegacyRowValidator.Validate([Row(birthAsListed: "x", birth: new DateOnly(1970, 1, 1))])[0]);
    }

    [Fact]
    public void StatusRules()
    {
        Assert.Contains("BAD_STATUS", LegacyRowValidator.Validate([Row(status: "Paid")])[0]);
        Assert.Contains("ACTIVE_NO_DATE", LegacyRowValidator.Validate([Row(status: "Active")])[0]);
        Assert.Empty(LegacyRowValidator.Validate([Row(status: "active", renewal: new DateOnly(2026, 12, 31))])[0]);
    }

    [Fact]
    public void DuplicatesAmongKeptRows_AreBlocked_NotKeptRowsIgnored()
    {
        var problems = LegacyRowValidator.Validate([
            Row(no: "PE0001", email: "a@example.com"),
            Row(no: "pe0001", email: "b@example.com"),
            Row(no: "PE0002", email: "c@example.com"),
            Row(no: "PE0003", email: "C@example.com"),
            Row(no: "PE0002", email: "c@example.com", keep: false),
        ]);
        Assert.Contains("DUP_ID", problems[0]);
        Assert.Contains("DUP_ID", problems[1]);
        Assert.Contains("DUP_EMAIL", problems[2]);
        Assert.Contains("DUP_EMAIL", problems[3]);
        Assert.Empty(problems[4]);
    }

    [Fact]
    public void DuplicateGroupWithNoKeptRow_IsReportedOnEveryVersion()
    {
        var problems = LegacyRowValidator.Validate([Row(no: "PE0007", keep: false), Row(no: "PE0007", keep: false)]);
        Assert.All(problems, p => Assert.Contains("DUP_ID_NO_KEEP", p));
    }
}
```

- [ ] **Step 3: Run test to verify it fails**

Run: `dotnet test tests/PSMPE.Portal.Application.UnitTests --filter LegacyRowValidatorTests`
Expected: FAIL — compile error, `LegacyRowValidator` does not exist.

- [ ] **Step 4: Implement**

`src/PSMPE.Portal.Application/LegacyImport/LegacyRowValidator.cs`:
```csharp
using System.Net.Mail;
using System.Text.RegularExpressions;

namespace PSMPE.Portal.Application.LegacyImport;

/// <summary>Blocking checks for the legacy import. Returns one problem list per input row (same
/// index). An empty list means the row may be imported. Rows with Keep = false get an empty list
/// unless their whole PE-number group has no kept version (DUP_ID_NO_KEEP), so the report shows why
/// that member was not imported.</summary>
public static partial class LegacyRowValidator
{
    private static readonly string[] ValidStatuses = ["", "active", "expired", "deactivated"];

    public static IReadOnlyList<IReadOnlyList<string>> Validate(IReadOnlyList<LegacyMemberRow> rows)
    {
        var problems = rows.Select(_ => new List<string>()).ToList();

        var keptIdCounts = rows.Where(r => r.Keep && r.MembershipNo != "")
            .GroupBy(r => r.MembershipNo.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.Count());
        var keptEmailCounts = rows.Where(r => r.Keep && r.Email != "")
            .GroupBy(r => r.Email.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.Count());
        var idsWithAKeptRow = rows.Where(r => r.Keep).Select(r => r.MembershipNo.ToUpperInvariant()).ToHashSet();
        var allIdCounts = rows.Where(r => r.MembershipNo != "")
            .GroupBy(r => r.MembershipNo.ToUpperInvariant()).ToDictionary(g => g.Key, g => g.Count());

        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var p = problems[i];
            var id = r.MembershipNo.ToUpperInvariant();

            if (!r.Keep)
            {
                if (id != "" && allIdCounts[id] > 1 && !idsWithAKeptRow.Contains(id))
                {
                    p.Add("DUP_ID_NO_KEEP");
                }
                continue;
            }

            if (!MembershipNoRegex().IsMatch(r.MembershipNo)) p.Add("MISSING_ID");
            if (string.IsNullOrWhiteSpace(r.LastName) || string.IsNullOrWhiteSpace(r.FirstName)) p.Add("NAME_CHECK");
            if (r.Email != "" ? !IsValidEmail(r.Email) : r.EmailAsListed != "") p.Add("BAD_EMAIL");
            if ((r.BirthdateAsListed != "" && r.Birthdate is null)
                || r.Birthdate is { Year: < 1900 or > 2010 }) p.Add("BAD_BIRTHDATE");

            var status = r.Status.Trim().ToLowerInvariant();
            if (!ValidStatuses.Contains(status)) p.Add("BAD_STATUS");
            if (status == "active" && r.RenewalDueDate is null) p.Add("ACTIVE_NO_DATE");

            if (id != "" && keptIdCounts[id] > 1) p.Add("DUP_ID");
            if (r.Email != "" && keptEmailCounts[r.Email.ToLowerInvariant()] > 1) p.Add("DUP_EMAIL");
        }

        return problems;
    }

    public static bool IsValidEmail(string email) =>
        MailAddress.TryCreate(email, out var parsed)
        && string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase)
        && parsed.Host.Contains('.');

    [GeneratedRegex("^PE\\d{4}$", RegexOptions.IgnoreCase)]
    private static partial Regex MembershipNoRegex();
}
```

- [ ] **Step 5: Run test to verify it passes**

Run: `dotnet test tests/PSMPE.Portal.Application.UnitTests --filter LegacyRowValidatorTests`
Expected: PASS.

- [ ] **Step 6: Commit**

```bash
git add src/PSMPE.Portal.Application/LegacyImport tests/PSMPE.Portal.Application.UnitTests/LegacyImport
git commit -m "feat(legacy-import): legacy row model and blocking validator"
```

---

### Task 11: Row → Member mapper (Application)

**Files:**
- Create: `src/PSMPE.Portal.Application/LegacyImport/LegacyMemberMapper.cs`
- Test: `tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyMemberMapperTests.cs`

- [ ] **Step 1: Write the failing test**

```csharp
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class LegacyMemberMapperTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 29, 0, 0, 0, TimeSpan.Zero);

    private static LegacyMemberRow Row()
    {
        var row = new LegacyMemberRow
        {
            MembershipNo = "PE0565", JoinedOn = new DateOnly(2017, 3, 6), FullNameAsListed = "SANTOS, JUAN P.",
            LastName = "Santos", FirstName = "Juan", MiddleInitial = "P.", Suffix = "Jr.",
            Email = "juan@example.com", Mobile = "0917-0000000", HousePhone = "(02) 123-4567",
            OfficePhone = "(02) 765-4321", Fax = "", Birthdate = new DateOnly(1978, 5, 21),
            PrcLicenseNo = "9952", OtherLicenses = "ME 57419", MemberClass = "Full",
            ResidenceAddress = "195 Magsaysay, Castillejos, Zambales 2206", OfficeAddress = "Unit 1, Makati",
            Status = "", Keep = true, SourceSheet = "pspe 2010 directory", SourceRow = 2921,
        };
        return row;
    }

    [Fact]
    public void MapsCoreFields()
    {
        var userId = Guid.NewGuid();
        var chapterId = Guid.NewGuid();

        var m = LegacyMemberMapper.ToMember(Row(), userId, chapterId, Now);

        Assert.Equal(userId, m.UserId);
        Assert.Equal("Juan", m.FirstName);
        Assert.Equal("P.", m.MiddleName);
        Assert.Equal("Santos", m.LastName);
        Assert.Equal("Jr.", m.Suffix);
        Assert.Equal("SANTOS, JUAN P.", m.LegacyFullName);
        Assert.Equal("PE0565", m.MembershipNo);
        Assert.Equal("9952", m.PrcLicenseNo);
        Assert.True(m.PrcIdVerified);
        Assert.Equal(MemberTypes.Regular, m.MemberType);
        Assert.Equal(chapterId, m.ChapterId);
        Assert.Equal("195 Magsaysay, Castillejos, Zambales 2206", m.Street);
        Assert.Equal("Philippines", m.Country);
        Assert.Equal("Unit 1, Makati", m.BusinessAddress);
        Assert.Equal("Full", m.LegacyMemberClass);
        Assert.Equal(MembershipStatus.Expired, m.Status);
        Assert.Null(m.RenewalDueDate);
        Assert.False(m.HasPortalAccess);
        Assert.Equal(new DateTimeOffset(2017, 3, 6, 0, 0, 0, TimeSpan.Zero), m.SubmittedAt);
        Assert.Equal(m.SubmittedAt, m.ApprovedAt);
        Assert.Contains("Other licenses: ME 57419", m.LegacyNotes);
        Assert.Contains("Office phone: (02) 765-4321", m.LegacyNotes);
    }

    [Fact]
    public void ActiveStatusCarriesRenewalDate_DeceasedAlwaysDeactivated()
    {
        var active = LegacyMemberMapper.ToMember(
            new LegacyMemberRow { MembershipNo = "PE1", FirstName = "A", LastName = "B", Status = "Active", RenewalDueDate = new DateOnly(2026, 12, 31) },
            Guid.NewGuid(), null, Now);
        Assert.Equal(MembershipStatus.Active, active.Status);
        Assert.Equal(new DateOnly(2026, 12, 31), active.RenewalDueDate);

        var deceased = LegacyMemberMapper.ToMember(
            new LegacyMemberRow { MembershipNo = "PE2", FirstName = "A", LastName = "B", Status = "Active", RenewalDueDate = new DateOnly(2026, 12, 31), Deceased = true, DeceasedOn = "9/29/12" },
            Guid.NewGuid(), null, Now);
        Assert.Equal(MembershipStatus.Deactivated, deceased.Status);
        Assert.Contains("Deceased: 9/29/12", deceased.LegacyNotes);
    }

    [Fact]
    public void LongResidenceIsTruncatedIntoStreet_FullTextKeptInNotes_NoJoinDateUsesNow()
    {
        var longAddress = new string('A', 200);
        var m = LegacyMemberMapper.ToMember(
            new LegacyMemberRow { MembershipNo = "PE3", FirstName = "A", LastName = "B", ResidenceAddress = longAddress },
            Guid.NewGuid(), null, Now);
        Assert.Equal(128, m.Street!.Length);
        Assert.Contains($"Residence (full): {longAddress}", m.LegacyNotes);
        Assert.Equal(Now, m.SubmittedAt);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/PSMPE.Portal.Application.UnitTests --filter LegacyMemberMapperTests`
Expected: FAIL — `LegacyMemberMapper` does not exist.

- [ ] **Step 3: Implement**

`src/PSMPE.Portal.Application/LegacyImport/LegacyMemberMapper.cs`:
```csharp
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;

namespace PSMPE.Portal.Application.LegacyImport;

public static class LegacyMemberMapper
{
    private const int StreetMax = 128;
    private const int BusinessAddressMax = 512;
    private const int NotesMax = 2000;

    public static Member ToMember(LegacyMemberRow row, Guid userId, Guid? chapterId, DateTimeOffset now)
    {
        var joined = row.JoinedOn is { } j
            ? new DateTimeOffset(j.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) // Npgsql timestamptz requires offset 0
            : now;

        return new Member
        {
            UserId = userId,
            FirstName = row.FirstName.Trim(),
            MiddleName = NullIfEmpty(row.MiddleInitial),
            LastName = row.LastName.Trim(),
            Suffix = NullIfEmpty(row.Suffix),
            LegacyFullName = NullIfEmpty(row.FullNameAsListed),
            Birthdate = row.Birthdate,
            MobileNumber = Truncate(row.Mobile, 32),
            HousePhone = NullIfEmpty(row.HousePhone),
            Street = Truncate(row.ResidenceAddress, StreetMax),
            Country = "Philippines",
            BusinessAddress = Truncate(row.OfficeAddress, BusinessAddressMax),
            PrcLicenseNo = NullIfEmpty(row.PrcLicenseNo),
            PrcIdVerified = true, // a PE number was only issued after verification
            MembershipNo = row.MembershipNo.ToUpperInvariant(),
            MemberType = MemberTypes.Regular,
            ChapterId = chapterId,
            Status = ResolveStatus(row),
            RenewalDueDate = ResolveStatus(row) == MembershipStatus.Active ? row.RenewalDueDate : null,
            HasPortalAccess = false,
            SubmittedAt = joined,
            ApprovedAt = joined,
            LegacyMemberClass = NullIfEmpty(row.MemberClass),
            LegacyNotes = BuildNotes(row),
        };
    }

    public static MembershipStatus ResolveStatus(LegacyMemberRow row)
    {
        if (row.Deceased) return MembershipStatus.Deactivated;
        return row.Status.Trim().ToLowerInvariant() switch
        {
            "active" => MembershipStatus.Active,
            "deactivated" => MembershipStatus.Deactivated,
            _ => MembershipStatus.Expired,
        };
    }

    private static string? BuildNotes(LegacyMemberRow row)
    {
        var lines = new List<string>();
        void Add(string label, string value) { if (!string.IsNullOrWhiteSpace(value)) lines.Add($"{label}: {value.Trim()}"); }

        Add("Other licenses", row.OtherLicenses);
        Add("Office phone", row.OfficePhone);
        Add("Fax", row.Fax);
        Add("Name note", row.NameNote);
        if (row.Deceased) lines.Add($"Deceased: {(row.DeceasedOn == "" ? "yes" : row.DeceasedOn)}");
        if (row.ResidenceAddress.Length > StreetMax) Add("Residence (full)", row.ResidenceAddress);
        if (row.OfficeAddress.Length > BusinessAddressMax) Add("Office (full)", row.OfficeAddress);
        Add("Source", row.SourceRef == "!0" ? "" : row.SourceRef);

        return lines.Count == 0 ? null : Truncate(string.Join("\n", lines), NotesMax);
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Truncate(string value, int max)
    {
        var v = NullIfEmpty(value);
        return v is null || v.Length <= max ? v : v[..max];
    }
}
```

- [ ] **Step 4: Run test to verify it passes**

Run: `dotnet test tests/PSMPE.Portal.Application.UnitTests --filter LegacyMemberMapperTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/PSMPE.Portal.Application/LegacyImport/LegacyMemberMapper.cs tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyMemberMapperTests.cs
git commit -m "feat(legacy-import): map legacy rows to Member entities"
```

---

### Task 12: Workbook reader and report writer (Application, ClosedXML)

**Files:**
- Create: `src/PSMPE.Portal.Application/LegacyImport/LegacyWorkbookReader.cs`
- Create: `src/PSMPE.Portal.Application/LegacyImport/ILegacyImportService.cs`
- Create: `src/PSMPE.Portal.Application/LegacyImport/LegacyImportReportWriter.cs`
- Test: `tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyWorkbookTests.cs`

- [ ] **Step 1: Create the service contract and records**

`src/PSMPE.Portal.Application/LegacyImport/ILegacyImportService.cs`:
```csharp
namespace PSMPE.Portal.Application.LegacyImport;

public sealed record LegacyImportOptions(string Batch, bool DryRun, string? PhotoDirectory, string? MaskEmailsInbox);

public enum LegacyImportResult { Created, WouldCreate, Skipped, Failed }

public sealed record LegacyImportOutcome(string MembershipNo, string SourceRef, LegacyImportResult Result, string? Detail);

public sealed record LegacyRollbackSummary(int Removed, int KeptBecauseOfActivity);

public interface ILegacyImportService
{
    Task<IReadOnlyList<LegacyImportOutcome>> ImportAsync(
        IReadOnlyList<LegacyMemberRow> rows, IReadOnlyDictionary<string, string> chapterMap,
        LegacyImportOptions options, CancellationToken cancellationToken = default);

    Task<LegacyRollbackSummary> RollbackAsync(string batch, CancellationToken cancellationToken = default);
}
```

- [ ] **Step 2: Write the failing test**

`tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyWorkbookTests.cs`:
```csharp
using ClosedXML.Excel;
using PSMPE.Portal.Application.LegacyImport;

namespace PSMPE.Portal.Application.UnitTests.LegacyImport;

public class LegacyWorkbookTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("legacy-wb-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string WriteWorkbook()
    {
        var path = Path.Combine(_dir, "clean.xlsx");
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Members");
        string[] headers = ["MembershipNo", "JoinedOn", "FullNameAsListed", "LastName", "FirstName", "MiddleInitial",
            "Email", "EmailAsListed", "Birthdate", "BirthdateAsListed", "Deceased", "Status", "RenewalDueDate",
            "Keep", "SourceSheet", "SourceRow", "ChapterRaw", "Photo"];
        for (var c = 0; c < headers.Length; c++) ws.Cell(1, c + 1).Value = headers[c];
        // Row 2: ISO text dates, as written by extract.js.
        object[] r2 = ["PE0001", "2017-03-06", "SANTOS, JUAN P.", "Santos", "Juan", "P.", "juan@example.com",
            "juan@example.com", "1978-05-21", "MAY. 21, 1978", "", "Expired", "", "Y", "main", "12", " naga ", "PE0001.jpg"];
        // Row 3: an admin typed real Excel dates and lower-case flags.
        object[] r3 = ["PE0002", "", "REYES, ANA", "Reyes", "Ana", "", "", "", new DateTime(1980, 1, 2), "1/2/1980", "y",
            "active", new DateTime(2026, 12, 31), "y", "main", "40", "", ""];
        for (var c = 0; c < r2.Length; c++) ws.Cell(2, c + 1).Value = XLCellValue.FromObject(r2[c]);
        for (var c = 0; c < r3.Length; c++) ws.Cell(3, c + 1).Value = XLCellValue.FromObject(r3[c]);

        var ch = wb.AddWorksheet("Chapters");
        ch.Cell(1, 1).Value = "ChapterRaw"; ch.Cell(1, 2).Value = "Count"; ch.Cell(1, 3).Value = "PortalChapter";
        ch.Cell(2, 1).Value = "NAGA"; ch.Cell(2, 2).Value = 3; ch.Cell(2, 3).Value = "Camarines Sur";
        ch.Cell(3, 1).Value = "SOROSOGON"; ch.Cell(3, 2).Value = 1; ch.Cell(3, 3).Value = "";
        wb.SaveAs(path);
        return path;
    }

    [Fact]
    public void Read_ParsesRowsAndChapterMap()
    {
        var wb = LegacyWorkbookReader.Read(WriteWorkbook());

        Assert.Equal(2, wb.Rows.Count);
        var a = wb.Rows[0];
        Assert.Equal("PE0001", a.MembershipNo);
        Assert.Equal(new DateOnly(2017, 3, 6), a.JoinedOn);
        Assert.Equal(new DateOnly(1978, 5, 21), a.Birthdate);
        Assert.True(a.Keep);
        Assert.False(a.Deceased);
        Assert.Equal("naga", a.ChapterRaw);
        Assert.Equal("main!12", a.SourceRef);

        var b = wb.Rows[1];
        Assert.Equal(new DateOnly(1980, 1, 2), b.Birthdate);
        Assert.Equal(new DateOnly(2026, 12, 31), b.RenewalDueDate);
        Assert.True(b.Deceased);
        Assert.True(b.Keep);
        Assert.Null(b.JoinedOn);

        Assert.Equal("Camarines Sur", wb.ChapterMap["NAGA"]);
        Assert.False(wb.ChapterMap.ContainsKey("SOROSOGON"));
    }

    [Fact]
    public void Read_MissingMembersSheet_Throws()
    {
        var path = Path.Combine(_dir, "empty.xlsx");
        using (var wb = new XLWorkbook()) { wb.AddWorksheet("Other"); wb.SaveAs(path); }
        var ex = Assert.Throws<InvalidDataException>(() => LegacyWorkbookReader.Read(path));
        Assert.Contains("Members", ex.Message);
    }

    [Fact]
    public void ReportWriter_WritesOneRowPerOutcome()
    {
        var path = Path.Combine(_dir, "report.xlsx");
        LegacyImportReportWriter.Write(path, [
            new LegacyImportOutcome("PE0001", "main!12", LegacyImportResult.Created, null),
            new LegacyImportOutcome("PE0002", "main!40", LegacyImportResult.Skipped, "NAME_CHECK"),
        ]);

        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet("Report");
        Assert.Equal("MembershipNo", ws.Cell(1, 1).GetString());
        Assert.Equal("Skipped", ws.Cell(3, 3).GetString());
        Assert.Equal("NAME_CHECK", ws.Cell(3, 4).GetString());
        Assert.Equal(3, ws.LastRowUsed()!.RowNumber());
    }
}
```

Note: `ChapterRaw` keys are matched case-insensitively after trimming; the map key is stored upper-cased.

- [ ] **Step 3: Run test to verify it fails**

Run: `dotnet test tests/PSMPE.Portal.Application.UnitTests --filter LegacyWorkbookTests`
Expected: FAIL — `LegacyWorkbookReader` does not exist. (If the test project can't see `ClosedXML`, it flows transitively from Application; if not, add `<PackageReference Include="ClosedXML" Version="0.105.1" />` to the test csproj.)

- [ ] **Step 4: Implement the reader**

`src/PSMPE.Portal.Application/LegacyImport/LegacyWorkbookReader.cs`:
```csharp
using System.Globalization;
using ClosedXML.Excel;

namespace PSMPE.Portal.Application.LegacyImport;

public sealed record LegacyWorkbook(IReadOnlyList<LegacyMemberRow> Rows, IReadOnlyDictionary<string, string> ChapterMap);

/// <summary>Reads PSMPE-legacy-members-clean.xlsx. Columns are found by header name, so admins may
/// reorder or hide columns. Dates may be ISO text (as extract.js writes them) or real Excel dates
/// (as an admin typing into the sheet produces).</summary>
public static class LegacyWorkbookReader
{
    public static LegacyWorkbook Read(string path)
    {
        using var wb = new XLWorkbook(path);
        if (!wb.TryGetWorksheet("Members", out var ws))
        {
            throw new InvalidDataException($"'{path}' has no 'Members' sheet.");
        }

        var headers = ws.Row(1).CellsUsed().ToDictionary(c => c.GetString().Trim(), c => c.Address.ColumnNumber, StringComparer.OrdinalIgnoreCase);
        var rows = new List<LegacyMemberRow>();
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;

        for (var r = 2; r <= last; r++)
        {
            var row = ws.Row(r);
            string S(string name) => headers.TryGetValue(name, out var c) ? row.Cell(c).GetFormattedString().Trim() : "";
            DateOnly? D(string name) => headers.TryGetValue(name, out var c) ? ReadDate(row.Cell(c)) : null;
            bool Y(string name) => S(name).Equals("Y", StringComparison.OrdinalIgnoreCase);

            if (S("MembershipNo") == "" && S("FullNameAsListed") == "") continue;

            rows.Add(new LegacyMemberRow
            {
                MembershipNo = S("MembershipNo"),
                JoinedOn = D("JoinedOn"),
                FullNameAsListed = S("FullNameAsListed"),
                LastName = S("LastName"),
                FirstName = S("FirstName"),
                MiddleInitial = S("MiddleInitial"),
                Suffix = S("Suffix"),
                NameNote = S("NameNote"),
                Deceased = Y("Deceased"),
                DeceasedOn = S("DeceasedOn"),
                EmailAsListed = S("EmailAsListed"),
                Email = S("Email").ToLowerInvariant(),
                Mobile = S("Mobile"),
                HousePhone = S("HousePhone"),
                OfficePhone = S("OfficePhone"),
                Fax = S("Fax"),
                BirthdateAsListed = S("BirthdateAsListed"),
                Birthdate = D("Birthdate"),
                PrcLicenseNo = S("PrcLicenseNo"),
                OtherLicenses = S("OtherLicenses"),
                MemberClass = S("MemberClass"),
                ResidenceAddress = S("ResidenceAddress"),
                OfficeAddress = S("OfficeAddress"),
                ChapterRaw = S("ChapterRaw"),
                Status = S("Status"),
                RenewalDueDate = D("RenewalDueDate"),
                Photo = S("Photo"),
                Keep = Y("Keep"),
                SourceSheet = S("SourceSheet"),
                SourceRow = int.TryParse(S("SourceRow"), out var sr) ? sr : 0,
            });
        }

        return new LegacyWorkbook(rows, ReadChapterMap(wb));
    }

    private static Dictionary<string, string> ReadChapterMap(XLWorkbook wb)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!wb.TryGetWorksheet("Chapters", out var ws)) return map;

        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var r = 2; r <= last; r++)
        {
            var raw = ws.Cell(r, 1).GetString().Trim();
            var portal = ws.Cell(r, 3).GetString().Trim();
            if (raw != "" && portal != "") map[raw.ToUpperInvariant()] = portal;
        }
        return map;
    }

    private static DateOnly? ReadDate(IXLCell cell)
    {
        if (cell.DataType == XLDataType.DateTime) return DateOnly.FromDateTime(cell.GetDateTime());
        var text = cell.GetString().Trim();
        if (text == "") return null;
        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : DateOnly.TryParseExact(text, ["M/d/yyyy", "MM/dd/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var us) ? us : null;
    }
}
```

- [ ] **Step 5: Implement the report writer**

`src/PSMPE.Portal.Application/LegacyImport/LegacyImportReportWriter.cs`:
```csharp
using ClosedXML.Excel;

namespace PSMPE.Portal.Application.LegacyImport;

public static class LegacyImportReportWriter
{
    public static void Write(string path, IReadOnlyList<LegacyImportOutcome> outcomes)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Report");
        ws.Cell(1, 1).Value = "MembershipNo";
        ws.Cell(1, 2).Value = "Source";
        ws.Cell(1, 3).Value = "Result";
        ws.Cell(1, 4).Value = "Detail";
        ws.Row(1).Style.Font.Bold = true;

        for (var i = 0; i < outcomes.Count; i++)
        {
            var o = outcomes[i];
            ws.Cell(i + 2, 1).Value = o.MembershipNo;
            ws.Cell(i + 2, 2).Value = o.SourceRef;
            ws.Cell(i + 2, 3).Value = o.Result.ToString();
            ws.Cell(i + 2, 4).Value = o.Detail ?? "";
        }

        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents();
        wb.SaveAs(path);
    }
}
```

- [ ] **Step 6: Run test to verify it passes**

Run: `dotnet test tests/PSMPE.Portal.Application.UnitTests --filter LegacyWorkbookTests`
Expected: PASS.

- [ ] **Step 7: Commit**

```bash
git add src/PSMPE.Portal.Application/LegacyImport tests/PSMPE.Portal.Application.UnitTests/LegacyImport/LegacyWorkbookTests.cs
git commit -m "feat(legacy-import): read the clean workbook and write the import report"
```

---

### Task 13: LegacyImportService.ImportAsync (Infrastructure)

**Files:**
- Create: `src/PSMPE.Portal.Infrastructure/Services/LegacyImportService.cs`
- Modify: `src/PSMPE.Portal.Infrastructure/DependencyInjection.cs` (register)
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyImportServiceTests.cs`

- [ ] **Step 1: Write the failing test**

`tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyImportServiceTests.cs`:
```csharp
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Persistence;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

public class LegacyImportServiceTests : IClassFixture<CustomWebApplicationFactory>, IAsyncLifetime
{
    private readonly CustomWebApplicationFactory _factory;
    private readonly string _photoDir = Directory.CreateTempSubdirectory("legacy-photos-").FullName;

    public LegacyImportServiceTests(CustomWebApplicationFactory factory) => _factory = factory;

    public Task InitializeAsync() => _factory.InitializeAsync();

    public Task DisposeAsync()
    {
        Directory.Delete(_photoDir, recursive: true);
        return Task.CompletedTask;
    }

    // Unique per test run within this class's shared database (random numbers could collide).
    private static int _nextNo = 5000;
    private static string NewNo() => "PE" + Interlocked.Increment(ref _nextNo);

    private static LegacyMemberRow Row(string no, string email = "", string photo = "", string chapterRaw = "", bool keep = true,
        string first = "Juan", bool deceased = false) => new()
    {
        MembershipNo = no, FullNameAsListed = $"SANTOS, {first.ToUpperInvariant()} P.", LastName = "Santos", FirstName = first,
        MiddleInitial = "P.", Email = email, EmailAsListed = email, Photo = photo, ChapterRaw = chapterRaw,
        Keep = keep, Deceased = deceased, SourceSheet = "main", SourceRow = 1,
    };

    private async Task<IReadOnlyList<LegacyImportOutcome>> ImportAsync(LegacyImportOptions options,
        IReadOnlyDictionary<string, string>? chapters = null, params LegacyMemberRow[] rows)
    {
        using var scope = _factory.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ILegacyImportService>();
        return await svc.ImportAsync(rows, chapters ?? new Dictionary<string, string>(), options);
    }

    private static LegacyImportOptions Opts(bool dryRun = false, string? photos = null, string? mask = null) =>
        new("test-batch", dryRun, photos, mask);

    [Fact]
    public async Task CreatesDormantLegacyUserAndMember()
    {
        var no = NewNo();
        var email = $"{Guid.NewGuid()}@example.com";

        var outcomes = await ImportAsync(Opts(), null, Row(no, email));

        Assert.Equal(LegacyImportResult.Created, Assert.Single(outcomes).Result);
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.True(user!.IsLegacyImport);
        Assert.Equal("test-batch", user.LegacyImportBatch);
        Assert.Null(user.LegacyClaimedAt);
        Assert.False(user.EmailConfirmed);
        Assert.False(await users.HasPasswordAsync(user));
        Assert.True(await users.IsInRoleAsync(user, RoleNames.Member));

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var member = await db.Members.SingleAsync(m => m.UserId == user.Id);
        Assert.Equal(no, member.MembershipNo);
        Assert.Equal(MembershipStatus.Expired, member.Status);
        Assert.NotNull(member.ApprovedAt);
        Assert.NotNull(member.SubmittedAt);
        Assert.True(await db.AuditLogs.AnyAsync(a => a.EventType == "legacy.import" && a.TargetId == member.Id));
    }

    [Fact]
    public async Task NoEmail_UsesPlaceholder()
    {
        var no = NewNo();
        await ImportAsync(Opts(), null, Row(no));

        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.NotNull(await users.FindByEmailAsync($"legacy-{no.ToLowerInvariant()}@invalid.local"));
    }

    [Fact]
    public async Task SecondRun_SkipsAlreadyImported()
    {
        var row = Row(NewNo(), $"{Guid.NewGuid()}@example.com");
        await ImportAsync(Opts(), null, row);

        var second = await ImportAsync(Opts(), null, row);

        var outcome = Assert.Single(second);
        Assert.Equal(LegacyImportResult.Skipped, outcome.Result);
        Assert.Equal("ALREADY_IMPORTED", outcome.Detail);
    }

    [Fact]
    public async Task EmailAlreadyUsedByAnotherAccount_IsSkipped()
    {
        var email = $"{Guid.NewGuid()}@example.com";
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            await users.CreateAsync(new ApplicationUser { UserName = email, Email = email, DisplayName = "Existing" }, "Password123!");
        }

        var outcome = Assert.Single(await ImportAsync(Opts(), null, Row(NewNo(), email)));

        Assert.Equal(LegacyImportResult.Skipped, outcome.Result);
        Assert.Equal("EXISTS_IN_PORTAL", outcome.Detail);
    }

    [Fact]
    public async Task BlockedAndNotKeptRows_AreSkippedWithReason()
    {
        var outcomes = await ImportAsync(Opts(), null, Row(NewNo(), first: ""), Row(NewNo(), keep: false));

        Assert.Equal("NAME_CHECK", outcomes[0].Detail);
        Assert.Equal(LegacyImportResult.Skipped, outcomes[0].Result);
        Assert.Equal("NOT_KEPT", outcomes[1].Detail);
    }

    [Fact]
    public async Task DryRun_WritesNothing()
    {
        var no = NewNo();
        var outcome = Assert.Single(await ImportAsync(Opts(dryRun: true), null, Row(no, $"{Guid.NewGuid()}@example.com")));

        Assert.Equal(LegacyImportResult.WouldCreate, outcome.Result);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Members.AnyAsync(m => m.MembershipNo == no));
    }

    [Fact]
    public async Task MaskEmails_RewritesRealEmailsToTestInbox()
    {
        var no = NewNo();
        await ImportAsync(Opts(mask: "qa@example.com"), null, Row(no, "real.person@yahoo.com"));

        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.NotNull(await users.FindByEmailAsync($"qa+{no.ToLowerInvariant()}@example.com"));
        Assert.Null(await users.FindByEmailAsync("real.person@yahoo.com"));
    }

    [Fact]
    public async Task ChapterAndPhoto_AreAttached()
    {
        var chapterName = $"Legacy Test {Guid.NewGuid():N}";
        Guid chapterId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var chapter = new Chapter { Name = chapterName };
            db.Chapters.Add(chapter);
            await db.SaveChangesAsync();
            chapterId = chapter.Id;
        }
        var photoBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 };
        await File.WriteAllBytesAsync(Path.Combine(_photoDir, "p.jpg"), photoBytes);
        var no = NewNo();

        await ImportAsync(Opts(photos: _photoDir), new Dictionary<string, string> { ["NAGA"] = chapterName },
            Row(no, $"{Guid.NewGuid()}@example.com", photo: "p.jpg", chapterRaw: "Naga"));

        using var check = _factory.Services.CreateScope();
        var checkDb = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var member = await checkDb.Members.SingleAsync(m => m.MembershipNo == no);
        Assert.Equal(chapterId, member.ChapterId);
        var upload = await checkDb.MemberUploads.SingleAsync(u => u.UserId == member.UserId && u.Kind == UploadKind.Photo);
        Assert.Equal("image/jpeg", upload.ContentType);
        await using var stored = await check.ServiceProvider.GetRequiredService<IFileStorageService>().OpenReadAsync(upload.StorageKey);
        Assert.NotNull(stored);
    }

    [Fact]
    public async Task MissingPhotoFile_FailsThatRowOnly()
    {
        var good = NewNo();
        var bad = NewNo();
        var outcomes = await ImportAsync(Opts(photos: _photoDir), null,
            Row(bad, $"{Guid.NewGuid()}@example.com", photo: "missing.jpg"),
            Row(good, $"{Guid.NewGuid()}@example.com"));

        Assert.Equal(LegacyImportResult.Failed, outcomes[0].Result);
        Assert.Contains("missing.jpg", outcomes[0].Detail);
        Assert.Equal(LegacyImportResult.Created, outcomes[1].Result);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --filter LegacyImportServiceTests`
Expected: FAIL — `ILegacyImportService` not registered / `LegacyImportService` missing.

- [ ] **Step 3: Implement the service**

`src/PSMPE.Portal.Infrastructure/Services/LegacyImportService.cs`:
```csharp
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PSMPE.Portal.Application.Common.Interfaces;
using PSMPE.Portal.Application.LegacyImport;
using PSMPE.Portal.Domain.Entities;
using PSMPE.Portal.Domain.Enums;
using PSMPE.Portal.Infrastructure.Persistence;

namespace PSMPE.Portal.Infrastructure.Services;

/// <summary>Creates dormant legacy accounts from the clean workbook. One transaction per row (when
/// the provider is relational), so one bad row never blocks the rest. Safe to rerun: a row whose
/// MembershipNo already exists is skipped.</summary>
public class LegacyImportService(
    ApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    IFileStorageService storage,
    IAuditLogService auditLog,
    ILogger<LegacyImportService> logger) : ILegacyImportService
{
    public const string PlaceholderDomain = "invalid.local";

    public static string PlaceholderEmail(string membershipNo) => $"legacy-{membershipNo.ToLowerInvariant()}@{PlaceholderDomain}";

    public async Task<IReadOnlyList<LegacyImportOutcome>> ImportAsync(
        IReadOnlyList<LegacyMemberRow> rows, IReadOnlyDictionary<string, string> chapterMap,
        LegacyImportOptions options, CancellationToken cancellationToken = default)
    {
        var problems = LegacyRowValidator.Validate(rows);
        var chapters = await db.Chapters.AsNoTracking().ToListAsync(cancellationToken);
        var outcomes = new List<LegacyImportOutcome>(rows.Count);

        for (var i = 0; i < rows.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = rows[i];
            LegacyImportOutcome Outcome(LegacyImportResult result, string? detail) => new(row.MembershipNo, row.SourceRef, result, detail);

            if (problems[i].Count > 0) { outcomes.Add(Outcome(LegacyImportResult.Skipped, string.Join(",", problems[i]))); continue; }
            if (!row.Keep) { outcomes.Add(Outcome(LegacyImportResult.Skipped, "NOT_KEPT")); continue; }

            var membershipNo = row.MembershipNo.ToUpperInvariant();
            var lowerNo = membershipNo.ToLowerInvariant();
            if (await db.Members.AnyAsync(m => m.MembershipNo != null && m.MembershipNo.ToLower() == lowerNo, cancellationToken))
            {
                outcomes.Add(Outcome(LegacyImportResult.Skipped, "ALREADY_IMPORTED"));
                continue;
            }

            var email = ResolveEmail(row, membershipNo, options.MaskEmailsInbox);
            if (await userManager.FindByEmailAsync(email) is not null)
            {
                outcomes.Add(Outcome(LegacyImportResult.Skipped, "EXISTS_IN_PORTAL"));
                continue;
            }

            if (options.DryRun) { outcomes.Add(Outcome(LegacyImportResult.WouldCreate, null)); continue; }

            try
            {
                var chapterId = ResolveChapterId(row.ChapterRaw, chapterMap, chapters);
                await CreateAsync(row, membershipNo, email, chapterId, options, cancellationToken);
                outcomes.Add(Outcome(LegacyImportResult.Created, null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Legacy import failed for {MembershipNo}", membershipNo);
                db.ChangeTracker.Clear();
                outcomes.Add(Outcome(LegacyImportResult.Failed, ex.Message));
            }
        }

        return outcomes;
    }

    private async Task CreateAsync(LegacyMemberRow row, string membershipNo, string email, Guid? chapterId,
        LegacyImportOptions options, CancellationToken cancellationToken)
    {
        // Resolve the photo first: a missing file fails the row before anything is written.
        string? photoPath = null;
        if (row.Photo != "")
        {
            photoPath = Path.Combine(options.PhotoDirectory ?? "", row.Photo);
            if (!File.Exists(photoPath)) throw new FileNotFoundException($"Photo file not found: {row.Photo}");
        }

        await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        string? savedKey = null;
        try
        {
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                DisplayName = $"{row.FirstName} {row.LastName}".Trim(),
                EmailConfirmed = false,
                IsLegacyImport = true,
                LegacyImportBatch = options.Batch,
            };
            ThrowIfFailed(await userManager.CreateAsync(user));
            ThrowIfFailed(await userManager.AddToRoleAsync(user, RoleNames.Member));

            var member = LegacyMemberMapper.ToMember(row, user.Id, chapterId, DateTimeOffset.UtcNow);
            db.Members.Add(member);

            if (photoPath is not null)
            {
                var ext = Path.GetExtension(photoPath).ToLowerInvariant();
                savedKey = $"{user.Id}/legacy-photo{ext}";
                await using var file = File.OpenRead(photoPath);
                await storage.SaveAsync(savedKey, file, cancellationToken);
                db.MemberUploads.Add(new MemberUpload
                {
                    UserId = user.Id,
                    Kind = UploadKind.Photo,
                    StorageKey = savedKey,
                    ContentType = ext == ".png" ? "image/png" : "image/jpeg",
                });
            }

            await db.SaveChangesAsync(cancellationToken);
            if (tx is not null) await tx.CommitAsync(cancellationToken);

            await auditLog.RecordAsync("legacy.import", actorUserId: null, actorIp: null, "Member", member.Id,
                JsonSerializer.Serialize(new { membershipNo, batch = options.Batch, source = row.SourceRef }), cancellationToken);
        }
        catch
        {
            if (savedKey is not null) await storage.DeleteAsync(savedKey, CancellationToken.None);
            throw;
        }
    }

    public Task<LegacyRollbackSummary> RollbackAsync(string batch, CancellationToken cancellationToken = default) =>
        throw new NotImplementedException("Implemented in Task 14.");

    private static string ResolveEmail(LegacyMemberRow row, string membershipNo, string? maskInbox)
    {
        if (row.Email == "") return PlaceholderEmail(membershipNo);
        if (string.IsNullOrWhiteSpace(maskInbox)) return row.Email.ToLowerInvariant();
        var at = maskInbox.IndexOf('@');
        return $"{maskInbox[..at]}+{membershipNo.ToLowerInvariant()}{maskInbox[at..]}".ToLowerInvariant();
    }

    private static Guid? ResolveChapterId(string chapterRaw, IReadOnlyDictionary<string, string> chapterMap, IReadOnlyList<Chapter> chapters)
    {
        if (chapterRaw == "" || !chapterMap.TryGetValue(chapterRaw.Trim().ToUpperInvariant(), out var portalName)) return null;
        return chapters.FirstOrDefault(c => string.Equals(c.Name, portalName.Trim(), StringComparison.OrdinalIgnoreCase))?.Id;
    }

    private static void ThrowIfFailed(IdentityResult result)
    {
        if (!result.Succeeded) throw new InvalidOperationException(string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}
```

The `RollbackAsync` stub is replaced in Task 14 — it is never shipped like this.

- [ ] **Step 4: Register it**

In `DependencyInjection.AddInfrastructure`, after `services.AddScoped<IMembershipLifecycleService, MembershipLifecycleService>();` add:
```csharp
        services.AddScoped<PSMPE.Portal.Application.LegacyImport.ILegacyImportService, LegacyImportService>();
```

- [ ] **Step 5: Run test to verify it passes**

Run: `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --filter LegacyImportServiceTests`
Expected: PASS (9 tests). If `NoEmail_UsesPlaceholder` fails on email validation, check Identity's `RequireUniqueEmail` validator accepts `@invalid.local` (it does — only syntax is checked).

- [ ] **Step 6: Commit**

```bash
git add src/PSMPE.Portal.Infrastructure/Services/LegacyImportService.cs src/PSMPE.Portal.Infrastructure/DependencyInjection.cs tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport
git commit -m "feat(legacy-import): import service creating dormant legacy accounts"
```

---

### Task 14: Rollback

Removes a batch's accounts that are still unclaimed. A member with any payment or event registration is kept (and counted) so no financial history is destroyed.

**Files:**
- Modify: `src/PSMPE.Portal.Infrastructure/Services/LegacyImportService.cs`
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyImportServiceTests.cs`

- [ ] **Step 1: Write the failing test** (append to the test class)

```csharp
    [Fact]
    public async Task Rollback_RemovesOnlyUnclaimedAccountsOfThatBatch()
    {
        var batch = $"rb-{Guid.NewGuid():N}";
        var unclaimed = NewNo();
        var claimed = NewNo();
        var otherBatch = NewNo();
        var withPayment = NewNo();
        await ImportAsync(new LegacyImportOptions(batch, false, null, null), null,
            Row(unclaimed, $"{Guid.NewGuid()}@example.com"), Row(claimed, $"{Guid.NewGuid()}@example.com"),
            Row(withPayment, $"{Guid.NewGuid()}@example.com"));
        await ImportAsync(new LegacyImportOptions("other-batch", false, null, null), null, Row(otherBatch, $"{Guid.NewGuid()}@example.com"));

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var claimedMember = await db.Members.Include(m => m.User).SingleAsync(m => m.MembershipNo == claimed);
            claimedMember.User.LegacyClaimedAt = DateTimeOffset.UtcNow;
            var payer = await db.Members.SingleAsync(m => m.MembershipNo == withPayment);
            db.Payments.Add(new Payment { MemberId = payer.Id, Kind = PaymentKind.Renewal, Amount = 100, PaidOn = new DateOnly(2026, 11, 1) });
            await db.SaveChangesAsync();
        }

        LegacyRollbackSummary summary;
        using (var scope = _factory.Services.CreateScope())
        {
            summary = await scope.ServiceProvider.GetRequiredService<ILegacyImportService>().RollbackAsync(batch);
        }

        Assert.Equal(1, summary.Removed);
        Assert.Equal(1, summary.KeptBecauseOfActivity);
        using var check = _factory.Services.CreateScope();
        var checkDb = check.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await checkDb.Members.AnyAsync(m => m.MembershipNo == unclaimed));
        Assert.True(await checkDb.Members.AnyAsync(m => m.MembershipNo == claimed));
        Assert.True(await checkDb.Members.AnyAsync(m => m.MembershipNo == withPayment));
        Assert.True(await checkDb.Members.AnyAsync(m => m.MembershipNo == otherBatch));
    }
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --filter Rollback_RemovesOnlyUnclaimedAccountsOfThatBatch`
Expected: FAIL — `NotImplementedException`.

- [ ] **Step 3: Implement** (replace the stub in `LegacyImportService`)

```csharp
    public async Task<LegacyRollbackSummary> RollbackAsync(string batch, CancellationToken cancellationToken = default)
    {
        var users = await db.Users
            .Where(u => u.IsLegacyImport && u.LegacyImportBatch == batch && u.LegacyClaimedAt == null)
            .ToListAsync(cancellationToken);

        int removed = 0, kept = 0;
        foreach (var user in users)
        {
            var member = await db.Members.FirstOrDefaultAsync(m => m.UserId == user.Id, cancellationToken);
            if (member is not null
                && (await db.Payments.AnyAsync(p => p.MemberId == member.Id, cancellationToken)
                    || await db.EventRegistrations.AnyAsync(r => r.MemberId == member.Id, cancellationToken)))
            {
                kept++;
                continue;
            }

            var uploads = await db.MemberUploads.Where(u => u.UserId == user.Id).ToListAsync(cancellationToken);
            foreach (var upload in uploads) await storage.DeleteAsync(upload.StorageKey, cancellationToken);
            db.MemberUploads.RemoveRange(uploads);
            if (member is not null) db.Members.Remove(member);
            await db.SaveChangesAsync(cancellationToken);

            var result = await userManager.DeleteAsync(user);
            if (!result.Succeeded)
            {
                logger.LogError("Rollback could not delete user {UserId}: {Errors}", user.Id, string.Join("; ", result.Errors.Select(e => e.Description)));
                continue;
            }

            await auditLog.RecordAsync("legacy.rollback", null, null, "User", user.Id,
                JsonSerializer.Serialize(new { batch, membershipNo = member?.MembershipNo }), cancellationToken);
            removed++;
        }

        return new LegacyRollbackSummary(removed, kept);
    }
```

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --filter LegacyImportServiceTests`
Expected: PASS (10 tests).

- [ ] **Step 5: Commit**

```bash
git add src/PSMPE.Portal.Infrastructure/Services/LegacyImportService.cs tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyImportServiceTests.cs
git commit -m "feat(legacy-import): rollback unclaimed accounts of an import batch"
```

---

### Task 15: `legacy-import` command on the WebAPI binary

Runs inside the normal host (same config, database, uploads), never starts the web server or background jobs.

**Files:**
- Create: `src/PSMPE.Portal.WebAPI/Commands/LegacyImportCommand.cs`
- Modify: `src/PSMPE.Portal.WebAPI/Program.cs`
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyImportCommandTests.cs`

- [ ] **Step 1: Write the failing test**

```csharp
using PSMPE.Portal.WebAPI.Commands;

namespace PSMPE.Portal.WebAPI.IntegrationTests.LegacyImport;

public class LegacyImportCommandTests
{
    [Fact]
    public void IsInvocation_OnlyForTheCommandName()
    {
        Assert.True(LegacyImportCommand.IsInvocation(["legacy-import", "--file", "x.xlsx"]));
        Assert.False(LegacyImportCommand.IsInvocation([]));
        Assert.False(LegacyImportCommand.IsInvocation(["--urls", "http://*:8080"]));
    }

    [Fact]
    public void Parse_ImportArguments()
    {
        var a = LegacyImportCommand.Parse(["legacy-import", "--file", "/legacy/clean.xlsx", "--photos", "/legacy/photos",
            "--batch", "pass1", "--dry-run", "--mask-emails", "qa@example.com", "--report", "/legacy/r.xlsx"]);

        Assert.Null(a.Error);
        Assert.Equal("/legacy/clean.xlsx", a.File);
        Assert.Equal("/legacy/photos", a.PhotoDirectory);
        Assert.Equal("pass1", a.Batch);
        Assert.True(a.DryRun);
        Assert.Equal("qa@example.com", a.MaskEmailsInbox);
        Assert.Equal("/legacy/r.xlsx", a.ReportPath);
    }

    [Fact]
    public void Parse_Rollback()
    {
        var a = LegacyImportCommand.Parse(["legacy-import", "--rollback", "pass1"]);
        Assert.Null(a.Error);
        Assert.Equal("pass1", a.RollbackBatch);
    }

    [Theory]
    [InlineData(new[] { "legacy-import" })]
    [InlineData(new[] { "legacy-import", "--file", "x.xlsx" })]
    [InlineData(new[] { "legacy-import", "--file", "x.xlsx", "--batch", "b", "--bogus" })]
    [InlineData(new[] { "legacy-import", "--file", "x.xlsx", "--batch", "b", "--mask-emails", "not-an-email" })]
    public void Parse_Errors(string[] args) => Assert.NotNull(LegacyImportCommand.Parse(args).Error);
}
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --filter LegacyImportCommandTests`
Expected: FAIL — `LegacyImportCommand` does not exist.

- [ ] **Step 3: Implement**

`src/PSMPE.Portal.WebAPI/Commands/LegacyImportCommand.cs`:
```csharp
using PSMPE.Portal.Application.LegacyImport;

namespace PSMPE.Portal.WebAPI.Commands;

/// <summary>
/// `dotnet PSMPE.Portal.WebAPI.dll legacy-import ...` - imports the clean legacy workbook (or rolls
/// a batch back) using the app's own configuration and services, then exits without starting the
/// web server. See docs/legacy-import-runbook.md.
/// </summary>
public static class LegacyImportCommand
{
    public const string Name = "legacy-import";

    public const string Usage = """
        Usage:
          legacy-import --file <clean.xlsx> --batch <name> [--photos <dir>] [--dry-run] [--mask-emails <inbox>] [--report <out.xlsx>]
          legacy-import --rollback <batch>
        """;

    public sealed record Arguments(
        string? File, string? PhotoDirectory, string? Batch, bool DryRun, string? MaskEmailsInbox,
        string? ReportPath, string? RollbackBatch, string? Error);

    public static bool IsInvocation(string[] args) => args.Length > 0 && args[0] == Name;

    public static Arguments Parse(string[] args)
    {
        string? file = null, photos = null, batch = null, mask = null, report = null, rollback = null;
        var dryRun = false;

        for (var i = 1; i < args.Length; i++)
        {
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (args[i])
            {
                case "--file": file = Next(); break;
                case "--photos": photos = Next(); break;
                case "--batch": batch = Next(); break;
                case "--mask-emails": mask = Next(); break;
                case "--report": report = Next(); break;
                case "--rollback": rollback = Next(); break;
                case "--dry-run": dryRun = true; break;
                default: return Fail($"Unknown argument '{args[i]}'.");
            }
        }

        if (rollback is not null) return new(null, null, null, false, null, null, rollback, null);
        if (string.IsNullOrWhiteSpace(file)) return Fail("--file is required.");
        if (string.IsNullOrWhiteSpace(batch)) return Fail("--batch is required.");
        if (mask is not null && !LegacyRowValidator.IsValidEmail(mask)) return Fail("--mask-emails must be an email address.");

        return new(file, photos, batch, dryRun, mask, report, null, null);

        static Arguments Fail(string error) => new(null, null, null, false, null, null, null, error);
    }

    public static async Task<int> RunAsync(IServiceProvider services, string[] args, TextWriter output)
    {
        var a = Parse(args);
        if (a.Error is not null)
        {
            await output.WriteLineAsync($"{a.Error}\n{Usage}");
            return 2;
        }

        using var scope = services.CreateScope();
        var importer = scope.ServiceProvider.GetRequiredService<ILegacyImportService>();

        if (a.RollbackBatch is not null)
        {
            var summary = await importer.RollbackAsync(a.RollbackBatch);
            await output.WriteLineAsync($"Rollback '{a.RollbackBatch}': removed {summary.Removed}, kept {summary.KeptBecauseOfActivity} with payments/registrations.");
            return 0;
        }

        var workbook = LegacyWorkbookReader.Read(a.File!);
        await output.WriteLineAsync($"Read {workbook.Rows.Count} rows from {a.File}{(a.DryRun ? " (DRY RUN - nothing will be written)" : "")}.");

        var outcomes = await importer.ImportAsync(workbook.Rows, workbook.ChapterMap,
            new LegacyImportOptions(a.Batch!, a.DryRun, a.PhotoDirectory, a.MaskEmailsInbox));

        var reportPath = a.ReportPath ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(a.File!))!,
            $"legacy-import-report-{a.Batch}-{DateTime.UtcNow:yyyyMMdd-HHmmss}{(a.DryRun ? "-dryrun" : "")}.xlsx");
        LegacyImportReportWriter.Write(reportPath, outcomes);

        foreach (var group in outcomes.GroupBy(o => o.Result).OrderBy(g => g.Key))
        {
            await output.WriteLineAsync($"{group.Key}: {group.Count()}");
        }
        await output.WriteLineAsync($"Report: {reportPath}");
        return outcomes.Any(o => o.Result == LegacyImportResult.Failed) ? 1 : 0;
    }
}
```

- [ ] **Step 4: Hook into `Program.cs`**

Add `using PSMPE.Portal.WebAPI.Commands;` with the other usings. Directly after `var app = builder.Build();` insert:
```csharp
// One-off admin command (see docs/legacy-import-runbook.md). Runs before the HTTP pipeline, the
// seeding block and app.Run, so no web server or background job starts.
if (LegacyImportCommand.IsInvocation(args))
{
    return await LegacyImportCommand.RunAsync(app.Services, args, Console.Out);
}
```
Because a top-level `return <int>` now exists, the program's normal path implicitly returns 0 after `app.Run()` — no other change needed.

- [ ] **Step 5: Run tests and a smoke run**

Run: `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --filter LegacyImportCommandTests`
Expected: PASS.

Run: `dotnet run --project src/PSMPE.Portal.WebAPI -- legacy-import`
Expected: prints `--file is required.` and the usage text; exit code 2; no web server starts.

- [ ] **Step 6: Run the full test suite**

Run: `dotnet test`
Expected: everything PASSES (confirms the `Program.cs` change didn't break `WebApplicationFactory<Program>`).

- [ ] **Step 7: Commit**

```bash
git add src/PSMPE.Portal.WebAPI/Commands src/PSMPE.Portal.WebAPI/Program.cs tests/PSMPE.Portal.WebAPI.IntegrationTests/LegacyImport/LegacyImportCommandTests.cs
git commit -m "feat(legacy-import): legacy-import command mode on the WebAPI binary"
```

---

## Part D — Email guards

### Task 16: Admin resend/verify guards

Unclaimed legacy accounts must never receive a verification email (bulk or single) and must not be manually verified — the claim flow (Plan 2) is their only way in. `ForgotPassword` and admin `SendPasswordReset` already refuse unconfirmed accounts, so they need no change.

**Files:**
- Modify: `src/PSMPE.Portal.WebAPI/Controllers/AdminController.cs`
- Test: `tests/PSMPE.Portal.WebAPI.IntegrationTests/Admin/AdminControllerTests.cs`

- [ ] **Step 1: Write the failing tests** (append inside `AdminControllerTests`)

```csharp
    private async Task<ApplicationUser> CreateUnclaimedLegacyUserAsync()
    {
        var user = await CreateUserAsync(RoleNames.Member);
        user.IsLegacyImport = true;
        await _userManager.UpdateAsync(user);
        return user;
    }

    [Fact]
    public async Task ResendVerificationToAll_SkipsUnclaimedLegacyAccounts()
    {
        var legacy = await CreateUnclaimedLegacyUserAsync();
        var normal = await CreateUserAsync(RoleNames.Member);
        var sender = new TestSupport.RecordingEmailSender();
        var controller = CreateController(sender, callerRoles: RoleNames.SuperAdmin);

        await controller.ResendVerificationToAllUnverified(CancellationToken.None);

        Assert.DoesNotContain(legacy.Email, sender.Recipients);
        Assert.Contains(normal.Email, sender.Recipients);
    }

    [Fact]
    public async Task ResendVerification_ToUnclaimedLegacyAccount_IsRefused()
    {
        var legacy = await CreateUnclaimedLegacyUserAsync();
        var sender = new TestSupport.RecordingEmailSender();
        var controller = CreateController(sender, callerRoles: RoleNames.SuperAdmin);

        var result = await controller.ResendVerificationEmail(legacy.Id);

        var bad = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Contains("LEGACY_UNCLAIMED", System.Text.Json.JsonSerializer.Serialize(bad.Value));
        Assert.Empty(sender.Recipients);
    }

    [Fact]
    public async Task VerifyEmail_OnUnclaimedLegacyAccount_IsRefused()
    {
        var legacy = await CreateUnclaimedLegacyUserAsync();

        var result = await _controller.VerifyEmail(legacy.Id);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.False((await _userManager.FindByIdAsync(legacy.Id.ToString()))!.EmailConfirmed);
    }

    [Fact]
    public async Task ResendVerification_ToClaimedLegacyAccount_IsAllowed()
    {
        var legacy = await CreateUnclaimedLegacyUserAsync();
        legacy.LegacyClaimedAt = DateTimeOffset.UtcNow;
        await _userManager.UpdateAsync(legacy);
        var sender = new TestSupport.RecordingEmailSender();

        await CreateController(sender, callerRoles: RoleNames.SuperAdmin).ResendVerificationEmail(legacy.Id);

        Assert.Contains(legacy.Email, sender.Recipients);
    }
```

- [ ] **Step 2: Run tests to verify they fail**

Run: `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --filter "FullyQualifiedName~AdminControllerTests&(FullyQualifiedName~Legacy)"`
Expected: the three "Skips/Refused" tests FAIL; the "Allowed" test passes.

- [ ] **Step 3: Implement**

In `AdminController`, add a private helper near `IsSuperAdminAccountAsync`:
```csharp
    private static bool IsUnclaimedLegacy(ApplicationUser user) => user.IsLegacyImport && user.LegacyClaimedAt is null;

    private BadRequestObjectResult LegacyUnclaimedResult() => BadRequest(new
    {
        message = "This is an unclaimed legacy member record. Use the legacy claim process instead.",
        code = "LEGACY_UNCLAIMED",
    });
```

In `ResendVerificationToAllUnverified`, change the query:
```csharp
        var candidates = await userManager.Users
            .Where(u => !u.EmailConfirmed && u.Email != null && !(u.IsLegacyImport && u.LegacyClaimedAt == null))
            .OrderBy(u => u.CreatedAt)
            .ToListAsync(cancellationToken);
```

In `ResendVerificationEmail(Guid id)`, directly after the `NotFound()` check, add:
```csharp
        if (IsUnclaimedLegacy(user))
        {
            return LegacyUnclaimedResult();
        }
```

In `VerifyEmail(Guid id)`, directly after the Super Admin `Forbid()` block, add the same three lines.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/PSMPE.Portal.WebAPI.IntegrationTests --filter AdminControllerTests`
Expected: PASS (all, including the existing bulk-resend tests).

- [ ] **Step 5: Commit**

```bash
git add src/PSMPE.Portal.WebAPI/Controllers/AdminController.cs tests/PSMPE.Portal.WebAPI.IntegrationTests/Admin/AdminControllerTests.cs
git commit -m "feat(legacy-import): keep verification emails away from unclaimed legacy accounts"
```

---

### Task 17: Renewal reminder guard

Staff may mark a legacy row Active with a renewal date; until that member claims the account, reminders must not go out.

**Files:**
- Modify: `src/PSMPE.Portal.Infrastructure/Services/MembershipLifecycleService.cs:34`
- Test: `tests/PSMPE.Portal.Infrastructure.UnitTests/Services/MembershipLifecycleServiceTests.cs`

- [ ] **Step 1: Write the failing test** (append inside `MembershipLifecycleServiceTests`)

```csharp
    [Fact]
    public async Task ProcessDailyAsync_UnclaimedLegacyMember_GetsNoReminder_ClaimedOneDoes()
    {
        await using var db = _dbFactory.CreateContext();
        await SeedGracePeriodConfigAsync(db);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var unclaimed = BuildActiveMember(today.AddDays(7));
        unclaimed.User.IsLegacyImport = true;
        var claimed = BuildActiveMember(today.AddDays(7));
        claimed.User.IsLegacyImport = true;
        claimed.User.LegacyClaimedAt = DateTimeOffset.UtcNow;
        db.Members.AddRange(unclaimed, claimed);
        await db.SaveChangesAsync();
        var emailSender = new RecordingEmailSender();

        await CreateService(db, emailSender, new FakeDateTimeProvider(DateTimeOffset.UtcNow)).ProcessDailyAsync();

        var sent = Assert.Single(emailSender.Sent);
        Assert.Equal(claimed.User.Email, sent.To);
    }
```

- [ ] **Step 2: Run test to verify it fails**

Run: `dotnet test tests/PSMPE.Portal.Infrastructure.UnitTests --filter UnclaimedLegacyMember`
Expected: FAIL — two emails sent.

- [ ] **Step 3: Implement**

In `MembershipLifecycleService.SendRemindersAsync`, change the `Where`:
```csharp
            .Where(m => m.Status == MembershipStatus.Active && m.RenewalDueDate != null
                && !(m.User.IsLegacyImport && m.User.LegacyClaimedAt == null))
```
Leave `FlipExpiredMembersAsync` unchanged — status housekeeping still applies to legacy members; only email is suppressed.

- [ ] **Step 4: Run tests to verify they pass**

Run: `dotnet test tests/PSMPE.Portal.Infrastructure.UnitTests`
Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add src/PSMPE.Portal.Infrastructure/Services/MembershipLifecycleService.cs tests/PSMPE.Portal.Infrastructure.UnitTests/Services/MembershipLifecycleServiceTests.cs
git commit -m "feat(legacy-import): no renewal reminders for unclaimed legacy members"
```

---

## Part E — Runbook and spec amendments

### Task 18: Runbook, spec update, local rehearsal

**Files:**
- Create: `docs/legacy-import-runbook.md`
- Modify: `docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md`

- [ ] **Step 1: Write the runbook**

`docs/legacy-import-runbook.md`:
````markdown
# Legacy Member Import — Runbook

Spec: `docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md`.
All working files live in `scratch/legacy-import/` (git-ignored). They contain personal data:
never commit, attach or share them.

## 0. Prerequisites
- The release containing the `AddLegacyImportFields` migration is deployed and the backend has
  started at least once (startup applies migrations).
- Node 20+ for the extract step.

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
```bash
docker compose run --rm -v /opt/psmpe/legacy-import:/legacy backend legacy-import \
  --file /legacy/PSMPE-legacy-members-clean.xlsx --photos /legacy/photos --batch pass1 \
  --mask-emails <test-inbox@yourdomain> --dry-run
```
Repeat without `--dry-run`. **`--mask-emails` is mandatory on staging** so no real member can be
emailed from it.

## 4. Production
1. Full backup: `scripts/backup-production.sh` (database + uploads). Confirm both files exist.
2. Dry run (same command as staging, **without** `--mask-emails`), review the report.
3. Real run. Keep the report until staff sign off, then delete it.

## 5. Pass 2
After the Review tab is cleaned: backup → dry run → real run with `--batch pass2`. Rows already
imported are skipped automatically.

## Rollback
```bash
docker compose run --rm backend legacy-import --rollback pass1
```
Removes only that batch's accounts that are still unclaimed and have no payments/registrations.
Restoring the backup is the last resort, and only right after a run.
````

- [ ] **Step 2: Amend the spec**

In `docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md`:
- §4 Members table: add rows `EmailAsListed` (raw email cell) and `BirthdateAsListed` (raw birthday cell) — the validator compares them with the cleaned columns.
- §4 Duplicates: replace "the kept row is marked `Keep = Y` (the most complete one by default)" with: "When all versions of a PE number have the same name, the most complete one gets `Keep = Y`. When names differ, none does and the group waits for an admin (`DUP_ID` / `DUP_ID_NO_KEEP`)."
- §4 Flags table: add `BAD_STATUS` (blocking) and `DUP_ID_NO_KEEP` (blocking).
- §5: replace the "New console project `src/PSMPE.Portal.LegacyImport`" paragraph and command block with: "A `legacy-import` command mode on the WebAPI binary (`dotnet PSMPE.Portal.WebAPI.dll legacy-import …`, or `docker compose run --rm backend legacy-import …`), so it uses the same configuration, database and uploads volume as the running app. See `docs/legacy-import-runbook.md`."
- §6: note that `MustChangePassword`, `LegacyValidatedAt`, `LegacyValidatedByUserId` and `LegacyFollowUp` arrive with Plans 2 and 3.

- [ ] **Step 3: Local rehearsal against a production copy**

Follow runbook §1–§2 end to end. Record in the PR description: Cards / Kept / Created / Skipped-by-reason counts from the report, and the 20-record spot-check result. Do not paste personal data.

- [ ] **Step 4: Commit**

```bash
git add docs/legacy-import-runbook.md docs/superpowers/specs/2026-11-29-legacy-member-migration-design.md
git commit -m "docs(legacy-import): runbook and spec amendments for Plan 1"
```
