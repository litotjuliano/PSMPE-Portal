'use strict';

const pad2 = (x) => String(x).padStart(2, '0');

function isoDate(year, month, day) {
  const d = new Date(Date.UTC(year, month - 1, day));
  if (d.getUTCFullYear() !== year || d.getUTCMonth() !== month - 1 || d.getUTCDate() !== day) return '';
  return `${year}-${pad2(month)}-${pad2(day)}`;
}

function expandYear(y) {
  const n = Number(y);
  if (String(y).length === 4) return n;
  return n <= 30 ? 2000 + n : 1900 + n;
}

/** "PE 0565 3/6/17" -> { membershipNo: "PE0565", joinedOn: "2017-03-06" } (dates are M/D/Y). */
function parseIdCell(raw) {
  const s = String(raw ?? '').trim();
  const id = s.match(/P\.?\s*E\.?\s*-?\s*(\d{1,4})\b/i);
  if (!id) return { membershipNo: '', joinedOn: '' };
  const membershipNo = 'PE' + id[1].padStart(4, '0');
  const rest = s.slice(id.index + id[0].length);
  const d = rest.match(/(\d{1,2})\/(\d{1,2})\/(\d{2,4})/);
  const joinedOn = d ? isoDate(expandYear(d[3]), Number(d[1]), Number(d[2])) : '';
  return { membershipNo, joinedOn };
}

const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

function normalizeEmail(raw) {
  const asListed = String(raw ?? '').trim();
  let s = asListed
    .replace(/^mailto:/i, '')
    .replace(/^https?:\/\//i, '')
    .replace(/^www\./i, '')
    .replace(/\/+$/, '');
  s = (s.split(/[\s/;,]+/).find((t) => t.includes('@')) || '').toLowerCase();
  return { asListed, email: EMAIL_RE.test(s) ? s : '' };
}

module.exports = { isoDate, expandYear, parseIdCell, normalizeEmail };
