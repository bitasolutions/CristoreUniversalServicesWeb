import { inject, Injectable } from '@angular/core';
import { Api, Customer, CustomerDefaults, CustomerInput, CustomerPage, Estate, PhoneCheck } from '../../api';

/** M04 customers API (canonical dbo.customer). The server validates, numbers, posts the opening line/balance row and audits. */
@Injectable({ providedIn: 'root' })
export class CustomersService {
  private readonly api = inject(Api);
  /** Default server order: estate, house no., house code; optional whitelisted column sorting and Estate grouping apply before paging. houseNo (prefix) is only sent with an estate. */
  list(search: string, status: string, estateId: number | null, houseNo: string, skip: number, take: number, sort = '', descending = false, groupByEstate = false): Promise<CustomerPage> {
    const query = new URLSearchParams({ skip: String(skip), take: String(take) });
    if (sort) { query.set('sort', sort); query.set('descending', String(descending)); }
    if (groupByEstate) query.set('groupByEstate', 'true');
    if (search.trim()) query.set('search', search.trim());
    if (status) query.set('status', status);
    if (estateId !== null) { query.set('estateId', String(estateId)); if (houseNo.trim()) query.set('houseNo', houseNo.trim()); }
    return this.api.request<CustomerPage>(`/customers?${query}`);
  }
  get(id: number): Promise<Customer> { return this.api.request<Customer>(`/customers/${id}`); }
  defaults(): Promise<CustomerDefaults> { return this.api.request<CustomerDefaults>('/customers/defaults'); }
  estateOptions(): Promise<Estate[]> { return this.api.request<Estate[]>('/customers/estate-options'); }
  /** exceptId: the customer being edited, so its own numbers are not reported. */
  phoneCheck(number: string, exceptId: number | null): Promise<PhoneCheck> {
    const query = new URLSearchParams({ number });
    if (exceptId !== null) query.set('exceptId', String(exceptId));
    return this.api.request<PhoneCheck>(`/customers/phone-check?${query}`);
  }
  create(input: CustomerInput): Promise<Customer> { return this.api.request<Customer>('/customers', input); }
  /** original = values as loaded; 409 if the customer changed since. */
  update(id: number, original: CustomerInput, changes: CustomerInput): Promise<Customer> {
    return this.api.request<Customer>(`/customers/${id}`, { original, changes }, 'PUT');
  }
}
