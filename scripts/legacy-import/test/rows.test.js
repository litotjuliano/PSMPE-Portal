const test = require('node:test');
const assert = require('node:assert/strict');
const { cardToRow, finalizeRows, needsReview, BLOCKING } = require('../lib/rows');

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

test('needsReview covers rows with no valid PE number', () => {
  const rows = finalizeRows([cardToRow(card({ idRaw: '' })), cardToRow(card({ idRaw: 'garbage' })), cardToRow(card({ idRaw: 'PE 0020' }))]);
  assert.ok(needsReview(rows[0]) && needsReview(rows[1]));
  assert.equal(needsReview(rows[2]), false);
});

test('deceased marker does not make the same person look different', () => {
  const rows = finalizeRows([
    cardToRow(card({ nameRaw: 'SANTOS, JUAN P. (deceased Feb. 2012)' })),
    cardToRow(card({ sheet: 'other', fields: { residence: '', cell: '' } })),
  ]);
  assert.equal(rows.filter((r) => r.Keep === 'Y').length, 1);
  assert.ok(rows.every((r) => !r.Flags.split(',').includes('DUP_ID')));
});

test('merge copies deceased status and a missing email onto the kept row', () => {
  const base = { licenses: 'RMP', prcNo: '1234', chapter: 'Naga', position: 'FM' };
  const dead = cardToRow(card({ sheet: 'other', nameRaw: 'SANTOS, JUAN P. (+) 1/2/15', fields: { ...base } }));
  const full = cardToRow(card({ fields: { ...base, residence: '12 Mabini St.', cell: '0917-0000000', email: '' } }));
  const withMail = cardToRow(card({ sheet: 'third', fields: { ...base, email: 'juan@example.com' } }));
  const rows = finalizeRows([dead, full, withMail]);
  const kept = rows.find((r) => r.Keep === 'Y');
  assert.equal(kept.SourceSheet, 'main');
  assert.equal(kept.Deceased, 'Y');
  assert.equal(kept.DeceasedOn, '1/2/15');
  assert.equal(kept.Status, 'Deactivated');
  assert.equal(kept.Email, 'juan@example.com');
  assert.ok(!kept.Flags.includes('NO_EMAIL'));
});
