// Offline XLSX serialization check. Runs the production mapper and installed writer on synthetic data; no browser or database.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { createRequire, Module } = require('node:module');
const { inflateRawSync } = require('node:zlib');
const root = path.resolve(__dirname, '..');
const frontendRequire = createRequire(path.join(root, 'frontend/package.json'));
const ts = frontendRequire('typescript');
const input = path.join(root, 'frontend/src/app/features/billing/statement-workbook.ts');
const compiled = ts.transpileModule(fs.readFileSync(input, 'utf8'), { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022 } });
const production = new Module(input, module);
production.filename = input;
production._compile(compiled.outputText, input);
const { individualStatementWorkbook, estateStatementWorkbook } = production.exports;
// The browser supplies FileReader in production. Node's Blob adapter is confined to this offline check.
global.FileReader = class {
  readAsArrayBuffer(blob) { blob.arrayBuffer().then(result => { this.result = result; this.onload?.(); }, error => { this.error = error; this.onerror?.(); }); }
};
const { Workbook } = frontendRequire('@syncfusion/ej2-excel-export');
function xmlFiles(buffer) {
  let end = buffer.length - 22;
  while (end >= 0 && buffer.readUInt32LE(end) !== 0x06054b50) end--;
  assert.ok(end >= 0, 'XLSX ZIP directory');
  let offset = buffer.readUInt32LE(end + 16);
  const count = buffer.readUInt16LE(end + 10), files = new Map();
  for (let i = 0; i < count; i++) {
    assert.equal(buffer.readUInt32LE(offset), 0x02014b50);
    const method = buffer.readUInt16LE(offset + 10), size = buffer.readUInt32LE(offset + 20);
    const nameLength = buffer.readUInt16LE(offset + 28), extra = buffer.readUInt16LE(offset + 30), comment = buffer.readUInt16LE(offset + 32);
    const name = buffer.subarray(offset + 46, offset + 46 + nameLength).toString();
    const local = buffer.readUInt32LE(offset + 42);
    const start = local + 30 + buffer.readUInt16LE(local + 26) + buffer.readUInt16LE(local + 28);
    const compressed = buffer.subarray(start, start + size);
    assert.ok(method === 0 || method === 8);
    files.set(name, (method === 8 ? inflateRawSync(compressed) : compressed).toString());
    offset += 46 + nameLength + extra + comment;
  }
  return files;
}
const decode = value => value.replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&apos;/g, "'").replace(/&amp;/g, '&').replace(/_x([0-9a-f]{4})_/gi, (_, code) => String.fromCharCode(parseInt(code, 16)));
function cell(xml, address, strings) {
  const match = xml.match(new RegExp('<c\\b([^>]*\\br="' + address + '"[^>]*)>([\\s\\S]*?)<\\/c>'));
  assert.ok(match, `cell ${address}`);
  const value = match[2].match(/<v>([\s\S]*?)<\/v>/)?.[1];
  return /\bt="s"/.test(match[1]) ? { type: 'text', value: strings[Number(value)] } : { type: 'number', value: Number(value) };
}
(async () => {
  const header = { name: 'SYNTHETIC EXPORT CHECK', address: '', contact: '', email: '', footer1: '', footer2: '' };
  const lines = Array.from({ length: 17 }, (_, i) => ({ id: i + 1, number: '000' + i, date: '2025-01-02T00:00:00', entryDate: null,
    amount: i === 16 ? -1.25 : 10.25, paid: i === 0 ? 100.50 : i === 16 ? -25.25 : 0, memo: '=SUM(1,2)', comment: '<b>literal</b> <a href="https://example.invalid">link</a> _x0041_ & name É', opening: i === 0, receiptDate: '30/12/25', receiptMatches: 1 }));
  const first = { account: '000123', name: '=1+1', estateName: 'TEST ESTATE', houseNo: '001', year: 2025, items: lines, total: 17, totalAmount: 162.75, totalPaid: 75.25 };
  const second = { ...first, account: '000124', name: 'SECOND CUSTOMER', items: [{ ...lines[0], id: 18, amount: 20.25, paid: 5 }], total: 1, totalAmount: 20.25, totalPaid: 5 };
  const batch = { estateId: 1, estateName: 'TEST ESTATE', year: 2025, items: [first, second], total: 2, totalEntries: 18, totalAmount: 183, totalPaid: 80.25, complete: true };
  assert.equal(individualStatementWorkbook(first, header).worksheets[1].rows.length, 22);
  assert.throws(() => individualStatementWorkbook({ ...first, items: lines.slice(0, 15) }, header), /partial workbook/);
  assert.throws(() => individualStatementWorkbook({ ...first, items: [...lines.slice(0, 16), lines[0]] }, header), /partial workbook/);
  assert.throws(() => individualStatementWorkbook({ ...first, totalAmount: 1e13 }, header), /precision/);
  assert.throws(() => individualStatementWorkbook({ ...first, items: [{ ...lines[0], amount: NaN }, ...lines.slice(1)] }, header), /precision/);
  assert.throws(() => estateStatementWorkbook({ ...batch, complete: false }, header), /partial workbook/);
  assert.throws(() => estateStatementWorkbook({ ...batch, items: [first] }, header), /partial workbook/);
  assert.throws(() => estateStatementWorkbook({ ...batch, total: 501 }, header), /export limit/);
  assert.throws(() => estateStatementWorkbook({ ...batch, totalEntries: 5001 }, header), /export limit/);
  const model = estateStatementWorkbook(batch, header);
  const { blobData } = await new Workbook(model, 'xlsx', 'en-US').saveAsBlob('application/vnd.openxmlformats-officedocument.spreadsheetml.sheet');
  const bytes = Buffer.from(await blobData.arrayBuffer()), files = xmlFiles(bytes);
  const workbook = files.get('xl/workbook.xml');
  assert.match(workbook, /name="Summary"/); assert.match(workbook, /name="Entries"/);
  const strings = [...files.get('xl/sharedStrings.xml').matchAll(/<si>([\s\S]*?)<\/si>/g)].map(match => [...match[1].matchAll(/<t(?:\s[^>]*)?>([\s\S]*?)<\/t>/g)].map(text => decode(text[1])).join(''));
  const summary = files.get('xl/worksheets/sheet1.xml'), entries = files.get('xl/worksheets/sheet2.xml');
  assert.equal([...entries.matchAll(/<row\b/g)].length, 23);
  assert.deepEqual(cell(entries, 'A5', strings), { type: 'text', value: '000123' });
  assert.deepEqual(cell(entries, 'B5', strings), { type: 'text', value: '=1+1' });
  assert.deepEqual(cell(entries, 'K5', strings), { type: 'text', value: '=SUM(1,2)' });
  assert.deepEqual(cell(entries, 'H5', strings), { type: 'text', value: '30/12/25' });
  assert.deepEqual(cell(entries, 'G5', strings), { type: 'text', value: '2025-01-02' });
  assert.deepEqual(cell(entries, 'I5', strings), { type: 'text', value: '-' });
  assert.deepEqual(cell(entries, 'L5', strings), { type: 'text', value: '<b>literal</b> <a href="https://example.invalid">link</a> _x0041_ & name É' });
  assert.doesNotMatch(entries, /<hyperlink\b/);
  assert.ok(![...files.values()].some(xml => /Type="[^"]*\/hyperlink"/.test(xml)));
  assert.deepEqual(cell(entries, 'N5', strings), { type: 'number', value: 10.25 });
  assert.deepEqual(cell(entries, 'N21', strings), { type: 'number', value: -1.25 });
  assert.deepEqual(cell(entries, 'O21', strings), { type: 'number', value: -25.25 });
  assert.deepEqual(cell(entries, 'N23', strings), { type: 'number', value: 183 });
  assert.deepEqual(cell(entries, 'O23', strings), { type: 'number', value: 80.25 });
  assert.deepEqual(cell(summary, 'G7', strings), { type: 'number', value: 183 });
  assert.match(entries, /<autoFilter ref="A4:O22"/); assert.match(summary, /<autoFilter ref="A4:H6"/);
  for (const xml of [summary, entries]) { assert.doesNotMatch(xml, /<f(?:\s|>)/); assert.match(xml, /ySplit="4"/); }
  assert.match(files.get('xl/styles.xml'), /#,##0\.00/);
  const output = path.join(root, '.artifacts/m17-workbook-check.xlsx');
  fs.writeFileSync(output, bytes);
  // M18 reuses the same literal-text/numeric worksheet builder; check the actual debt export too.
  const whoInput = path.join(root, 'frontend/src/app/features/billing/who-owes-workbook.ts');
  const whoCompiled = ts.transpileModule(fs.readFileSync(whoInput, 'utf8'), { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022 } });
  const whoModule = new Module(whoInput, module); whoModule.filename = whoInput;
  whoModule.require = request => request === './statement-workbook' ? production.exports : frontendRequire(request);
  whoModule._compile(whoCompiled.outputText, whoInput);
  const { debtWorkbook } = whoModule.exports;
  const debtRows = [
    { rowId: 101, account: '000123', name: 'OWING', contact: '0712345678', houseNo: 'H1', estateName: 'TEST ESTATE', paymentPeriod: 3, startingMonth: 1, charges: 100, bf: 50.25, paid: 200, balance: 650.25 },
    { rowId: 102, account: '000124', name: '<b>Literal</b>', contact: null, houseNo: 'H2', estateName: 'TEST ESTATE', paymentPeriod: 12, startingMonth: 1, charges: 100, bf: -50.5, paid: 1000, balance: -250.5 },
    { rowId: 103, account: '000125', name: 'CLEAR', contact: null, houseNo: null, estateName: null, paymentPeriod: 1, startingMonth: 1, charges: 100, bf: 0, paid: 800, balance: 0 }
  ];
  const debt = { year: 2026, upToMonth: 8, asOf: '2026-08-29', estateId: null, estateName: null, search: '', balanceFilter: 'all', paymentPeriod: null,
    items: debtRows, total: 3, totalBf: -0.25, totalPaid: 2000, totalBalance: 399.75, totalOwing: 650.25, totalCredit: 250.5, complete: true };
  assert.throws(() => debtWorkbook({ ...debt, complete: false }, header), /partial file/);
  assert.throws(() => debtWorkbook({ ...debt, items: debtRows.slice(0, 2) }, header), /partial file/);
  assert.throws(() => debtWorkbook({ ...debt, items: [debtRows[0], debtRows[0], debtRows[2]] }, header), /partial file/);
  assert.throws(() => debtWorkbook({ ...debt, total: 5001 }, header), /partial file/);
  const whoBlob = (await new Workbook(debtWorkbook(debt, header), 'xlsx', 'en-US').saveAsBlob('application/vnd.openxmlformats-officedocument.spreadsheetml.sheet')).blobData;
  const whoBytes = Buffer.from(await whoBlob.arrayBuffer()), whoFiles = xmlFiles(whoBytes);
  const whoStrings = [...whoFiles.get('xl/sharedStrings.xml').matchAll(/<si>([\s\S]*?)<\/si>/g)].map(match => [...match[1].matchAll(/<t(?:\s[^>]*)?>([\s\S]*?)<\/t>/g)].map(text => decode(text[1])).join(''));
  const balances = whoFiles.get('xl/worksheets/sheet1.xml');
  assert.deepEqual(cell(balances, 'A5', whoStrings), { type: 'text', value: '000123' });
  assert.deepEqual(cell(balances, 'B6', whoStrings), { type: 'text', value: '<b>Literal</b>' });
  assert.deepEqual(cell(balances, 'K5', whoStrings), { type: 'number', value: 650.25 });
  assert.deepEqual(cell(balances, 'K6', whoStrings), { type: 'number', value: -250.5 });
  assert.deepEqual(cell(balances, 'K8', whoStrings), { type: 'number', value: 399.75 });
  assert.deepEqual(cell(balances, 'I8', whoStrings), { type: 'number', value: -0.25 });
  assert.deepEqual(cell(balances, 'J8', whoStrings), { type: 'number', value: 2000 });
  assert.deepEqual(cell(balances, 'L5', whoStrings), { type: 'number', value: 2026 });
  assert.deepEqual(cell(balances, 'M5', whoStrings), { type: 'number', value: 101 });
  assert.match(balances, /<autoFilter ref="A4:M7"/); assert.match(balances, /ySplit="4"/); assert.doesNotMatch(balances, /<f(?:\s|>)/);
  assert.ok(whoStrings.some(text => text.includes('Current billing calculation')));
  fs.writeFileSync(path.join(root, '.artifacts/m18-who-owes-check.xlsx'), whoBytes);
  console.log('Passed M18: complete debt rows/identifiers/year, signed numeric balances/BF/paid and server totals, literal text, filters/freeze and partial refusal.');
  console.log('Passed: complete individual/estate mapping, partial/unsafe refusals, XLSX rows/totals/types, literal formula/markup/escape-like text without links, raw dates, filters and frozen headers.');
  console.log('Synthetic workbook:', output);
})().catch(error => { console.error(error.stack); process.exitCode = 1; });