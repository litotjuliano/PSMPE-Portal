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
