'use strict';

/** @returns {Map<imageId, card>} */
function assignPhotos(cards, anchors) {
  const result = new Map();
  for (const a of anchors) {
    let best = null;
    for (const card of cards) {
      if (card.sheet !== a.sheet) continue;
      if (a.col < card.col || a.col >= card.col + 3) continue;
      if (card.row > a.row + 1) continue;
      if (!best || card.row > best.row) best = card;
    }
    if (best) result.set(a.imageId, best);
  }
  return result;
}

module.exports = { assignPhotos };
