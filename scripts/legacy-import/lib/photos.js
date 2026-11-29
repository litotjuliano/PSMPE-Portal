'use strict';

/** @returns {Map<imageId, card>} */
function assignPhotos(cards, anchors) {
  const result = new Map();
  for (const a of anchors) {
    let best = null;
    for (const card of cards) {
      if (card.sheet !== a.sheet) continue;
      if (a.col < card.col || a.col >= card.col + 3) continue;
      // In the real directory photos are often anchored 1-3 rows above the card's name row.
      if (card.top - 3 > a.row) continue;
      if (!best || card.top > best.top) best = card;
    }
    if (best) result.set(a.imageId, best);
  }
  return result;
}

module.exports = { assignPhotos };
