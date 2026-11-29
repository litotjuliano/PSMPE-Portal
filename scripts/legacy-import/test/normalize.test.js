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
