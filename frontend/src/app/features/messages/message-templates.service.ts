import { inject, Injectable } from '@angular/core';
import { Api, MessageTemplate, MessageTemplateInput, MessageTemplatePage } from '../../api';

/** M08 message templates API (canonical dbo.TblSms). The server upper-cases titles, derives placeholder columns, stale-checks and audits. */
@Injectable({ providedIn: 'root' })
export class MessageTemplatesService {
  private readonly api = inject(Api);
  list(search: string, skip: number, take: number): Promise<MessageTemplatePage> {
    const q = new URLSearchParams({ skip: String(skip), take: String(take) });
    if (search.trim()) q.set('search', search.trim());
    return this.api.request<MessageTemplatePage>(`/message-templates?${q}`);
  }
  get(id: number): Promise<MessageTemplate> { return this.api.request<MessageTemplate>(`/message-templates/${id}`); }
  create(input: MessageTemplateInput): Promise<MessageTemplate> { return this.api.request<MessageTemplate>('/message-templates', input); }
  update(id: number, version: string, changes: MessageTemplateInput): Promise<MessageTemplate> {
    return this.api.request<MessageTemplate>(`/message-templates/${id}`, { version, changes }, 'PUT');
  }
}
