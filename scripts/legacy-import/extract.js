'use strict';
// Usage: node extract.js "<source.xlsx>" <outDir>
// Reads the legacy directory (never modifies it) and writes <outDir>/PSMPE-legacy-members-clean.xlsx + <outDir>/photos/.

const fs = require('fs');
const path = require('path');
const ExcelJS = require('exceljs');
const COLUMNS = require('./lib/columns');
const { parseCards } = require('./lib/cards');
const { assignPhotos } = require('./lib/photos');
const { cardToRow, finalizeRows, needsReview, chapterList, summary } = require('./lib/rows');

async function main() {
  const [source, outDir] = process.argv.slice(2);
  if (!source || !outDir) {
    console.error('Usage: node extract.js "<source.xlsx>" <outDir>');
    process.exit(2);
  }
  fs.mkdirSync(path.join(outDir, 'photos'), { recursive: true });

  const src = new ExcelJS.Workbook();
  await src.xlsx.readFile(source);

  const rows = [];
  const photoCount = new Map();
  src.eachSheet((ws) => {
    const grid = new Map();
    ws.eachRow({ includeEmpty: false }, (row, r) => {
      row.eachCell({ includeEmpty: false }, (cell, c) => grid.set(`${r},${c}`, cell.value));
    });
    const cards = parseCards(grid, ws.name);
    const cardRows = new Map(cards.map((card) => [card, cardToRow(card)]));

    const anchors = ws.getImages().map((img) => ({
      sheet: ws.name,
      row: img.range.tl.nativeRow + 1,
      col: img.range.tl.nativeCol + 1,
      imageId: img.imageId,
    }));
    for (const [imageId, card] of assignPhotos(cards, anchors)) {
      const image = src.getImage(imageId);
      const row = cardRows.get(card);
      const file = `${row.MembershipNo || 'NOID'}_${ws.id}-${card.row}-${card.col}-img${imageId}.${image.extension}`;
      fs.writeFileSync(path.join(outDir, 'photos', file), image.buffer);
      row.Photo = row.Photo ? `${row.Photo}; ${file}` : file;
      photoCount.set(row, (photoCount.get(row) || 0) + 1);
    }
    rows.push(...cardRows.values());
  });

  finalizeRows(rows);

  const out = new ExcelJS.Workbook();
  const addTable = (name, columns, data) => {
    const ws = out.addWorksheet(name);
    ws.columns = columns.map((k) => ({ header: k, key: k, width: Math.min(Math.max(k.length + 2, 12), 40) }));
    data.forEach((d) => ws.addRow(d));
    ws.getRow(1).font = { bold: true };
    ws.views = [{ state: 'frozen', ySplit: 1 }];
    return ws;
  };
  addTable('Members', COLUMNS, rows);
  addTable('Review', COLUMNS, rows.filter(needsReview));
  const dupIds = new Set(rows.filter((r, i) => r.MembershipNo && rows.findIndex((x) => x.MembershipNo === r.MembershipNo) !== i).map((r) => r.MembershipNo));
  addTable('Duplicates', COLUMNS, rows.filter((r) => dupIds.has(r.MembershipNo)).sort((a, b) => a.MembershipNo.localeCompare(b.MembershipNo)));
  addTable('Chapters', ['ChapterRaw', 'Count', 'PortalChapter'], chapterList(rows));
  addTable('Summary', ['Item', 'Count'], summary(rows).map(([Item, Count]) => ({ Item, Count })));

  const target = path.join(outDir, 'PSMPE-legacy-members-clean.xlsx');
  await out.xlsx.writeFile(target);
  console.log(`Wrote ${target}`);
  for (const [item, count] of summary(rows)) console.log(`${item}: ${count}`);
  const multi = [...photoCount].filter(([, n]) => n > 1);
  for (const [row, n] of multi) console.warn(`WARNING: ${row.MembershipNo || 'NOID'} (${row.SourceSheet} row ${row.SourceRow}) has ${n} photos`);
  console.log(`Cards with more than one photo: ${multi.length}`);
}

main().catch((err) => { console.error(err); process.exit(1); });
