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
