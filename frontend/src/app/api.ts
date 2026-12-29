import { HttpClient, HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { inject, Injectable, InjectionToken } from '@angular/core';
import { firstValueFrom, Subject } from 'rxjs';

export interface TenantSession { id: string; code: string; name: string }
export interface Session { id: number; username: string; permissions: string[]; /** 'admin', 'user' or a custom role code (M07). */ role: string; tenant: TenantSession; mustChangePassword: boolean; /** Peter (the protected administrator) after his first password change: the only account that manages companies. */ superadmin?: boolean }
/** Platform › Companies: a company in the master registry. ready = enabled; false means its setup has not finished. */
/** Licence fields (owner 29 Dec 2026) are null until peter sets a licence. Dates are yyyy-mm-ddT00:00:00 (EAT calendar days). */
export interface PlatformTenant { id: string; code: string; name: string; databaseName: string; ready: boolean; createdUtc: string;
  licenceEndsOn: string | null; licenceCharge: number | null; licencePeriodMonths: number | null }
export interface CreateTenantInput { code: string; name: string; databaseName: string | null;
  licenceEndsOn?: string | null; licenceCharge?: number | null; licencePeriodMonths?: number | null }
/** Peter renews or reactivates a company: endsOn is the last usable day. */
export interface LicenceInput { endsOn: string; charge: number; periodMonths: number; note: string | null }
export interface LicenceHistory { oldEndsOn: string | null; newEndsOn: string; charge: number; periodMonths: number; note: string | null; recordedBy: string; recordedUtc: string }
export type LicenceState = 'NotSet' | 'Active' | 'EndsSoon' | 'Expired';
/** The signed-in company's licence; Expired = view only. */
export interface LicenceView { state: LicenceState; endsOn: string | null; daysLeft: number | null }
/** steps: the setup steps that finished, in order; failedStep/error: where and why setup stopped. */
export interface ProvisionResult { tenant: PlatformTenant; steps: string[]; failedStep: string | null; error: string | null }
export interface LoginRequest { tenantCode: string; username: string; password: string }
/** Canonical desktop dbo.estate (estate_no, estate, start_no, charges). */
export interface Estate { id: number; code: string; name: string; startNo: number; charges: number }
export interface EstateInput { code: string; name: string; startNo: number; charges: number }
/** Canonical desktop dbo.customer. houseCode = estate_no (estate code + number); houseNo = gate_house_no. */
export interface Customer {
  id: number; account: string; name: string; mpesaName: string | null; contact1: string; contact2: string; status: string; accountDate: string;
  category: string; estateId: number | null; estateName: string | null; houseCode: string; houseNo: string; road: string | null; paymentPeriod: number | null;
  charges: number; previousPayDate: string | null; currentBalance: number; smsAllowed: boolean; whatsAppAllowed: boolean; firstPaymentMonth: string;
  /** M21: ID number (unique when set) and system account number (company letter + running number, e.g. K12; never edited). */
  idNo?: string | null; systemAccountNo?: string | null;
  /** M33: garbage pickup day, Monday to Saturday; null = not set. */
  pickupDay?: string | null;
}
/** openingBalance is used on create only. Dates are yyyy-MM-dd. */
export interface CustomerInput {
  name: string; mpesaName: string; contact1: string; contact2: string; status: string; accountDate: string; category: string; estateId: number | null;
  houseNo: string; road: string; paymentPeriod: number; charges: number; previousPayDate: string | null; openingBalance: number;
  smsAllowed: boolean; whatsAppAllowed: boolean; firstPaymentMonth: string;
  /** M21: omitted by older copies (server keeps the stored value); "" clears it. */
  idNo?: string | null;
  /** M33: create only; omitted = server default (next year when the month is before the account date's month). */
  firstPaymentYear?: number | null;
  /** M33: omitted keeps the stored day; "" clears it. */
  pickupDay?: string | null;
}
export interface CustomerPage { items: Customer[]; total: number }
export interface CustomerDefaults { nextAccount: string; today: string; firstPaymentMonth: string }
/** Another customer already uses the number as tel or second tel; the server refuses it on save. */
export interface PhoneCheck { inUse: boolean; account: string | null; name: string | null }
/** M28 phone numbers to fix: kind 'shared' | 'same-twice' | 'format'. */
export interface PhoneIssueCustomer { id: number; account: string; name: string; contact1: string | null; contact2: string | null }
export interface PhoneIssue { number: string; kind: 'shared' | 'same-twice' | 'format'; customers: PhoneIssueCustomer[] }
export interface PhoneConvertResult { converted: number; skipped: { id: number; account: string; number: string; reason: string }[] }

/** M05: one canonical dbo.balance year row (id = idbalance). paid = sum of the twelve month columns. statement* = the OB/{account} line, if any (detail only). */
export interface BalanceRow {
  id: number; account: string; name: string | null; houseCode: string | null; estateId: number | null; estateName: string | null; year: number;
  charges: number; bf: number; openingBalance: number; cBalance: number; paid: number; customerCharges: number | null;
  statementAmount: number | null; statementYear: number | null; firstYear: number | null; lastYear: number | null;
}
export interface BalancePage { items: BalanceRow[]; total: number }
/** Values as loaded; a correction is rejected with 409 if the row changed since. */
export interface BalanceSnapshot { charges: number; bf: number; openingBalance: number; cBalance: number; paid: number }

/** M06: canonical dbo.company_details. Secrets are write-only: only whatApiKeySet is returned; send newWhatApiKey to replace. */
export interface CompanySettings {
  id: number; name: string; address: string; contact: string; email: string; footer1: string; footer2: string; lnm: string;
  sendPaymentReceipt: boolean; autoClear: boolean; enableWhatsApp: boolean; mpesaApi: boolean; serverUrl: string; useWhatApi: boolean;
  whatApiBaseUrl: string; whatApiKeySet: boolean; instanceName: string; senderNo: string; currentMonthAsStartMonth: boolean;
  useSmsGatewayApp: boolean; hasLogo: boolean; version: string;
  /** Receipts when a user matches M-Pesa payments by hand (sendPaymentReceipt covers automatic matching). */
  manualMatchReceipt: boolean;
}
export interface CompanySettingsInput {
  name: string; address: string; contact: string; email: string; footer1: string; footer2: string; lnm: string;
  sendPaymentReceipt: boolean; autoClear: boolean; enableWhatsApp: boolean; mpesaApi: boolean; serverUrl: string; useWhatApi: boolean;
  whatApiBaseUrl: string; newWhatApiKey: string | null; instanceName: string; senderNo: string; currentMonthAsStartMonth: boolean;
  useSmsGatewayApp: boolean; logoBase64: string | null; manualMatchReceipt: boolean;
}
/** M06: canonical dbo.tblsmssettings. apiKeyEditable is false until the server cipher is configured. */
export interface SmsSettings {
  id: number; comNo: string; baud: number | null; gsmTimeOut: number | null; apiAddress: string; apiKeySet: boolean; apiKeyEditable: boolean;
  senderId: string; partnerId: string; mode: number | null; pin: number | null; whatsApp: string; version: string;
}
export interface SmsSettingsInput {
  comNo: string; baud: number | null; gsmTimeOut: number | null; apiAddress: string; newApiKey: string | null; senderId: string; partnerId: string;
  mode: number | null; pin: number | null; whatsApp: string;
}
/** M10: desktop MpesaApiSettings (dbo.tblMpesaApiAuth). Key, secret and initiator password are write-only (only "set" flags). */
export interface MpesaApiSettings {
  id: number; shortcode: string; hoCode: string; initiator: string; baseUrl: string; keySet: boolean; secretSet: boolean; securitySet: boolean; version: string;
}
/** new* secrets: null keeps the stored value. An empty baseUrl keeps the stored (or default) address. */
export interface MpesaApiSettingsInput {
  shortcode: string; hoCode: string; initiator: string; baseUrl: string; newKey: string | null; newSecret: string | null; newSecurity: string | null;
}

export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL', { providedIn: 'root', factory: () => '/api' });
/** M34: Excel import. content = base64 of the .xlsx; row = Excel row number; column = template header ("" when the message names the field). */
export interface ImportFile { fileName: string; content: string }
export interface ImportError { row: number; column: string; message: string }
export interface ImportResult { rows: number; errors: ImportError[]; saved: number }
export class ApiError extends Error {
  /** detail: the server's own safe validation/conflict message (400/409 only), for display inside the active form. */
  constructor(public readonly status: number, message: string, public readonly detail = '') { super(message); }
}
@Injectable({ providedIn: 'root' })
export class Api {
  private readonly http = inject(HttpClient);
  private readonly base = inject(API_BASE_URL);
  private csrf = '';
  private tenantCode: string | null = null;
  private readonly expired = new Subject<void>();
  readonly sessionExpired = this.expired.asObservable();
  private readonly licenceRefused = new Subject<void>();
  /** A change was refused because the licence has expired (the banner then re-reads the licence). */
  readonly licenceRefusals = this.licenceRefused.asObservable();
  clearCsrf(): void { this.csrf = ''; }
  setTenantBinding(code: string | null): void { this.tenantCode = code; this.clearCsrf(); }
  private tenantHeaders(): HttpHeaders {
    return this.tenantCode ? new HttpHeaders({ 'X-Tenant-Code': this.tenantCode }) : new HttpHeaders();
  }
  async refreshCsrf(): Promise<void> {
    this.clearCsrf();
    try {
      const response = await firstValueFrom(this.http.get<{ token: string }>(this.base + '/auth/csrf', { withCredentials: true, headers: this.tenantHeaders() }));
      if (!response?.token || typeof response.token !== 'string') throw new ApiError(503, 'Cannot connect to the application. Please try again.');
      this.csrf = response.token;
    } catch (error) { throw this.failure(error, '/auth/csrf'); }
  }
  async request<T>(path: string, body?: unknown, method = body === undefined ? 'GET' : 'POST'): Promise<T> {
    const unsafe = !['GET', 'HEAD', 'OPTIONS'].includes(method.toUpperCase());
    if (unsafe && !this.csrf) await this.refreshCsrf();
    let headers = path === '/auth/login' ? new HttpHeaders() : this.tenantHeaders();
    if (unsafe) headers = headers.set('X-CSRF-TOKEN', this.csrf);
    try {
      return await firstValueFrom(this.http.request<T>(method, this.base + path, { body, headers, withCredentials: true }));
    } catch (error) { throw this.failure(error, path); }
  }
  /** GET a file (e.g. an Excel export) with the session cookie and tenant binding. */
  async download(path: string): Promise<Blob> {
    try {
      return await firstValueFrom(this.http.get(this.base + path, { headers: this.tenantHeaders(), withCredentials: true, responseType: 'blob' }));
    } catch (error) {
      // A problem body arrives as a Blob for blob requests: read it so the server's message is shown.
      if (error instanceof HttpErrorResponse && error.error instanceof Blob) {
        let body: unknown = null;
        try { body = JSON.parse(await error.error.text()); } catch { body = null; }
        throw this.failure(new HttpErrorResponse({ status: error.status, error: body }), path);
      }
      throw this.failure(error, path);
    }
  }
  private failure(error: unknown, path: string): ApiError {
    if (error instanceof ApiError) return error;
    const status = error instanceof HttpErrorResponse ? error.status : 0;
    // Owner 29 Dec 2026: an expired licence refuses changes; say so in the server's words (end date, view only).
    const refusal = error instanceof HttpErrorResponse && error.error && typeof error.error === 'object' ? error.error as { type?: unknown; title?: unknown } : null;
    if (status === 403 && refusal?.type === 'licence-expired' && typeof refusal.title === 'string') { this.licenceRefused.next(); return new ApiError(403, refusal.title, ''); }
    if (status === 401 && path !== '/auth/login') { this.setTenantBinding(null); this.expired.next(); }
    const message = status === 401
      ? path === '/auth/login' ? 'Check your company code, username and password. Your account or company may be unavailable.' : 'Your session has ended. Please sign in again.'
      : status === 403 ? 'This action is not permitted in your current workspace. Refresh your session if your company or access has changed.'
      : status === 409 ? 'Your workspace changed. Sign out and sign in again before continuing.'
      : status === 429 ? 'Too many attempts. Please wait a minute before trying again.'
      : status === 400 ? 'The request could not be accepted. Check your entries and try again.'
      : status === 0 || status >= 500 ? 'The application is unavailable. Please try again shortly.'
      : 'The request could not be completed. Please try again.';
    const problem = error instanceof HttpErrorResponse && error.error && typeof error.error === 'object' ? error.error as { title?: unknown; detail?: unknown } : null;
    const detail = typeof problem?.detail === 'string' ? problem.detail : typeof problem?.title === 'string' ? problem.title : '';
    return new ApiError(status, message, status === 400 || status === 409 ? detail.slice(0, 500) : '');
  }
}

/** M08: desktop SmsTemplate (dbo.TblSms). placeholders = the tokens the saved text uses (derived by the server). */
export interface MessageTemplate { id: number; title: string; template: string; placeholders: string[]; version: string }
export interface MessageTemplatePage { items: MessageTemplate[]; total: number }
export interface MessageTemplateInput { title: string; template: string }

/** Desktop SmsSettings test send result (the gateway's answer). */
export interface SmsTestResult { sent: boolean; mobile: string; description: string }
/** Desktop top-bar "SMS Balance": credit is null when the provider is not set up or did not answer. */
export interface SmsBalance { credit: number | null }

/** M21 automation: company letter for system account numbers, Require ID number, and the automation log (times are UTC). */
export interface AutomationSettings { accountPrefix: string | null; prefixLocked: boolean; requireIdNo: boolean; nextNumber: number; customersWithoutNumber: number; version: string }
export interface AutomationSettingsInput { accountPrefix: string | null; requireIdNo: boolean }
/** M22 payment links settings; secrets are never returned. */
export interface PaymentLinkSettings {
  isPaybill: boolean; tillNumber: string | null; pullEnabled: boolean; linkSet: boolean; equityUsername: string | null;
  equityPasswordSet: boolean; equityBillerCode: string | null; version: string;
  /** M24 Enable auto matching. */
  autoMatch: boolean;
}
export interface PaymentLinkSettingsUpdate {
  version: string; isPaybill: boolean; tillNumber: string | null; pullEnabled: boolean; equityUsername: string | null;
  newEquityPassword: string | null; equityBillerCode: string | null; autoMatch: boolean;
}
/** M25 monthly balance reminders. Times are EAT wall-clock (nextRunEat has no zone). */
export interface MonthlyRunSummary { year: number; month: number; status: 'sending' | 'done' | 'blocked'; queued: number; skipped: number; sent: number | null; failed: number | null; message: string | null }
export interface MonthlyReminderSettings {
  enabled: boolean; day: number; time: string; templateId: number | null; templateTitle: string | null;
  lastRun: MonthlyRunSummary | null; nextRunEat: string | null; version: string;
}
export interface MonthlyReminderSettingsUpdate { enabled: boolean; day: number; time: string; templateId: number | null; version: string }
/** Shown once when generated. */
export interface PaymentLinksCreated { c2bValidate: string; c2bConfirm: string; familyNotify: string; equityBase: string }
export interface AssignNumbersResult { assigned: number; first: string | null; last: string | null; settings: AutomationSettings }
export interface AccountNumberSmsResult { sent: boolean; mobile: string | null; message: string; description: string }
export type AutomationStatus = 'done' | 'skipped' | 'failed';
export interface AutomationLogEntry {
  id: number; recordedUtc: string; kind: string; status: AutomationStatus; customerId: number | null; account: string | null;
  customerName: string | null; phone: string | null; reference: string | null; message: string;
}
export interface AutomationLogPage { items: AutomationLogEntry[]; total: number }

/** M09: desktop ProcessedMpesa (dbo.mpesa_details). matched = posted to the customer's statement (desktop status 1). */
export interface MpesaPayment {
  id: number; transactionNumber: string; customerName: string | null; entryDate: string | null; transactionDate: string | null;
  transactionTime: string | null; tel: string | null; amount: number | null; matched: boolean; matchRevision: number;
  /** M22: received through a payment link or pull (not copied from an SMS), and the account the customer typed. */
  fromApi: boolean; billRef: string | null;
}
export interface MpesaPaymentPage { items: MpesaPayment[]; total: number; totalAmount: number }
/** M09: desktop MpesaFullMessages (dbo.mpesa_message). */
export interface MpesaMessage { id: number; date: string | null; message: string | null; used: number | null }
export interface MpesaMessagePage { items: MpesaMessage[]; total: number }

// M07 roles (default permissions) and users. Effective permissions = role defaults + individual extras; Admin has everything.
export interface Role { id: number; code: string; name: string; isAdmin: boolean; isBuiltIn: boolean; permissions: string[]; users: number; version: string }
export interface RoleInput { name: string; permissions: string[] }
export interface UserAccount {
  id: number; username: string; role: string; roleName: string; enabled: boolean; mustChangePassword: boolean; locked: boolean;
  extraPermissions: string[]; permissions: string[]; self: boolean; editable: boolean; version: string;
}
export interface UserCreate { username: string; role: string; password: string; extraPermissions: string[] }
export interface UserChanges { role: string; enabled: boolean; extraPermissions: string[] }

// M23 admin dashboard (GET /api/dashboard). Billed and outstanding match Who owes; collected matches Collections by date.
export interface DashboardTiles {
  activeCustomers: number; newThisMonth: number; inactiveCustomers: number; billed: number; collected: number;
  outstanding: number; owingCustomers: number; mpesaToday: number; mpesaTodayCount: number; mpesaUnmatchedToday: number;
}
export interface DashboardMonth { month: number; billed: number; collected: number }
export type DashboardAttentionKey = 'mpesa-unmatched' | 'zero-charges' | 'estate-no-charges' | 'must-change-password' | 'sms-key';
export interface DashboardAttention { key: DashboardAttentionKey; count: number; text: string }
export interface DashboardEstateRow { estateId: number | null; name: string; customers: number; billed: number; collected: number; outstanding: number }
export interface DashboardView {
  year: number; month: number; updatedEat: string; estateId: number | null; estateName: string | null; tiles: DashboardTiles;
  months: DashboardMonth[]; attention: DashboardAttention[]; estates: DashboardEstateRow[]; total: DashboardEstateRow;
}

/** M26 automation simulator. mode: 'paybill' | 'buygoods' | null (the company's own). paidAtEat: local EAT 'yyyy-MM-ddTHH:mm'. */
export interface SimulatedPaymentInput {
  mode: 'paybill' | 'buygoods' | null; amount: number; phone: string | null; name: string | null; account: string | null;
  paidAtEat: string | null; asIfAutoMatch: boolean; asIfReceipts: boolean;
  /** Real runs only (required there): every SMS for the payment goes to this number. */
  smsTo?: string | null;
}
export type SimulationState = 'done' | 'skipped' | 'not-reached' | 'failed';
export interface SimulationStep { key: 'received' | 'matched' | 'posted' | 'acknowledgement'; state: SimulationState; message: string }
export interface SimulatedPosting { account: string; name: string; year: number; month: number; amount: number; owedBefore: number | null; owedAfter: number | null }
export interface SimulatedReceipt { kind: 'receipt' | 'thanks'; status: string; phone: string | null; message: string; error: string | null }
export interface SimulatedLogLine { kind: string; status: string; account: string | null; message: string }
/** Random scenarios: 5 previews for random customers. Case: Exact | More | Less | Another way | No match. */
export interface ScenarioInput { mode: 'paybill' | 'buygoods'; asIfAutoMatch: boolean; asIfReceipts: boolean; smsTo?: string | null }
export interface PaymentScenario { case: string; account: string | null; name: string | null; owed: number | null; input: SimulatedPaymentInput; result: PaymentSimulation }
export interface ScenarioRun { paybill: boolean; items: PaymentScenario[]; note: string | null }
export interface PaymentSimulation {
  transactionId: string; paybill: boolean; steps: SimulationStep[]; matchReason: string | null;
  candidates: { account: string; name: string }[]; posting: SimulatedPosting | null; receipts: SimulatedReceipt[]; log: SimulatedLogLine[];
}
export interface MonthlyReminderPreviewRow { rowId: number | null; account: string; name: string; balance: number | null; mobile: string | null; message: string; eligible: boolean; reason: string | null }
export interface MonthlyReminderPreview {
  enabled: boolean; templateId: number | null; templateTitle: string | null; blockedReason: string | null;
  owing: number; eligible: number; skipped: number; skipReasons: { reason: string; count: number }[]; rows: MonthlyReminderPreviewRow[];
}
export interface RealRunStatus { allowed: boolean; reason: string | null; remindersAllowed: boolean }
/** Real simulated payments (Development only): queued through the real path; every SMS goes to smsTo. */
export interface QueuedScenario { case: string; account: string | null; name: string | null; owed: number | null; input: SimulatedPaymentInput; transactionId: string }
export interface ScenarioQueued { paybill: boolean; items: QueuedScenario[]; note: string | null }
export type SimulatedStage = 'waiting' | 'unmatched' | 'matched' | 'failed' | 'undone';
export interface SimulatedPaymentStatus { transactionId: string; stage: SimulatedStage; account: string | null; year: number | null; month: number | null;
  receiptStatus: string | null; receiptPhone: string | null; receiptError: string | null; lastLog: string | null }
export interface UndoResult { undone: number; failed: { transactionId: string; reason: string }[]; pending: number }
export interface TestPaymentQueued { transactionId: string }
export interface ReminderRunNowResult { outcome: 'started' | 'already-ran' | 'off' | 'blocked' | 'nothing-owed'; message: string }
export interface PullNowResult { fetched: number }
