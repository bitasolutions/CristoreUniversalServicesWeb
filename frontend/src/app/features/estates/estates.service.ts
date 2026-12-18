import { inject, Injectable } from '@angular/core';
import { Api, Estate, EstateInput } from '../../api';

/** M03 estates API (canonical dbo.estate). Server validates, normalizes (trim/upper-case) and audits. */
@Injectable({ providedIn: 'root' })
export class EstatesService {
  private readonly api = inject(Api);
  list(): Promise<Estate[]> { return this.api.request<Estate[]>('/estates'); }
  get(id: number): Promise<Estate> { return this.api.request<Estate>(`/estates/${id}`); }
  create(input: EstateInput): Promise<Estate> { return this.api.request<Estate>('/estates', input); }
  /** original = values as loaded; the server answers 409 if the estate changed since (e.g. customer numbering advanced). */
  update(id: number, original: EstateInput, changes: EstateInput): Promise<Estate> {
    return this.api.request<Estate>(`/estates/${id}`, { original, changes }, 'PUT');
  }
}
