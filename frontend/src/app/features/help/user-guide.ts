/**
 * The user guide: short steps for daily work. One source for the in-app page (/help) and the PDF download.
 * Labels in quotes are the button and menu names as they appear on screen; keep them in step with the screens.
 * What you see depends on your permissions: Admin sees everything.
 */
export interface GuideSection {
  id: string;
  title: string;
  /** Where to find it in the top menu. */
  where: string;
  steps: string[];
  tips?: string[];
}

export const GUIDE_TITLE = 'Cristore Services: user guide';
export const GUIDE_INTRO = 'Short steps for daily work. Words in quotes are buttons on screen. You see only the menus your role allows.';

export const GUIDE: GuideSection[] = [
  {
    id: 'services', title: 'Services', where: 'Accounts > Services',
    steps: [
      'Open Accounts > Services.',
      'Click "New service".',
      'Enter the name and price, then "Save".',
      'Services appear as items when you create an invoice.'
    ]
  },
  {
    id: 'estates', title: 'Estates', where: 'Estates',
    steps: [
      'Open Estates and click "New estate".',
      'Enter code, name, start number and monthly charges, then "Save".',
      'Many estates at once: "Import from Excel" > "Download template" > fill it > choose the file > "Check file" > "Save".'
    ],
    tips: ['Charges must be more than 0. New customers in the estate take these charges.']
  },
  {
    id: 'customers', title: 'Customers (create / import)', where: 'Customers > Customers',
    steps: [
      'Open Customers > Customers and click "New customer".',
      'Enter name, M-Pesa name and tel number (07XXXXXXXX or 01XXXXXXXX).',
      'Choose the estate, house no., type (Cash or Credit), charges and first payment month and year.',
      'Optional: pickup day, second tel, SMS allowed. Click "Save".',
      'Import: add estates first, then "Import from Excel" > "Download template" > fill one row per customer > choose the file > "Check file" > "Save".'
    ],
    tips: [
      'The grey example row in the template is ignored; you can leave it.',
      'Nothing is saved until the whole file has no errors.',
      'Edit: pencil icon. Delete (Admin): bin icon, only for a customer with no payments at all.',
      'A customer who left: set Status to InActive. "Reactivate" brings them back.'
    ]
  },
  {
    id: 'monthly', title: 'Monthly billing', where: 'Customers > Billing',
    steps: [
      'Once a year: Billing > Generate a year > choose the year > "Generate".',
      'Tick "Exclude customers with no payment in 12 months who owe" to leave them out (they become InActive).',
      'Billing > Month by month shows every customer, month by month (0 = nothing paid yet).',
      'Search or pick an estate to narrow the list. Double-click a name to see that customer\'s payments.',
      'Double-click a month to correct it (needs edit rights; give a reason).',
      '"Print with months" or "Excel" to share the list.'
    ],
    tips: ['Once next year\'s list exists for a customer, new payments go to that year only.']
  },
  {
    id: 'invoices', title: 'Invoices (credit customers)', where: 'Customers > Invoices',
    steps: [
      'Open Customers > Invoices and click "New invoice".',
      'Choose the credit customer and the date.',
      'Add items (services or typed lines), quantity and price, then "Save invoice".',
      'Open an invoice to print it, or "Cancel invoice" with a reason.'
    ],
    tips: ['Only Credit customers can be invoiced. Unpaid invoices show under Receivables.']
  },
  {
    id: 'receive', title: 'Receive payment', where: 'Customers > Billing > Payments, or Customers > Payments received',
    steps: [
      'Monthly customer: Billing > Payments > "Receive payment".',
      'Pick the customer, the month paid for, amount, date and mode (Cash, M-Pesa or Bank), then "Save payment".',
      'Invoice customer: Customers > Payments received > "Receive payment".',
      'Pick the customer, amount and mode; "Apply oldest first" spreads it over unpaid invoices. "Save payment".',
      '"Print receipt" to give the customer a receipt.'
    ],
    tips: ['A wrong payment is reversed (open it > "Reverse payment" with a reason), never edited.']
  },
  {
    id: 'matching', title: 'M-Pesa matching', where: 'M-Pesa > Payments',
    steps: [
      'Open M-Pesa > Payments to see received M-Pesa payments not yet matched.',
      'One payment: click the match icon on its row, choose the customer and month, then "Post payment".',
      'Many payments: "Match several" > "Find matches" > check the list > match the ready rows.',
      'If automatic matching is on (Settings), most payments are matched for you; the rest stay here.'
    ],
    tips: ['Matched payments appear in Billing > Payments and on the customer\'s statement.']
  },
  {
    id: 'reminders', title: 'Send reminders', where: 'Messages > SMS debt reminders',
    steps: [
      'Open Messages > SMS debt reminders.',
      'Choose a template and filters (estate, amount owed), then "Find".',
      '"Select all eligible" or tick customers one by one.',
      '"Review" to check the messages, then "Confirm and send".',
      'Sending runs in the background; "Last send list" shows what was sent.'
    ],
    tips: ['Edit message wording in Messages > Message templates.']
  },
  {
    id: 'statement', title: 'Customer statement', where: 'Customers > Customers',
    steps: [
      'Open Customers > Customers and find the customer.',
      'Click the statement icon on the row.',
      '"Print statement" or "Export to Excel".',
      'All customers of an estate: Billing > Estate statements > "Print estate statements".'
    ]
  },
  {
    id: 'expenses', title: 'Expenses', where: 'Accounts > Expenses',
    steps: [
      'First time: add expense types in Accounts > Expense types ("New expense type").',
      'Open Accounts > Expenses and click "New expense".',
      'Enter date, type, supplier (optional), amount and how it was paid, then "Save".',
      'Not paid yet? Choose "Pay later" and use "Pay" when you pay it.'
    ],
    tips: ['Supplier balances are under Suppliers > Payables.']
  },
  {
    id: 'reports', title: 'Reports', where: 'Dashboard, Customers > Billing, Accounts',
    steps: [
      'Dashboard (Admin): billed, collected and owed at a glance.',
      'Billing > Who owes: customers with balances; print or export.',
      'Billing > Collections by date: money received per day; "Print day totals".',
      'Billing > Estate statements: statements for a whole estate.',
      'Accounts > Income and Accounts > Profit & Loss: income against expenses for a period.',
      'Customers > Receivables: unpaid invoices.'
    ]
  },
  {
    id: 'users', title: 'Users', where: 'Users (Admin)',
    steps: [
      'Open Users. Roles: "New role" > name it > tick what it may do > "Save".',
      'Users: "New user" > username, name, password and role > "Save".',
      'The user signs in with the company code, username and password.',
      'Forgot password: "Reset password" on the user. Untick "Enabled (can sign in)" to stop access.'
    ],
    tips: ['Admin can do everything in the company. Give other users only what their work needs.', 'After 5 minutes idle you are signed out; enter your password to continue.',
      'Amber bar at the top: the licence ends soon. Red bar: it has expired, so you can view, print and export but not save. Contact Cristore to renew.']
  }
];
