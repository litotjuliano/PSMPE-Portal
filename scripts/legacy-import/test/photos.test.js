const test = require('node:test');
const assert = require('node:assert/strict');
const { assignPhotos } = require('../lib/photos');

const cards = [
  { sheet: 's', row: 3, col: 1, top: 2 }, { sheet: 's', row: 3, col: 4, top: 2 },
  { sheet: 's', row: 24, col: 1, top: 21 }, { sheet: 's', row: 24, col: 4, top: 21 },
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

test('assignPhotos: a photo anchored at the name row belongs to that card, not the one above', () => {
  const result = assignPhotos(cards, [{ sheet: 's', row: 21, col: 2, imageId: 'n' }]);
  assert.equal(result.get('n'), cards[2]);
});

test('assignPhotos: a photo anchored 1 row above the next card name row goes to the next card', () => {
  const c = [{ sheet: 's', row: 45, col: 10, top: 44 }, { sheet: 's', row: 66, col: 10, top: 65 }];
  const result = assignPhotos(c, [{ sheet: 's', row: 64, col: 10, imageId: 'p' }]);
  assert.equal(result.get('p'), c[1]);
});

test('assignPhotos: tolerance is 3 rows above the name row', () => {
  const c = [{ sheet: 's', row: 45, col: 10, top: 44 }, { sheet: 's', row: 66, col: 10, top: 65 }];
  const result = assignPhotos(c, [
    { sheet: 's', row: 62, col: 10, imageId: 'in' },
    { sheet: 's', row: 61, col: 10, imageId: 'out' },
  ]);
  assert.equal(result.get('in'), c[1]);
  assert.equal(result.get('out'), c[0]);
});
