import { inject, Injectable } from '@angular/core';
import { Api, ImportFile, ImportResult } from '../../api';

export type ImportKind = 'estates' | 'customers';

/** M34: Excel import. check never writes; save writes the whole file only when no row has an error. */
@Injectable({ providedIn: 'root' })
export class ImportsService {
  private readonly api = inject(Api);
  template(kind: ImportKind): Promise<Blob> { return this.api.download(`/imports/${kind}/template`); }
  check(kind: ImportKind, file: ImportFile): Promise<ImportResult> { return this.api.request<ImportResult>(`/imports/${kind}/check`, file); }
  save(kind: ImportKind, file: ImportFile): Promise<ImportResult> { return this.api.request<ImportResult>(`/imports/${kind}/save`, file); }
}
