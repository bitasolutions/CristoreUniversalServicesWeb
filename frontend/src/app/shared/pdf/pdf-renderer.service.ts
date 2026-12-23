import { Injectable } from '@angular/core';
import type { jsPDF } from 'jspdf';

/**
 * Shared A4 PDF renderer for documents (invoices, payment receipts) and reports. Ported from the salon frontend's
 * PdfDocumentRendererService (owner decision 19 December 2026): same masthead, meta grid, autoTable styling and footer,
 * without the salon-only parts (thermal receipts, barcodes, branches, tills). Presentation only: it never recalculates
 * a figure; every number comes from the API.
 */

/** Company masthead, from the API's PrintHeader. */
export interface PdfHeader { name: string; address: string; contact: string; email: string; footer1: string; footer2: string }
export interface RenderedPdf { blob: Blob; fileName: string }

export interface PdfTableReport {
  header: PdfHeader;
  title: string;
  subtitle?: string;
  meta?: [string, string][];
  head: string[];
  body: string[][];
  /** A totals row printed bold under the table, once, on the last page. */
  foot?: string[];
  numericColumns?: number[];
  orientation?: 'portrait' | 'landscape';
  fileName: string;
}

/** A business document: masthead, title, meta grid, party block, items table, totals, notes. */
export interface PdfDocumentSpec {
  header: PdfHeader;
  title: string;
  /** Shown top-right next to the title, e.g. PAID or CANCELLED. */
  stamp?: string;
  meta: [string, string][];
  partyTitle: string;
  partyLines: string[];
  head: string[];
  body: string[][];
  numericColumns: number[];
  /** Label/value rows; the last one is printed bold. */
  totals: [string, string][];
  notes?: string;
  fileName: string;
}

// A4, millimetres (salon renderer values).
const MARGIN = 16;
const INK = { r: 15, g: 23, b: 42 };
const MUTED = { r: 100, g: 116, b: 139 };
const RULE = { r: 203, g: 213, b: 225 };
const HEAD_FILL: [number, number, number] = [241, 245, 249];

type AutoTable = typeof import('jspdf-autotable').default;

/**
 * The autoTable function from a dynamic `import('jspdf-autotable')`. The package's main entry is a UMD
 * bundle with `exports.default = autoTable`: webpack unwraps it to `module.default`, while Vite's dev
 * server passes the whole exports object, leaving the function at `module.default.default`.
 */
export function resolveAutoTable(module: unknown): AutoTable {
  const outer = (module as { default?: unknown })?.default;
  const inner = (outer as { default?: unknown } | undefined)?.default;
  const candidate = typeof outer === 'function' ? outer : inner;
  if (typeof candidate !== 'function') throw new Error('jspdf-autotable did not load.');
  return candidate as AutoTable;
}

export function formatMoney(value: number | null | undefined): string {
  const amount = Number(value ?? 0);
  return (Number.isFinite(amount) ? amount : 0).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
}

/** dd/MM/yyyy from an ISO date or date-time string. */
export function formatDate(value: string | null | undefined): string {
  if (!value) return '';
  const [y, m, d] = value.slice(0, 10).split('-');
  return d && m && y ? `${d}/${m}/${y}` : value;
}

@Injectable({ providedIn: 'root' })
export class PdfRendererService {
  async renderTableReport(report: PdfTableReport): Promise<RenderedPdf> {
    return this.renderTableReports([report], report.fileName);
  }

  /** A single tenant's report batch: each customer starts on a new page; shared footer numbering covers the complete PDF. */
  async renderTableReports(reports: PdfTableReport[], fileName: string): Promise<RenderedPdf> {
    const first = reports[0];
    if (!first) throw new Error('No statements to print.');
    const orientation = first.orientation ?? 'portrait';
    if (reports.some(report => (report.orientation ?? 'portrait') !== orientation)) throw new Error('Reports must use the same page orientation.');
    const { doc, autoTable } = await this.createDocument(orientation);
    for (let index = 0; index < reports.length; index++) {
      const report = reports[index];
      if (index > 0) doc.addPage();
      let y = this.drawHeader(doc, report.header);
      y = this.drawTitle(doc, report.title, report.subtitle, y);
      if (report.meta?.length) y = this.drawMeta(doc, y, report.meta);
      autoTable(doc, {
        startY: y + 2,
        margin: { left: MARGIN, right: MARGIN, top: MARGIN + 10, bottom: 22 },
        head: [report.head], body: report.body,
        foot: report.foot ? [report.foot] : undefined, showFoot: 'lastPage',
        ...this.tableStyles(report.numericColumns ?? []),
        didDrawPage: (data: { pageNumber: number }) => {
          if (data.pageNumber <= 1) return;
          // Keep customer identity visible when a statement spans multiple pages.
          doc.setFont('helvetica', 'bold').setFontSize(9).setTextColor(INK.r, INK.g, INK.b);
          doc.text(this.truncate(doc, this.text([report.title, report.subtitle].filter(Boolean).join(' · ')), doc.internal.pageSize.getWidth() - MARGIN * 2), MARGIN, MARGIN + 3);
        }
      });
    }
    this.drawFooter(doc, first.header);
    return this.finish(doc, fileName);
  }
  async renderDocument(spec: PdfDocumentSpec): Promise<RenderedPdf> {
    const { doc, autoTable } = await this.createDocument();
    let y = this.drawHeader(doc, spec.header);
    y = this.drawTitle(doc, spec.title, spec.stamp, y);
    y = this.drawMeta(doc, y, spec.meta);
    y = this.drawParty(doc, spec.partyTitle, spec.partyLines, y + 1);
    autoTable(doc, {
      startY: y + 2,
      margin: { left: MARGIN, right: MARGIN, bottom: 22 },
      head: [spec.head], body: spec.body,
      ...this.tableStyles(spec.numericColumns)
    });
    y = this.drawTotals(doc, spec.totals, this.afterTable(doc) + 7);
    if (spec.notes?.trim()) y = this.drawNotes(doc, spec.notes, y + 4);
    this.drawFooter(doc, spec.header);
    return this.finish(doc, spec.fileName);
  }

  // ── Layout blocks ───────────────────────────────────────────────

  /** Company masthead, centred. */
  private drawHeader(doc: jsPDF, header: PdfHeader): number {
    const width = doc.internal.pageSize.getWidth();
    const centre = width / 2;
    let y = MARGIN + 4;
    const name = this.text(header.name);
    if (name) {
      doc.setFont('helvetica', 'bold').setFontSize(17).setTextColor(INK.r, INK.g, INK.b);
      doc.text(name.toUpperCase(), centre, y, { align: 'center' });
      y += 7;
    }
    doc.setFont('helvetica', 'normal').setFontSize(9).setTextColor(MUTED.r, MUTED.g, MUTED.b);
    for (const detail of [header.address, header.contact && `Tel: ${header.contact}`, header.email]) {
      const value = this.text(detail);
      if (!value) continue;
      for (const line of doc.splitTextToSize(value, width - MARGIN * 2) as string[]) {
        doc.text(line, centre, y, { align: 'center' });
        y += 4.2;
      }
    }
    y += 2;
    doc.setDrawColor(RULE.r, RULE.g, RULE.b).setLineWidth(0.4);
    doc.line(MARGIN, y, width - MARGIN, y);
    return y + 8;
  }

  private drawTitle(doc: jsPDF, title: string, subtitle: string | null | undefined, y: number): number {
    doc.setFont('helvetica', 'bold').setFontSize(13).setTextColor(INK.r, INK.g, INK.b);
    doc.text(this.text(title).toUpperCase(), MARGIN, y);
    const sub = this.text(subtitle);
    if (sub) {
      doc.setFont('helvetica', 'bold').setFontSize(10).setTextColor(MUTED.r, MUTED.g, MUTED.b);
      doc.text(sub, doc.internal.pageSize.getWidth() - MARGIN, y, { align: 'right' });
    }
    return y + 7;
  }

  /** Two-column label/value grid. */
  private drawMeta(doc: jsPDF, y: number, rows: [string, string][]): number {
    const columnWidth = (doc.internal.pageSize.getWidth() - MARGIN * 2) / 2;
    const labelWidth = Math.min(44, columnWidth * 0.43);
    let row = y;
    for (let index = 0; index < rows.length; index += 2) {
      let lines = 1;
      for (let column = 0; column < 2 && index + column < rows.length; column++) {
        const [label, value] = rows[index + column];
        const left = MARGIN + column * columnWidth;
        doc.setFont('helvetica', 'normal').setFontSize(9).setTextColor(MUTED.r, MUTED.g, MUTED.b);
        const labelLines = doc.splitTextToSize(this.text(label), labelWidth - 2) as string[];
        doc.text(labelLines, left, row);
        doc.setFont('helvetica', 'bold').setTextColor(INK.r, INK.g, INK.b);
        const valueLines = doc.splitTextToSize(this.text(value) || '-', columnWidth - labelWidth - 2) as string[];
        doc.text(valueLines, left + labelWidth, row);
        lines = Math.max(lines, labelLines.length, valueLines.length);
      }
      row += Math.max(5.4, lines * 4.2 + 1.2);
    }
    return row + 2;
  }

  /** "Bill to" / "Received from" block. */
  private drawParty(doc: jsPDF, title: string, lines: string[], y: number): number {
    doc.setFont('helvetica', 'normal').setFontSize(8.5).setTextColor(MUTED.r, MUTED.g, MUTED.b);
    doc.text(this.text(title).toUpperCase(), MARGIN, y);
    y += 4.6;
    lines.map(l => this.text(l)).filter(Boolean).forEach((line, i) => {
      doc.setFont('helvetica', i === 0 ? 'bold' : 'normal').setFontSize(i === 0 ? 10.5 : 9.2).setTextColor(INK.r, INK.g, INK.b);
      doc.text(line, MARGIN, y);
      y += i === 0 ? 5 : 4.3;
    });
    return y + 2;
  }

  /** Right-aligned money block; the last row (the amount due or received) is bold. */
  private drawTotals(doc: jsPDF, rows: [string, string][], y: number): number {
    const valueX = doc.internal.pageSize.getWidth() - MARGIN;
    const labelX = valueX - 70;
    y = this.newPageIfNeeded(doc, y, rows.length * 6 + 4);
    rows.forEach(([label, value], i) => {
      const last = i === rows.length - 1;
      if (last && rows.length > 1) {
        doc.setDrawColor(RULE.r, RULE.g, RULE.b).setLineWidth(0.3);
        doc.line(labelX, y - 4, valueX, y - 4);
      }
      doc.setFont('helvetica', last ? 'bold' : 'normal').setFontSize(last ? 11 : 9.5);
      doc.setTextColor(last ? INK.r : MUTED.r, last ? INK.g : MUTED.g, last ? INK.b : MUTED.b);
      doc.text(this.text(label), labelX, y);
      doc.setTextColor(INK.r, INK.g, INK.b);
      doc.text(this.text(value), valueX, y, { align: 'right' });
      y += last ? 7 : 5.6;
    });
    return y;
  }

  private drawNotes(doc: jsPDF, notes: string, y: number): number {
    const width = doc.internal.pageSize.getWidth() - MARGIN * 2;
    const lines = doc.splitTextToSize(this.text(notes), width) as string[];
    y = this.newPageIfNeeded(doc, y, lines.length * 4.4 + 6);
    doc.setFont('helvetica', 'normal').setFontSize(8.5).setTextColor(MUTED.r, MUTED.g, MUTED.b);
    doc.text('NOTES', MARGIN, y);
    doc.setFontSize(9.2).setTextColor(INK.r, INK.g, INK.b);
    doc.text(lines, MARGIN, y + 4.6);
    return y + 4.6 + lines.length * 4.4;
  }

  /** Company footers (payment instructions) and page numbers on every page. */
  private drawFooter(doc: jsPDF, header: PdfHeader): void {
    const pages = doc.getNumberOfPages();
    const width = doc.internal.pageSize.getWidth();
    const height = doc.internal.pageSize.getHeight();
    const footers = [header.footer1, header.footer2].map(f => this.text(f)).filter(Boolean);
    for (let page = 1; page <= pages; page++) {
      doc.setPage(page);
      doc.setFont('helvetica', 'normal').setFontSize(8).setTextColor(MUTED.r, MUTED.g, MUTED.b);
      let y = height - 10 - footers.length * 3.8;
      for (const footer of footers) {
        doc.text(this.truncate(doc, footer, width - MARGIN * 2), width / 2, y, { align: 'center' });
        y += 3.8;
      }
      doc.text(`Printed ${this.formatDateTime(new Date())}`, MARGIN, height - 6);
      doc.text(`Page ${page} of ${pages}`, width - MARGIN, height - 6, { align: 'right' });
    }
  }

  // ── Internals ───────────────────────────────────────────────────

  private tableStyles(numericColumns: number[]) {
    return {
      theme: 'plain' as const,
      styles: { fontSize: 8.8, cellPadding: { top: 2, bottom: 2, left: 1, right: 1 }, textColor: [INK.r, INK.g, INK.b] as [number, number, number] },
      headStyles: { fontStyle: 'bold' as const, fillColor: HEAD_FILL, textColor: [INK.r, INK.g, INK.b] as [number, number, number], lineWidth: { bottom: 0.2 }, lineColor: [RULE.r, RULE.g, RULE.b] as [number, number, number] },
      bodyStyles: { lineWidth: { bottom: 0.1 }, lineColor: [RULE.r, RULE.g, RULE.b] as [number, number, number] },
      footStyles: { fontStyle: 'bold' as const, fillColor: HEAD_FILL, textColor: [INK.r, INK.g, INK.b] as [number, number, number], lineWidth: { top: 0.3 }, lineColor: [RULE.r, RULE.g, RULE.b] as [number, number, number] },
      columnStyles: Object.fromEntries(numericColumns.map(c => [c, { halign: 'right' as const }])),
      // Column styles only reach the body; figures in the header and totals align with them too.
      didParseCell: (data: { column: { index: number }; cell: { styles: { halign?: string } } }) => {
        if (numericColumns.includes(data.column.index)) data.cell.styles.halign = 'right';
      }
    };
  }

  /** Loaded on demand so jsPDF stays out of the initial bundle. */
  private async createDocument(orientation: 'portrait' | 'landscape' = 'portrait'): Promise<{ doc: jsPDF; autoTable: AutoTable }> {
    const [{ jsPDF: JsPdf }, autoTableModule] = await Promise.all([import('jspdf'), import('jspdf-autotable')]);
    return { doc: new JsPdf({ unit: 'mm', format: 'a4', orientation, compress: true }), autoTable: resolveAutoTable(autoTableModule) };
  }

  private finish(doc: jsPDF, baseName: string): RenderedPdf {
    return { blob: doc.output('blob'), fileName: `${this.slug(baseName) || 'document'}.pdf` };
  }

  /** `autoTable` records where it stopped on the document. */
  private afterTable(doc: jsPDF): number {
    return (doc as unknown as { lastAutoTable?: { finalY?: number } }).lastAutoTable?.finalY ?? MARGIN;
  }

  private newPageIfNeeded(doc: jsPDF, y: number, required = 14): number {
    if (y + required < doc.internal.pageSize.getHeight() - 24) return y;
    doc.addPage();
    return MARGIN + 6;
  }

  private truncate(doc: jsPDF, value: string, maxWidth: number): string {
    if (doc.getTextWidth(value) <= maxWidth) return value;
    let clipped = value;
    while (clipped.length > 1 && doc.getTextWidth(`${clipped}...`) > maxWidth) clipped = clipped.slice(0, -1);
    return `${clipped}...`;
  }

  private formatDateTime(date: Date): string {
    const pad = (part: number) => String(part).padStart(2, '0');
    return `${pad(date.getDate())}/${pad(date.getMonth() + 1)}/${date.getFullYear()} ${pad(date.getHours())}:${pad(date.getMinutes())}`;
  }

  private slug(value: string): string {
    return this.text(value).toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '');
  }

  /** jsPDF's built-in fonts are WinAnsi: fold common typographic characters rather than losing them. */
  private text(value: string | null | undefined | false): string {
    if (!value) return '';
    return String(value).replace(/[‘’]/g, "'").replace(/[“”]/g, '"').replace(/[‐-―]/g, '-').trim();
  }
}
