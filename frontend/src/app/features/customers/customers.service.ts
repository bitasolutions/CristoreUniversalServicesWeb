import { inject, Injectable } from '@angular/core';
import { Api, Customer, CustomerDefaults, CustomerInput, CustomerPage, Estate } from '../../api';

/** M04 customers API (canonical dbo.customer). The server validates, numbers, posts the opening line/balance row and audits. */
@Injectable({ providedIn: 'root' })
export class CustomersService {
  private readonly api = inject(Api);
  list(search: string, status: string, skip: number, take: number): Promise<CustomerPage> {
    const query = new URLSearchParams({ skip: String(skip), take: String(take) });
    if (search.trim()) query.set('search', search.trim());
    if (status) query.set('status', status);
    return this.api.request<CustomerPage>(`/customers?${query}`);
  }
  get(id: number): Promise<Customer> { return this.api.request<Customer>(`/customers/${id}`); }
  defaults(): Promise<CustomerDefaults> { return this.api.request<CustomerDefaults>('/customers/defaults'); }
  estateOptions(): Promise<Estate[]> { return this.api.request<Estate[]>('/customers/estate-options'); }
  create(input: CustomerInput): Promise<Customer> { return this.api.request<Customer>('/customers', input); }
  /** original = values as loaded; 409 if the customer changed since. */
  update(id: number, original: CustomerInput, changes: CustomerInput): Promise<Customer> {
    return this.api.request<Customer>(`/customers/${id}`, { original, changes }, 'PUT');
  }
}
