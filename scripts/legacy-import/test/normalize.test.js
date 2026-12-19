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

test('parseName: titles in the given part stay unsplit', () => {
  for (const raw of ['SANTOS, ENGR. JUAN P.', 'SANTOS, DR. JUAN P.', 'SANTOS, ATTY JUAN P.', 'SANTOS, ARCH. JUAN P.', 'SANTOS, PROF. JUAN P.']) {
    const r = n.parseName(raw);
    assert.equal(r.lastName, '', raw); assert.equal(r.firstName, '', raw); assert.equal(r.middleInitial, '', raw);
    assert.equal(r.fullNameAsListed, raw);
  }
});

test('parseName: two trailing initials stay unsplit', () => {
  for (const raw of ['SANTOS, JUAN D. P.', 'SANTOS, JUAN P. Q.']) {
    const r = n.parseName(raw);
    assert.equal(r.lastName, '', raw); assert.equal(r.firstName, '', raw); assert.equal(r.middleInitial, '', raw);
  }
});

test('parseName: unrecognised trailing text leaves the whole name unsplit', () => {
  const r = n.parseName('SANTOS, MARIA B. CRUZ');
  assert.equal(r.lastName, ''); assert.equal(r.firstName, ''); assert.equal(r.middleInitial, ''); assert.equal(r.nameNote, '');
  const ok = n.parseName('SANTOS, JOSE R. RETIRED');
  assert.equal(ok.lastName, 'Santos'); assert.equal(ok.nameNote, 'RETIRED');
});

test('parseName: leading initial in given part is allowed', () => {
  const r = n.parseName('SANTOS, J. PABLO R.');
  assert.equal(r.lastName, 'Santos'); assert.equal(r.firstName, 'J. Pablo'); assert.equal(r.middleInitial, 'R.');
});

test('parseBirthdate: serial range and two-digit years', () => {
  assert.equal(n.parseBirthdate('1978'), '');
  assert.equal(n.parseBirthdate(0), '');
  assert.equal(n.parseBirthdate(-5), '');
  assert.equal(n.parseBirthdate(99999), '');
  assert.equal(n.parseBirthdate('99999'), '');
  assert.equal(n.parseBirthdate(23836), '1965-04-04');
  assert.equal(n.parseBirthdate('5/21/25'), '1925-05-21');
  assert.equal(n.parseBirthdate('5/21/05'), '2005-05-21');
});

test('normalizeEmail: strips wrapping punctuation, rejects double dots in domain', () => {
  assert.equal(n.normalizeEmail('juan@yahoo.com.').email, 'juan@yahoo.com');
  assert.equal(n.normalizeEmail('<a@b.com>').email, 'a@b.com');
  assert.equal(n.normalizeEmail('"a@b.com"').email, 'a@b.com');
  assert.equal(n.normalizeEmail('a@b..com').email, '');
});

test('pairLicenses: unaligned numbers are never dropped', () => {
  assert.deepEqual(n.pairLicenses('ME/RMP', '57419'), { prcLicenseNo: '', otherLicenses: 'ME; PRC No. 57419' });
  assert.deepEqual(n.pairLicenses('RMP', '9952/1234'), { prcLicenseNo: '9952', otherLicenses: 'PRC No. 1234' });
});

test('normalizeMemberClass: dotted abbreviations', () => {
  assert.equal(n.normalizeMemberClass('F.M.'), 'Full');
  assert.equal(n.normalizeMemberClass('A.M.'), 'Associate');
});

test('normalizeEmail: characters Identity cannot use as a username become BAD (empty email, asListed kept)', () => {
  assert.deepEqual(n.normalizeEmail("o'brien@gmail.com"), { asListed: "o'brien@gmail.com", email: '' });
  assert.deepEqual(n.normalizeEmail('muñoz@gmail.com'), { asListed: 'muñoz@gmail.com', email: '' });
  assert.equal(n.normalizeEmail('a.b+c@sub.example.ph').email, 'a.b+c@sub.example.ph');
});
