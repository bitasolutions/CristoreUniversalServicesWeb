import { inject, Injectable } from '@angular/core';
import { Api, Customer, CustomerDefaults, CustomerInput, CustomerPage, Estate, PhoneCheck, PhoneConvertResult, PhoneIssue } from '../../api';

/** M04 customers API (canonical dbo.customer). The server validates, numbers, posts the opening line/balance row and audits. */
@Injectable({ providedIn: 'root' })
export class CustomersService {
  private readonly api = inject(Api);
  /** Default server order: estate, house no., house code; optional whitelisted column sorting and Estate grouping apply before paging. houseNo (prefix) is only sent with an estate. */
  list(search: string, status: string, estateId: number | null, houseNo: string, skip: number, take: number, sort = '', descending = false, groupByEstate = false, pickupDay = ''): Promise<CustomerPage> {
    const query = new URLSearchParams({ skip: String(skip), take: String(take) });
    if (sort) { query.set('sort', sort); query.set('descending', String(descending)); }
    if (groupByEstate) query.set('groupByEstate', 'true');
    if (search.trim()) query.set('search', search.trim());
    if (status) query.set('status', status);
    if (pickupDay) query.set('pickupDay', pickupDay); // M33: a weekday, or 'none' for not set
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
  /** M28: shared, entered-twice and not-in-07-form numbers. */
  phoneIssues(): Promise<PhoneIssue[]> { return this.api.request<PhoneIssue[]>('/customers/phone-issues'); }
  /** M28 admin: converts readable numbers to 07 form where the 07 form is free. */
  convertPhones(): Promise<PhoneConvertResult> { return this.api.request<PhoneConvertResult>('/customers/phone-issues/convert', {}); }
  create(input: CustomerInput): Promise<Customer> { return this.api.request<Customer>('/customers', input); }
  /** original = values as loaded; 409 if the customer changed since. */
  update(id: number, original: CustomerInput, changes: CustomerInput): Promise<Customer> {
    return this.api.request<Customer>(`/customers/${id}`, { original, changes }, 'PUT');
  }
  /** Changes only the tel (checked), the name (blank keeps it) and a missing ID number; 409 if the tel changed since loaded. */
  /** Admin only; refused (400) when the customer has any payment history, 409 when the account no longer matches. */
  remove(id: number, account: string): Promise<void> { return this.api.request<void>(`/customers/${id}/delete`, { account }); }
  updateContact(id: number, input: { originalContact1: string; contact1: string; name: string; idNo: string | null }): Promise<Customer> {
    return this.api.request<Customer>(`/customers/${id}/contact`, input, 'PUT');
  }
}
