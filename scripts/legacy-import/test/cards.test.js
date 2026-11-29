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
