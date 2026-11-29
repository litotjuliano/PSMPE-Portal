'use strict';

const LABELS = [
  [/^I\.?D\.?\s*NO\b/i, 'id'],
  [/^Position\b/i, 'position'],
  [/^Licen[sc]es?\b/i, 'licenses'],
  [/^PRC\b/i, 'prcNo'],
  [/^Chapter\b/i, 'chapter'],
  [/^Address\s*\(res/i, 'residence'],
  [/^Address\s*\(off/i, 'office'],
  [/^Birth\s*(day|date)\b/i, 'birthday'],
  [/^Tel\b/i, 'telRes'],
  [/^(Ofc\b|\(Off)/i, 'ofc'],
  [/^Fax\b/i, 'fax'],
  [/^Cell\s*(fone|phone)?\b/i, 'cell'],
  [/^E-?\s*mail\b/i, 'email'],
  [/^YM\b/i, 'ym'],
];

function text(v) {
  if (v === null || v === undefined) return '';
  if (v instanceof Date) return v.toISOString().slice(0, 10);
  if (typeof v === 'object') {
    if (Array.isArray(v.richText)) return v.richText.map((t) => t.text).join('').trim();
    if (v.text !== undefined) return text(v.text);
    if (v.result !== undefined) return text(v.result);
    return '';
  }
  return String(v).replace(/\s+/g, ' ').trim();
}

function labelOf(v) {
  const t = text(v);
  for (const [re, key] of LABELS) if (re.test(t)) return key;
  return null;
}

function parseCards(grid, sheetName) {
  const get = (r, c) => grid.get(`${r},${c}`);
  const idCells = [];
  for (const [key, v] of grid) {
    if (labelOf(v) === 'id') {
      const [r, c] = key.split(',').map(Number);
      idCells.push([r, c]);
    }
  }
  const labelCols = [...new Set(idCells.map(([, c]) => c))].sort((a, b) => a - b);
  const nextLabelCol = (c) => labelCols.find((x) => x > c) ?? c + 3;

  function valueAt(r, c) {
    const parts = [];
    for (let cc = c + 1; cc < nextLabelCol(c); cc++) {
      const t = text(get(r, cc));
      if (t && t !== ':') parts.push(t);
    }
    return parts.join(' ');
  }
  function rawValueAt(r, c) {
    for (let cc = c + 1; cc < nextLabelCol(c); cc++) {
      const v = get(r, cc);
      if (text(v) && text(v) !== ':') return v;
    }
    return undefined;
  }
  const hasIdBelow = (r, c) => [1, 2, 3].some((d) => labelOf(get(r + d, c)) === 'id');

  const cards = [];
  for (const [idRow, c] of idCells.sort((a, b) => a[0] - b[0] || a[1] - b[1])) {
    let nameRaw = '';
    let top = idRow;
    for (const d of [1, 2, 3]) {
      const t = text(get(idRow - d, c));
      const isLabel = labelOf(t) !== null;
      if (t && (!isLabel || t.includes(','))) { nameRaw = t; top = idRow - d; break; }
      if (isLabel) break;
    }
    const idRaw = valueAt(idRow, c);
    const fields = {};
    const raw = {};
    let current = null;
    for (let r = idRow + 1; r <= idRow + 25; r++) {
      const labelText = text(get(r, c));
      if (labelText && hasIdBelow(r, c) && (!labelOf(labelText) || labelText.includes(','))) break; // next card's name
      const key = labelOf(labelText);
      if (key === 'id') break;
      const value = valueAt(r, c);
      if (key) {
        current = key;
        fields[key] = value;
        raw[key] = rawValueAt(r, c);
        continue;
      }
      const extra = [labelText, value].filter(Boolean).join(' ');
      if (current && extra) fields[current] = [fields[current], extra].filter(Boolean).join(', ');
    }
    if (!nameRaw && !idRaw) continue; // blank template
    cards.push({ sheet: sheetName, row: idRow, col: c, nameRow: top, top, nameRaw, idRaw, fields, raw });
  }
  return cards;
}

module.exports = { parseCards, text, labelOf };
