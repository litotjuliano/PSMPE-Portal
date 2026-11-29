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
