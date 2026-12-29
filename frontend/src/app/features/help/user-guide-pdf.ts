import { GUIDE, GUIDE_INTRO, GUIDE_TITLE, GuideSection } from './user-guide';

/** A4 PDF of the user guide (same text as the Help page): title, then each section with where-to-find, numbered steps and tips. */
export async function userGuidePdf(version: string, sections: GuideSection[] = GUIDE): Promise<Blob> {
  const { jsPDF } = await import('jspdf');
  const doc = new jsPDF({ unit: 'mm', format: 'a4' });
  const margin = 16, width = doc.internal.pageSize.getWidth() - margin * 2, bottom = doc.internal.pageSize.getHeight() - 16;
  let y = margin;
  const ensure = (needed: number) => { if (y + needed > bottom) { doc.addPage(); y = margin; } };
  const write = (text: string, size: number, style: 'normal' | 'bold' = 'normal', color: [number, number, number] = [15, 23, 42], indent = 0, gap = 1.5) => {
    doc.setFont('helvetica', style); doc.setFontSize(size); doc.setTextColor(...color);
    const lines = doc.splitTextToSize(text, width - indent) as string[];
    const height = lines.length * size * 0.42;
    ensure(height);
    doc.text(lines, margin + indent, y + size * 0.32);
    y += height + gap;
  };

  write(GUIDE_TITLE, 18, 'bold', [15, 42, 68], 0, 2);
  write(GUIDE_INTRO, 10, 'normal', [100, 116, 139], 0, 6);
  for (const s of sections) {
    ensure(24);
    doc.setDrawColor(203, 213, 225); doc.line(margin, y, margin + width, y); y += 4;
    write(s.title, 13, 'bold', [29, 78, 216], 0, 1);
    write(`Where: ${s.where}`, 9, 'normal', [100, 116, 139], 0, 3);
    s.steps.forEach((step, i) => {
      doc.setFont('helvetica', 'bold'); doc.setFontSize(10); doc.setTextColor(15, 23, 42);
      const lines = doc.splitTextToSize(step, width - 8) as string[];
      ensure(lines.length * 4.2);
      doc.text(`${i + 1}.`, margin + 1, y + 3.2);
      write(step, 10, 'normal', [15, 23, 42], 8, 1.2);
    });
    for (const tip of s.tips ?? []) write(`Tip: ${tip}`, 9, 'normal', [71, 85, 105], 8, 1);
    y += 4;
  }
  const pages = doc.getNumberOfPages();
  for (let p = 1; p <= pages; p++) {
    doc.setPage(p); doc.setFont('helvetica', 'normal'); doc.setFontSize(8); doc.setTextColor(100, 116, 139);
    doc.text(`Cristore Services v${version}`, margin, bottom + 8);
    doc.text(`Page ${p} of ${pages}`, margin + width, bottom + 8, { align: 'right' });
  }
  return doc.output('blob');
}
