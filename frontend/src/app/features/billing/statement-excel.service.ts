import { Injectable } from '@angular/core';
import type { StatementWorkbook } from './statement-workbook';

export interface StatementExcelFile { blob: Blob; fileName: string }

/** Local XLSX generation using the installed Syncfusion writer; never uploads or retains tenant exports. */
@Injectable({ providedIn: 'root' })
export class StatementExcelService {
  async render(model: StatementWorkbook, baseName: string): Promise<StatementExcelFile> {
    const { Workbook } = await import('@syncfusion/ej2-excel-export');
    const { blobData } = await new Workbook(model, 'xlsx', 'en-US').saveAsBlob('application/vnd.openxmlformats-officedocument.spreadsheetml.sheet');
    return { blob: blobData, fileName: `${baseName.replace(/[<>:"/\\|?*\u0000-\u001f]/g, '-').trim().slice(0, 150) || 'statements'}.xlsx` };
  }
  download(file: StatementExcelFile): void {
    const url = URL.createObjectURL(file.blob);
    const link = document.createElement('a');
    link.href = url; link.download = file.fileName; link.hidden = true;
    document.body.appendChild(link);
    try { link.click(); }
    finally { link.remove(); setTimeout(() => URL.revokeObjectURL(url), 1000); }
  }
}