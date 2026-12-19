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
const lettersOnly = (x) => x.toUpperCase().replace(/[^A-ZÑ]/g, '');
function nameKey(r) {
  if (r.LastName && r.FirstName) return lettersOnly(r.LastName + r.FirstName + r.MiddleInitial);
  let s = r.FullNameAsListed.replace(/\([^)]*\)/g, ' ');
  if (r.NameNote) s = s.replace(r.NameNote, ' ');
  return lettersOnly(s);
}

function mergeInto(best, group) {
  const dead = group.filter((r) => r.Deceased === 'Y');
  if (dead.length) {
    best.Deceased = 'Y';
    best.DeceasedOn = best.DeceasedOn || dead.map((r) => r.DeceasedOn).find(Boolean) || '';
    best.Status = 'Deactivated';
  }
  if (!best.Email) {
    const other = group.find((r) => r.Email);
    if (other) { best.Email = other.Email; best.EmailAsListed = other.EmailAsListed; }
  }
}

function finalizeRows(rows) {
  const dupIds = [];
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
      mergeInto(best, group);
    } else {
      dupIds.push(...group);
    }
  }

  const flagsByRow = new Map(rows.map((r) => [r, rowFlags(r)]));
  dupIds.forEach((r) => flagsByRow.get(r).push('DUP_ID'));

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

/** Rows the admin must look at: kept-but-blocked, plus rows that can never be kept (no valid ID, or clashing ID). */
function needsReview(r) {
  const flags = r.Flags.split(',');
  return (r.Keep === 'Y' && isBlocked(r)) || flags.includes('DUP_ID') || flags.includes('MISSING_ID');
}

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

module.exports = { cardToRow, finalizeRows, isBlocked, needsReview, chapterList, summary, BLOCKING };
