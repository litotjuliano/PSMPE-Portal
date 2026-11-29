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

module.exports = { isoDate, expandYear, parseIdCell, normalizeEmail, parseName, parseBirthdate, pairLicenses, normalizeMemberClass };
