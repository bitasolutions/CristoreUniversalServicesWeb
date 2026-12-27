-- Desktop business schema for a NEW company database (structure only; no rows).
-- Generated from the desktop catalog; see database/baseline/README.md. Applied only by tenant provisioning, never to existing tenants.
-- Web objects are left out: migrations 001+ create them on top of this baseline.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
GO
IF OBJECT_ID(N'dbo.accounts', N'U') IS NULL
CREATE TABLE dbo.[accounts] (
    [idaccounts] int IDENTITY(1,1) NOT NULL,
    [account_number] varchar(45) NOT NULL,
    [name] varchar(100) NOT NULL,
    [balance] decimal(15,2) NOT NULL CONSTRAINT [DF__accounts__balanc__04E4BC85] DEFAULT ((0.00)),
    [note] varchar(255) NULL,
    CONSTRAINT [primary] PRIMARY KEY CLUSTERED ([idaccounts])
);
GO
IF OBJECT_ID(N'dbo.annualbalances', N'U') IS NULL
CREATE TABLE dbo.[annualbalances] (
    [id] int IDENTITY(1,1) NOT NULL,
    [year] int NULL,
    [account] varchar(55) NULL,
    [periodpay] decimal(10,2) NULL,
    [paydate] date NULL,
    [paytrn] varchar(55) NULL,
    [billamt] decimal(15,2) NULL,
    [estateid] int NULL,
    [charges] decimal(10,2) NULL,
    [openingbal] decimal(15,2) NOT NULL CONSTRAINT [DF__annualbal__openi__06CD04F7] DEFAULT ((0.00)),
    [bf] decimal(10,2) NOT NULL CONSTRAINT [DF__annualbalanc__bf__07C12930] DEFAULT ((0.00)),
    CONSTRAINT [primary1] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.balance', N'U') IS NULL
CREATE TABLE dbo.[balance] (
    [idbalance] int IDENTITY(1,1) NOT NULL,
    [account] varchar(45) NOT NULL,
    [code] varchar(45) NOT NULL CONSTRAINT [DF__balance__code__09A971A2] DEFAULT ((0)),
    [january] decimal(15,0) NOT NULL CONSTRAINT [DF__balance__january__0A9D95DB] DEFAULT ((0)),
    [february] decimal(15,0) NOT NULL CONSTRAINT [DF__balance__februar__0B91BA14] DEFAULT ((0)),
    [march] decimal(15,0) NOT NULL CONSTRAINT [DF__balance__march__0C85DE4D] DEFAULT ((0)),
    [april] decimal(15,0) NOT NULL CONSTRAINT [DF__balance__april__0D7A0286] DEFAULT ((0)),
    [may] decimal(15,0) NOT NULL CONSTRAINT [DF__balance__may__0E6E26BF] DEFAULT ((0)),
    [june] decimal(15,0) NOT NULL CONSTRAINT [DF__balance__june__0F624AF8] DEFAULT ((0)),
    [july] decimal(15,0) NOT NULL CONSTRAINT [DF__balance__july__10566F31] DEFAULT ((0)),
    [august] decimal(15,0) NOT NULL CONSTRAINT [DF__balance__august__114A936A] DEFAULT ((0)),
    [september] decimal(15,0) NOT NULL CONSTRAINT [DF__balance__septemb__123EB7A3] DEFAULT ((0)),
    [october] decimal(15,0) NOT NULL CONSTRAINT [DF__balance__october__1332DBDC] DEFAULT ((0)),
    [november] decimal(15,0) NOT NULL CONSTRAINT [DF__balance__novembe__14270015] DEFAULT ((0)),
    [december] decimal(15,0) NOT NULL CONSTRAINT [DF__balance__decembe__151B244E] DEFAULT ((0)),
    [year] int NOT NULL CONSTRAINT [DF__balance__year__160F4887] DEFAULT ((2000)),
    [estateid] int NULL,
    [openingbalance] decimal(15,2) NOT NULL CONSTRAINT [DF__balance__opening__17036CC0] DEFAULT ((0.00)),
    [charges] decimal(10,2) NOT NULL CONSTRAINT [DF__balance__charges__17F790F9] DEFAULT ((0.00)),
    [bf] decimal(10,2) NOT NULL CONSTRAINT [DF__balance__bf__18EBB532] DEFAULT ((0.00)),
    [cbalance] decimal(15,2) NOT NULL CONSTRAINT [DF__balance__cbalanc__19DFD96B] DEFAULT ((0.00)),
    [StartingMonth] int NOT NULL CONSTRAINT [DF__balance__Startin__0880433F] DEFAULT ((1)),
    [hasPreviousYear] bit NOT NULL CONSTRAINT [DF__balance__hasPrev__64C5FE69] DEFAULT ((0)),
    CONSTRAINT [primary2] PRIMARY KEY CLUSTERED ([idbalance])
);
GO
IF OBJECT_ID(N'dbo.broadband', N'U') IS NULL
CREATE TABLE dbo.[broadband] (
    [idbroadband] int IDENTITY(1,1) NOT NULL,
    [message] varchar(255) NOT NULL,
    CONSTRAINT [primary3] PRIMARY KEY CLUSTERED ([idbroadband])
);
GO
IF OBJECT_ID(N'dbo.cash_cust', N'U') IS NULL
CREATE TABLE dbo.[cash_cust] (
    [idcash_cust] int IDENTITY(1,1) NOT NULL,
    [account] varchar(45) NOT NULL,
    [contact1] varchar(45) NOT NULL,
    [contact2] varchar(45) NOT NULL,
    [monthyear] varchar(45) NOT NULL,
    [date] date NOT NULL,
    [amount] decimal(15,2) NOT NULL,
    [payment_id] varchar(45) NOT NULL,
    [paid] int NOT NULL CONSTRAINT [DF__cash_cust__paid__1CBC4616] DEFAULT ((0)),
    [estate_code] varchar(45) NOT NULL,
    CONSTRAINT [primary4] PRIMARY KEY CLUSTERED ([idcash_cust])
);
GO
IF OBJECT_ID(N'dbo.company_details', N'U') IS NULL
CREATE TABLE dbo.[company_details] (
    [idcompany] int NOT NULL,
    [name] varchar(255) NOT NULL,
    [address] varchar(110) NULL,
    [contact] varchar(50) NULL,
    [footer1] varchar(max) NULL,
    [footer2] varchar(max) NULL,
    [email] varchar(100) NOT NULL,
    [image] varbinary(max) NOT NULL,
    [lnm] varchar(30) NULL,
    [EnableWhatsApp] bit NOT NULL CONSTRAINT [DF__company_d__Enabl__078C1F06] DEFAULT ((0)),
    [AutoClear] bit NOT NULL CONSTRAINT [DF__company_d__AutoC__0880433F] DEFAULT ((0)),
    [SendPaymentReceipt] bit NOT NULL CONSTRAINT [DF__company_d__SendP__09746778] DEFAULT ((0)),
    [MpesaApi] bit NOT NULL CONSTRAINT [DF__company_d__Mpesa__0A688BB1] DEFAULT ((0)),
    [ServerUrl] varchar(150) NULL,
    [UseWhatApi] bit NULL CONSTRAINT [DF__company_d__UseWh__4AFA7417] DEFAULT ((0)),
    [WhatApibaseUrl] varchar(150) NOT NULL CONSTRAINT [DF__company_d__WhatA__4BEE9850] DEFAULT ('https://api.apiwap.com/api/v1'),
    [WhatApiKey] varchar(150) NOT NULL CONSTRAINT [DF__company_d__WhatA__4CE2BC89] DEFAULT (''),
    [IsThirdPartyWhatApp] bit NOT NULL CONSTRAINT [DF__company_d__IsThi__5326711B] DEFAULT ((0)),
    [SenderNo] varchar(50) NULL,
    [InstanceName] varchar(50) NULL,
    [CurrentMonthAsStartMonth] bit NOT NULL CONSTRAINT [DF__company_d__Curre__584B18EB] DEFAULT ((0)),
    [UseSmsGatewayApp] bit NOT NULL CONSTRAINT [DF_company_details_UseSmsGatewayApp] DEFAULT ((0)),
    CONSTRAINT [primary5] PRIMARY KEY CLUSTERED ([idcompany])
);
GO
IF OBJECT_ID(N'dbo.customer', N'U') IS NULL
CREATE TABLE dbo.[customer] (
    [idcustomer] int IDENTITY(1,1) NOT NULL,
    [account] varchar(45) NOT NULL,
    [name] varchar(100) NOT NULL,
    [contact1] varchar(50) NOT NULL,
    [contact2] varchar(50) NOT NULL,
    [status] varchar(45) NOT NULL,
    [account_date] date NOT NULL,
    [category] varchar(50) NOT NULL,
    [estate_no] varchar(55) NULL,
    [gate_house_no] varchar(45) NOT NULL,
    [paymentperiod] int NULL CONSTRAINT [DF__customer__paymen__1F98B2C1] DEFAULT ((1)),
    [charges] decimal(15,2) NOT NULL CONSTRAINT [DF__customer__charge__208CD6FA] DEFAULT ((0.00)),
    [previouspaydate] date NULL,
    [mpesaname] varchar(150) NULL,
    [estateid] int NULL,
    [currentbalance] decimal(35,2) NOT NULL CONSTRAINT [DF__customer__curren__2180FB33] DEFAULT ((0.00)),
    [smsallowed] bit NOT NULL CONSTRAINT [DF__customer__smsall__22751F6C] DEFAULT ((1)),
    [whatsappallowed] bit NOT NULL CONSTRAINT [DF__customer__whatsa__236943A5] DEFAULT ((0)),
    [CustomerRd] varchar(150) NULL,
    [FirstPaymentMonth] varchar(50) NOT NULL CONSTRAINT [DF__customer__FirstP__07220AB2] DEFAULT ('January'),
    CONSTRAINT [primary6] PRIMARY KEY CLUSTERED ([idcustomer])
);
GO
IF OBJECT_ID(N'dbo.customer_statement', N'U') IS NULL
CREATE TABLE dbo.[customer_statement] (
    [idcustomer_statement] int IDENTITY(1,1) NOT NULL,
    [invoice_no] varchar(45) NOT NULL,
    [cust_acc] varchar(45) NOT NULL,
    [date] date NOT NULL,
    [amount] decimal(15,2) NOT NULL,
    [paid] decimal(15,2) NOT NULL CONSTRAINT [DF__customer_s__paid__25518C17] DEFAULT ((0.00)),
    [memo] varchar(55) NULL,
    [entrydate] date NULL,
    [statementcomment] varchar(100) NULL,
    [billyear] int NULL,
    [IsOpeningAcc] bit NOT NULL CONSTRAINT [DF__customer___IsOpe__67A26B14] DEFAULT ((0)),
    CONSTRAINT [primary7] PRIMARY KEY CLUSTERED ([idcustomer_statement])
);
GO
IF OBJECT_ID(N'dbo.delivery_summary', N'U') IS NULL
CREATE TABLE dbo.[delivery_summary] (
    [iddelivery_summary] int IDENTITY(1,1) NOT NULL,
    [delivery_no] varchar(45) NOT NULL,
    [cust_acc] varchar(45) NOT NULL,
    [date] varchar(45) NOT NULL,
    [user_name] varchar(45) NOT NULL,
    [used] int NOT NULL CONSTRAINT [DF__delivery_s__used__2739D489] DEFAULT ((0)),
    CONSTRAINT [primary8] PRIMARY KEY CLUSTERED ([iddelivery_summary])
);
GO
IF OBJECT_ID(N'dbo.estate', N'U') IS NULL
CREATE TABLE dbo.[estate] (
    [id] int IDENTITY(1,1) NOT NULL,
    [estate_no] varchar(5) NOT NULL,
    [estate] varchar(255) NOT NULL,
    [start_no] int NOT NULL CONSTRAINT [DF__estate__start_no__29221CFB] DEFAULT ((1)),
    [charges] decimal(15,2) NOT NULL,
    CONSTRAINT [primary9] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.estates', N'U') IS NULL
CREATE TABLE dbo.[estates] (
    [Name] varchar(100) NULL,
    [Ol] varchar(50) NULL,
    [Tel] varchar(50) NULL,
    [Estate] varchar(50) NULL,
    [RD] varchar(50) NULL
);
GO
IF OBJECT_ID(N'dbo.expenses_category', N'U') IS NULL
CREATE TABLE dbo.[expenses_category] (
    [id] int IDENTITY(1,1) NOT NULL,
    [expenses_category] varchar(105) NOT NULL,
    CONSTRAINT [primary10] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.invoice_items', N'U') IS NULL
CREATE TABLE dbo.[invoice_items] (
    [idinvoice] int IDENTITY(1,1) NOT NULL,
    [invoice_no] varchar(45) NOT NULL,
    [code] varchar(45) NOT NULL,
    [service] varchar(255) NOT NULL,
    [charges] decimal(15,2) NOT NULL,
    [col_total] decimal(15,2) NOT NULL,
    [total] decimal(15,2) NOT NULL,
    [date] date NOT NULL,
    [monthyear] varchar(45) NOT NULL,
    [dn_no] varchar(45) NOT NULL,
    CONSTRAINT [primary11] PRIMARY KEY CLUSTERED ([idinvoice])
);
GO
IF OBJECT_ID(N'dbo.invoice_summary', N'U') IS NULL
CREATE TABLE dbo.[invoice_summary] (
    [idinvoice_summary] int IDENTITY(1,1) NOT NULL,
    [invoice_no] varchar(45) NOT NULL,
    [cust_account] varchar(45) NOT NULL,
    [amount] decimal(15,2) NOT NULL,
    [username] varchar(45) NOT NULL,
    [monthyear] varchar(45) NOT NULL,
    [dn_no] varchar(45) NOT NULL,
    [date] varchar(45) NOT NULL,
    [paid] int NOT NULL CONSTRAINT [DF__invoice_su__paid__2CF2ADDF] DEFAULT ((0)),
    CONSTRAINT [primary12] PRIMARY KEY CLUSTERED ([idinvoice_summary])
);
GO
IF OBJECT_ID(N'dbo.invoicehistory', N'U') IS NULL
CREATE TABLE dbo.[invoicehistory] (
    [id] int IDENTITY(1,1) NOT NULL,
    [account] varchar(55) NULL,
    [invoiceno] varchar(55) NULL,
    [actiondate] date NULL,
    [credit] decimal(12,2) NULL,
    [debit] decimal(12,2) NULL,
    [entryby] varchar(55) NULL,
    [transactionno] varchar(55) NULL,
    [paymentno] varchar(55) NULL,
    [services] varchar(255) NULL,
    CONSTRAINT [primary13] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.invoicepayment', N'U') IS NULL
CREATE TABLE dbo.[invoicepayment] (
    [id] int IDENTITY(1,1) NOT NULL,
    [paymentno] varchar(55) NULL,
    [paidamt] decimal(12,2) NULL,
    [entrydate] date NULL,
    [paymode] varchar(55) NULL,
    [transactionno] varchar(55) NULL,
    CONSTRAINT [primary14] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.kijani_1', N'U') IS NULL
CREATE TABLE dbo.[kijani_1] (
    [Account] varchar(50) NULL,
    [Name] varchar(100) NULL,
    [Tel1] varchar(50) NULL,
    [Tel2] varchar(50) NULL,
    [RoaD] varchar(50) NULL,
    [Apartment] varchar(50) NULL,
    [estate_no] varchar(50) NULL,
    [Street] varchar(50) NULL,
    [HSENO] varchar(50) NULL,
    [Charges] money NULL,
    [bf] float NULL,
    [JAN] float NULL,
    [FEB] float NULL,
    [MARCH] decimal(18,0) NULL,
    [APRIL] float NULL,
    [MAY] float NULL,
    [JUNE] float NULL,
    [JULY] float NULL,
    [AUG] float NULL,
    [SEP] float NULL,
    [OCT] float NULL,
    [NOV] float NULL,
    [DEC] float NULL
);
GO
IF OBJECT_ID(N'dbo.location', N'U') IS NULL
CREATE TABLE dbo.[location] (
    [id_location] int NOT NULL,
    [location] varchar(255) NOT NULL,
    CONSTRAINT [primary15] PRIMARY KEY CLUSTERED ([id_location])
);
GO
IF OBJECT_ID(N'dbo.message', N'U') IS NULL
CREATE TABLE dbo.[message] (
    [idmessage] int NOT NULL CONSTRAINT [DF__message__idmessa__3493CFA7] DEFAULT ((1)),
    [message] varchar(45) NOT NULL,
    CONSTRAINT [primary16] PRIMARY KEY CLUSTERED ([idmessage])
);
GO
IF OBJECT_ID(N'dbo.monthly_expense', N'U') IS NULL
CREATE TABLE dbo.[monthly_expense] (
    [idmonthly_expense] int IDENTITY(1,1) NOT NULL,
    [expenseid] int NULL,
    [amount] decimal(15,2) NOT NULL,
    [date] date NOT NULL,
    [username] varchar(45) NOT NULL,
    [expensememo] varchar(255) NULL,
    CONSTRAINT [primary17] PRIMARY KEY CLUSTERED ([idmonthly_expense])
);
GO
IF OBJECT_ID(N'dbo.mpesa_details', N'U') IS NULL
CREATE TABLE dbo.[mpesa_details] (
    [idvouchermpesa] int IDENTITY(1,1) NOT NULL,
    [transaction_number] varchar(225) NOT NULL,
    [customer_name] varchar(200) NULL,
    [entry_date] date NULL,
    [amount] decimal(15,2) NULL,
    [transaction_date] varchar(15) NULL CONSTRAINT [DF__mpesa_det__trans__03BB8E22] DEFAULT (NULL),
    [transaction_time] varchar(15) NULL CONSTRAINT [DF__mpesa_det__trans__04AFB25B] DEFAULT (NULL),
    [full_message] text NULL,
    [status] int NULL CONSTRAINT [DF__mpesa_det__statu__05A3D694] DEFAULT ('0'),
    [username] varchar(45) NULL,
    [tel] varchar(15) NULL,
    [usedat] varchar(50) NULL,
    [fullmessageid] int NULL,
    [IsVerified] bit NOT NULL CONSTRAINT [DF__mpesa_det__IsVer__7FAD6821] DEFAULT ((0)),
    [VerifiedBy] varchar(50) NULL,
    [VerifiedTime] datetime NULL,
    [BranchId] int NOT NULL CONSTRAINT [DF__mpesa_det__Branc__00A18C5A] DEFAULT ((0)),
    [RemoteUploaded] bit NOT NULL CONSTRAINT [DF__mpesa_det__Remot__0195B093] DEFAULT ((0)),
    [IsKbcTran] bit NULL CONSTRAINT [DF__mpesa_det__IsKbc__58E8A0BB] DEFAULT ((0)),
    [ProcessingDate] date NOT NULL CONSTRAINT [DF__mpesa_det__Proce__13AA3F2D] DEFAULT (getdate()),
    CONSTRAINT [PK__mpesa_de__CB6727E9912A63AA] PRIMARY KEY CLUSTERED ([idvouchermpesa])
);
GO
IF OBJECT_ID(N'dbo.mpesa_details_deleted', N'U') IS NULL
CREATE TABLE dbo.[mpesa_details_deleted] (
    [idvouchermpesa] int IDENTITY(1,1) NOT NULL,
    [transaction_number] varchar(225) NULL,
    [customer_name] varchar(200) NULL,
    [entry_date] date NULL,
    [amount] decimal(15,2) NULL,
    [transaction_date] varchar(15) NULL CONSTRAINT [DF__mpesa_transaction_date] DEFAULT (NULL),
    [transaction_time] varchar(15) NULL CONSTRAINT [DF__mpesa_transaction_time] DEFAULT (NULL),
    [full_message] text NULL,
    [status] int NULL CONSTRAINT [DF__mpesa_status] DEFAULT ('0'),
    [username] varchar(45) NULL,
    [tel] varchar(15) NULL,
    [usedat] varchar(50) NULL,
    [fullmessageid] int NULL,
    [IsVerified] bit NOT NULL CONSTRAINT [DF__mpesa_IsVerified] DEFAULT ((0)),
    [VerifiedBy] varchar(50) NULL,
    [VerifiedTime] datetime NULL,
    [BranchId] int NOT NULL CONSTRAINT [DF__mpesa_BranchId] DEFAULT ((0)),
    [RemoteUploaded] bit NOT NULL CONSTRAINT [DF__mpesa_RemoteUploaded] DEFAULT ((0)),
    [IsKbcTran] bit NULL CONSTRAINT [DF__mpesa_IsKbcTran] DEFAULT ((0)),
    [Ho] varchar(50) NULL,
    [FromApi] bit NOT NULL CONSTRAINT [DF__mpesa_det__FromApi] DEFAULT ((0)),
    [ProcessingDate] date NOT NULL CONSTRAINT [DF__mpesa_ProcessingDate] DEFAULT (getdate()),
    [DeletedBy] varchar(225) NULL,
    [DeleteDate] datetime NULL,
    [DeletedIdvoucherMpesa] int NULL,
    CONSTRAINT [PK__idvouchermpesa] PRIMARY KEY CLUSTERED ([idvouchermpesa])
);
GO
IF OBJECT_ID(N'dbo.mpesa_message', N'U') IS NULL
CREATE TABLE dbo.[mpesa_message] (
    [idmpesa_message] int IDENTITY(1,1) NOT NULL,
    [date] datetime NULL,
    [message] nvarchar(max) NULL,
    [used] int NULL CONSTRAINT [DF__mpesa_mess__used__0880433F] DEFAULT ('0'),
    CONSTRAINT [PK__mpesa_me__BF7295E894245F25] PRIMARY KEY CLUSTERED ([idmpesa_message])
);
GO
IF OBJECT_ID(N'dbo.MpesaContacts', N'U') IS NULL
CREATE TABLE dbo.[MpesaContacts] (
    [id] int IDENTITY(1,1) NOT NULL,
    [contact] varchar(50) NOT NULL,
    [name] varchar(50) NOT NULL,
    CONSTRAINT [PK_tblMpesaContacts] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.mpesafull_mesages', N'U') IS NULL
CREATE TABLE dbo.[mpesafull_mesages] (
    [idmpesafull] int IDENTITY(1,1) NOT NULL,
    [messages] varchar(255) NOT NULL,
    [date] date NOT NULL,
    [time] time(7) NULL,
    CONSTRAINT [primary20] PRIMARY KEY CLUSTERED ([idmpesafull])
);
GO
IF OBJECT_ID(N'dbo.mpesatrxcharges', N'U') IS NULL
CREATE TABLE dbo.[mpesatrxcharges] (
    [id] int IDENTITY(1,1) NOT NULL,
    [entrydate] date NULL,
    [trxdetails] varchar(105) NULL,
    [charges] decimal(10,2) NULL,
    [isprocessed] bit NULL,
    [messagetype] varchar(55) NULL,
    CONSTRAINT [primary21] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.new_message', N'U') IS NULL
CREATE TABLE dbo.[new_message] (
    [idnew_message] int IDENTITY(1,1) NOT NULL,
    [sender] varchar(45) NOT NULL,
    [message] varchar(255) NOT NULL,
    [processed] int NOT NULL CONSTRAINT [DF__new_messa__proce__3B40CD36] DEFAULT ((0)),
    [time] time(7) NULL,
    CONSTRAINT [primary22] PRIMARY KEY CLUSTERED ([idnew_message])
);
GO
IF OBJECT_ID(N'dbo.new_mpesa', N'U') IS NULL
CREATE TABLE dbo.[new_mpesa] (
    [idnew_mpesa] int NOT NULL,
    [message] varchar(255) NULL,
    CONSTRAINT [primary23] PRIMARY KEY CLUSTERED ([idnew_mpesa])
);
GO
IF OBJECT_ID(N'dbo.paidtoday', N'U') IS NULL
CREATE TABLE dbo.[paidtoday] (
    [idpaidtoday] int IDENTITY(1,1) NOT NULL,
    [date] date NOT NULL,
    [amount] decimal(15,2) NOT NULL,
    [payment_id] varchar(45) NOT NULL,
    [username] varchar(45) NOT NULL,
    [entrydate] date NULL,
    [paidmode] varchar(55) NULL,
    [customer] varchar(50) NULL,
    [paidmonth] varchar(50) NULL,
    [transactionno] varchar(100) NULL,
    CONSTRAINT [primary24] PRIMARY KEY CLUSTERED ([idpaidtoday])
);
GO
IF OBJECT_ID(N'dbo.payment_mode', N'U') IS NULL
CREATE TABLE dbo.[payment_mode] (
    [payment_id] varchar(45) NOT NULL,
    [payment_mode] varchar(45) NOT NULL,
    [note] varchar(255) NULL,
    CONSTRAINT [primary25] PRIMARY KEY CLUSTERED ([payment_id])
);
GO
IF OBJECT_ID(N'dbo.PendingBalances_new', N'U') IS NULL
CREATE TABLE dbo.[PendingBalances_new] (
    [idbalance] varchar(50) NULL,
    [Name] varchar(100) NULL,
    [Tel] varchar(50) NULL,
    [Charges] varchar(50) NULL,
    [EstateId] int NULL,
    [Jan] money NULL,
    [Feb] money NULL,
    [March] money NULL,
    [April] money NULL,
    [May] money NULL,
    [June] money NULL,
    [July] money NULL,
    [Aug] money NULL,
    [Sep] money NULL,
    [Oct] money NULL,
    [Nov] money NULL,
    [Dec] money NULL,
    [Balance] money NULL,
    [B.Forward] money NULL,
    [CurrentBal] money NULL
);
GO
IF OBJECT_ID(N'dbo.pnl', N'U') IS NULL
CREATE TABLE dbo.[pnl] (
    [id] int NULL,
    [name] varchar(50) NULL,
    [amount] decimal(12,2) NULL,
    [no] int NULL
);
GO
IF OBJECT_ID(N'dbo.processed_mpesa', N'U') IS NULL
CREATE TABLE dbo.[processed_mpesa] (
    [idprocessed_mpesa] int IDENTITY(1,1) NOT NULL,
    [transaction_number] varchar(45) NOT NULL,
    [date] varchar(20) NOT NULL,
    [time] time(7) NOT NULL,
    [amount] decimal(15,2) NOT NULL,
    [cust_name] varchar(45) NOT NULL,
    [mobile_number] varchar(10) NOT NULL,
    [entrydate] date NOT NULL,
    [username] varchar(45) NOT NULL,
    [month] varchar(45) NOT NULL,
    [state] int NOT NULL CONSTRAINT [DF__processed__state__40F9A68C] DEFAULT ((0)),
    CONSTRAINT [primary26] PRIMARY KEY CLUSTERED ([idprocessed_mpesa])
);
GO
IF OBJECT_ID(N'dbo.quarterlybalances', N'U') IS NULL
CREATE TABLE dbo.[quarterlybalances] (
    [id] int IDENTITY(1,1) NOT NULL,
    [year] int NULL,
    [account] varchar(55) NULL,
    [firstquarter] varchar(55) NULL,
    [firstquarterpay] decimal(10,2) NULL,
    [firstquarterpaydate] date NULL,
    [firsttrnno] varchar(55) NULL,
    [secondquarter] varchar(55) NULL,
    [secondquarterpay] decimal(10,2) NULL,
    [secondquarterpaydate] date NULL,
    [secondtrnno] varchar(55) NULL,
    [thirdquarter] varchar(55) NULL,
    [thirdquarterpay] decimal(10,2) NULL,
    [thirdquarterpaydate] date NULL,
    [thirdtrnno] varchar(55) NULL,
    [fourthquarter] varchar(55) NULL,
    [fourthquarterpay] decimal(10,2) NULL,
    [fourthquarterpaydate] date NULL,
    [fourthquartertrn] varchar(55) NULL,
    [billamt] decimal(15,2) NULL,
    [estateid] int NULL,
    [charges] decimal(10,2) NULL,
    [openingbal] decimal(15,2) NULL CONSTRAINT [DF__quarterly__openi__42E1EEFE] DEFAULT ((0.00)),
    [bf] decimal(10,2) NULL CONSTRAINT [DF__quarterlybal__bf__43D61337] DEFAULT ((0.00)),
    CONSTRAINT [primary27] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.QueuedMessage', N'U') IS NULL
CREATE TABLE dbo.[QueuedMessage] (
    [Id] int IDENTITY(1,1) NOT NULL,
    [Tel] varchar(50) NULL,
    [Message] varchar(550) NULL,
    [Status] varchar(50) NULL,
    [QueuedDate] varchar(50) NULL,
    CONSTRAINT [PK_QueuedMessage_Id] PRIMARY KEY CLUSTERED ([Id])
);
GO
IF OBJECT_ID(N'dbo.semiannualbalances', N'U') IS NULL
CREATE TABLE dbo.[semiannualbalances] (
    [id] int IDENTITY(1,1) NOT NULL,
    [year] int NULL,
    [account] varchar(55) NULL,
    [firsthalf] varchar(55) NULL,
    [firsthalfpaydate] date NULL,
    [firsthalfpay] decimal(10,2) NULL,
    [firsthalftrn] varchar(55) NULL,
    [secondhalf] varchar(55) NULL,
    [secondhalfpaydate] date NULL,
    [secondhalfpay] decimal(10,2) NULL,
    [secondhalftrn] varchar(55) NULL,
    [billamt] decimal(15,2) NULL,
    [estateid] int NULL,
    [charges] decimal(10,2) NULL,
    [openingbal] decimal(15,2) NOT NULL CONSTRAINT [DF__semiannua__openi__45BE5BA9] DEFAULT ((0.00)),
    [bf] decimal(10,2) NOT NULL CONSTRAINT [DF__semiannualba__bf__46B27FE2] DEFAULT ((0.00)),
    CONSTRAINT [primary28] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.service', N'U') IS NULL
CREATE TABLE dbo.[service] (
    [idservice] int IDENTITY(1,1) NOT NULL,
    [service] varchar(255) NOT NULL,
    [charges] decimal(15,2) NOT NULL,
    CONSTRAINT [primary29] PRIMARY KEY CLUSTERED ([idservice])
);
GO
IF OBJECT_ID(N'dbo.system_code', N'U') IS NULL
CREATE TABLE dbo.[system_code] (
    [idsystem_code] int NOT NULL,
    [customer_acc] bigint NOT NULL CONSTRAINT [DF__system_co__custo__498EEC8D] DEFAULT ((1)),
    [payment_code] bigint NOT NULL CONSTRAINT [DF__system_co__payme__4A8310C6] DEFAULT ((1)),
    [supplier_acc] bigint NOT NULL CONSTRAINT [DF__system_co__suppl__4B7734FF] DEFAULT ((1)),
    [expenses_acc] bigint NOT NULL CONSTRAINT [DF__system_co__expen__4C6B5938] DEFAULT ((1)),
    [service_code] bigint NOT NULL CONSTRAINT [DF__system_co__servi__4D5F7D71] DEFAULT ((1)),
    [invoice_no] bigint NOT NULL CONSTRAINT [DF__system_co__invoi__4E53A1AA] DEFAULT ((1)),
    [delivery_no] bigint NOT NULL CONSTRAINT [DF__system_co__deliv__4F47C5E3] DEFAULT ((1)),
    [estate_code] bigint NOT NULL CONSTRAINT [DF__system_co__estat__503BEA1C] DEFAULT ((1)),
    CONSTRAINT [primary30] PRIMARY KEY CLUSTERED ([idsystem_code])
);
GO
IF OBJECT_ID(N'dbo.tbllicense', N'U') IS NULL
CREATE TABLE dbo.[tbllicense] (
    [id] int IDENTITY(1,1) NOT NULL,
    [licensedate] varchar(100) NULL,
    [hasexpired] bit NOT NULL CONSTRAINT [DF__tbllicens__hasex__5224328E] DEFAULT ((0)),
    [note] varchar(100) NULL,
    CONSTRAINT [primary31] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.tblMpesaApi', N'U') IS NULL
CREATE TABLE dbo.[tblMpesaApi] (
    [Id] int IDENTITY(1,1) NOT NULL,
    [TrxNo] varchar(50) NULL,
    [Name] varchar(250) NULL,
    [Amount] money NULL,
    [TrxDate] date NULL,
    [TrxTime] varchar(50) NULL,
    [ShortCode] varchar(50) NULL,
    CONSTRAINT [PK_tblMpesaApi_Id] PRIMARY KEY CLUSTERED ([Id])
);
GO
IF OBJECT_ID(N'dbo.tblMpesaApiAuth', N'U') IS NULL
CREATE TABLE dbo.[tblMpesaApiAuth] (
    [Id] int IDENTITY(1,1) NOT NULL,
    [Key] varchar(150) NULL,
    [Secret] varchar(150) NULL,
    [Shortcode] varchar(50) NULL,
    [HoCode] varchar(50) NULL,
    [Initiator] varchar(50) NULL,
    [Security] varchar(max) NULL,
    [Uploaded] int NOT NULL CONSTRAINT [DF__tblMpesaA__Uploa__77F737C0] DEFAULT ((0)),
    [BaseUrl] varchar(100) NOT NULL CONSTRAINT [DF__tblMpesaA__BaseU__4DD6E0C2] DEFAULT ('https://Kijani.bitasolutionspos.com'),
    CONSTRAINT [PK_tblMpesaApiAuth_Id] PRIMARY KEY CLUSTERED ([Id])
);
GO
IF OBJECT_ID(N'dbo.tblMpesatoken', N'U') IS NULL
CREATE TABLE dbo.[tblMpesatoken] (
    [Id] int IDENTITY(1,1) NOT NULL,
    [Token] varchar(100) NULL,
    [Created] datetime NULL,
    [ExpireTime] datetime NULL,
    CONSTRAINT [PK_tblMpesatoken_Id] PRIMARY KEY CLUSTERED ([Id])
);
GO
IF OBJECT_ID(N'dbo.tblmpesatrxcost', N'U') IS NULL
CREATE TABLE dbo.[tblmpesatrxcost] (
    [Id] int IDENTITY(1,1) NOT NULL,
    [EntryDate] date NULL,
    [ChargesDate] date NULL,
    [Charges] money NULL,
    [EntryBy] varchar(60) NULL,
    [MpesaAmt] money NULL,
    CONSTRAINT [PK_tblmpesatrxcost_Id] PRIMARY KEY CLUSTERED ([Id])
);
GO
IF OBJECT_ID(N'dbo.tblpaymentperiod', N'U') IS NULL
CREATE TABLE dbo.[tblpaymentperiod] (
    [id] int IDENTITY(1,1) NOT NULL,
    [description] varchar(100) NOT NULL,
    [months] smallint NULL,
    CONSTRAINT [primary32] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.tblReceipt', N'U') IS NULL
CREATE TABLE dbo.[tblReceipt] (
    [Id] int IDENTITY(1,1) NOT NULL,
    [Telno] varchar(15) NULL,
    [Message] varchar(160) NULL,
    [IsSent] bit NOT NULL CONSTRAINT [DF__tblReceip__IsSen__0E391C95] DEFAULT ((0)),
    [Account] varchar(50) NULL,
    CONSTRAINT [PK_tblReceipt_Id] PRIMARY KEY CLUSTERED ([Id])
);
GO
IF OBJECT_ID(N'dbo.tblRemote', N'U') IS NULL
CREATE TABLE dbo.[tblRemote] (
    [ID] int IDENTITY(1,1) NOT NULL,
    [Db] varchar(50) NULL,
    [ServerIp] varchar(20) NULL,
    [ServerPort] varchar(5) NULL,
    [IsActive] bit NOT NULL CONSTRAINT [DF__tblRemote__IsAct__4B399FE2] DEFAULT ((0)),
    [UploadOptions] int NOT NULL CONSTRAINT [DF__tblRemote__Uploa__0531374D] DEFAULT ((0)),
    [Url] varchar(50) NULL,
    [EnableKcbPaybill] bit NOT NULL CONSTRAINT [DF__tblRemote__Enabl__59DCC4F4] DEFAULT ((0)),
    [EnableMpesaApi] bit NOT NULL CONSTRAINT [DF__tblRemote__Enabl__77031387] DEFAULT ((0)),
    [LocationId] int NOT NULL CONSTRAINT [DF__tblRemote__Locat__0DB16EB5] DEFAULT ((0)),
    [BoColor] varchar(20) NULL,
    [EnableRemotePurchase] bit NOT NULL CONSTRAINT [DF__tblRemote__Enabl__0EA592EE] DEFAULT ((0)),
    [PwdMode] int NOT NULL CONSTRAINT [DF__tblRemote__PwdMo__0F99B727] DEFAULT ((0)),
    [SyncItems] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncI__706102F0] DEFAULT ((0)),
    [SyncItemStocks] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncI__71552729] DEFAULT ((0)),
    [SyncSuppliers] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncS__72494B62] DEFAULT ((0)),
    [SyncCustomers] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncC__733D6F9B] DEFAULT ((0)),
    [SyncLoyaltyPoints] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncL__743193D4] DEFAULT ((0)),
    [SyncUsers] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncU__7525B80D] DEFAULT ((0)),
    [SyncBanks] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncB__7619DC46] DEFAULT ((0)),
    [SyncExpensesTypes] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncE__770E007F] DEFAULT ((0)),
    [SyncExpenses] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncE__780224B8] DEFAULT ((0)),
    [SyncCashierZreport] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncC__78F648F1] DEFAULT ((0)),
    [SyncLpo] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncL__027FB32B] DEFAULT ((0)),
    [SyncBranchOrders] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncB__7E450DF3] DEFAULT ((0)),
    [SyncBranchTransfers] bit NOT NULL CONSTRAINT [DF__tblRemote__SyncB__7F39322C] DEFAULT ((0)),
    CONSTRAINT [PK_tblRemote_ID] PRIMARY KEY CLUSTERED ([ID])
);
GO
IF OBJECT_ID(N'dbo.tblsms', N'U') IS NULL
CREATE TABLE dbo.[tblsms] (
    [id] int IDENTITY(1,1) NOT NULL,
    [templatetype] varchar(100) NULL,
    [messagetitle] varchar(55) NULL,
    [template] varchar(160) NULL,
    [memberidentifiers] varchar(55) NULL,
    [balanceidentifiers] varchar(55) NULL,
    [nameidentifiers] varchar(55) NULL,
    [telidentifiers] varchar(55) NULL,
    [monthidentifiers] varchar(55) NOT NULL CONSTRAINT [DF__tblsms__monthide__0B5CAFEA] DEFAULT (''),
    [paididentifiers] varchar(55) NOT NULL CONSTRAINT [DF__tblsms__paididen__0697FACD] DEFAULT (''),
    CONSTRAINT [primary33] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.tblsmssettings', N'U') IS NULL
CREATE TABLE dbo.[tblsmssettings] (
    [id] int IDENTITY(1,1) NOT NULL,
    [comno] varchar(55) NULL,
    [baud] int NULL,
    [gsmtimeout] int NULL,
    [apiaddress] varchar(100) NULL,
    [apikey] varchar(100) NULL,
    [senderid] varchar(100) NULL,
    [partnerid] varchar(100) NULL,
    [mode] int NULL,
    [pin] int NULL,
    [whatsapp] varchar(13) NULL,
    CONSTRAINT [primary34] PRIMARY KEY CLUSTERED ([id])
);
GO
IF OBJECT_ID(N'dbo.tblWhatsAppSending', N'U') IS NULL
CREATE TABLE dbo.[tblWhatsAppSending] (
    [Id] int IDENTITY(1,1) NOT NULL,
    [CustomerId] varchar(50) NULL,
    [Tel] varchar(50) NULL,
    [IsSent] bit NOT NULL CONSTRAINT [DF__tblWhatsA__IsSen__625A9A57] DEFAULT ((0)),
    [SendingDate] date NULL,
    [Bal] money NOT NULL CONSTRAINT [DF__tblWhatsApp__Bal__73852659] DEFAULT ((0)),
    [Msg] varchar(250) NULL,
    CONSTRAINT [PK_tblWhatsAppSending_Id] PRIMARY KEY CLUSTERED ([Id])
);
GO
IF OBJECT_ID(N'dbo.user', N'U') IS NULL
CREATE TABLE dbo.[user] (
    [iduser] int IDENTITY(1,1) NOT NULL,
    [username] varchar(45) NOT NULL,
    [role] varchar(45) NOT NULL,
    [password] varchar(100) NOT NULL,
    [status] varchar(45) NOT NULL,
    CONSTRAINT [primary35] PRIMARY KEY CLUSTERED ([iduser])
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.accounts') AND name=N'account_number_unique')
CREATE UNIQUE NONCLUSTERED INDEX [account_number_unique] ON dbo.[accounts] ([account_number]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.accounts') AND name=N'name_unique')
CREATE UNIQUE NONCLUSTERED INDEX [name_unique] ON dbo.[accounts] ([name]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.company_details') AND name=N'name_unique1')
CREATE UNIQUE NONCLUSTERED INDEX [name_unique1] ON dbo.[company_details] ([name]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.customer') AND name=N'account_unique')
CREATE UNIQUE NONCLUSTERED INDEX [account_unique] ON dbo.[customer] ([account]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.customer') AND name=N'contact1_unique')
CREATE UNIQUE NONCLUSTERED INDEX [contact1_unique] ON dbo.[customer] ([contact1]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.delivery_summary') AND name=N'delivery_no_unique')
CREATE UNIQUE NONCLUSTERED INDEX [delivery_no_unique] ON dbo.[delivery_summary] ([delivery_no]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.estate') AND name=N'estate_no_unique')
CREATE UNIQUE NONCLUSTERED INDEX [estate_no_unique] ON dbo.[estate] ([estate_no]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.estate') AND name=N'estate_unique')
CREATE UNIQUE NONCLUSTERED INDEX [estate_unique] ON dbo.[estate] ([estate]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.invoice_summary') AND name=N'invoice_summary_unique')
CREATE UNIQUE NONCLUSTERED INDEX [invoice_summary_unique] ON dbo.[invoice_summary] ([invoice_no]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.mpesa_details') AND name=N'UQ__mpesa_de__8D977EB24F6757A8')
ALTER TABLE dbo.[mpesa_details] ADD CONSTRAINT [UQ__mpesa_de__8D977EB24F6757A8] UNIQUE NONCLUSTERED ([transaction_number]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.payment_mode') AND name=N'payment_mode_unique')
CREATE UNIQUE NONCLUSTERED INDEX [payment_mode_unique] ON dbo.[payment_mode] ([payment_mode]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.processed_mpesa') AND name=N'transaction_number_unique')
CREATE UNIQUE NONCLUSTERED INDEX [transaction_number_unique] ON dbo.[processed_mpesa] ([transaction_number]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.user') AND name=N'username_unique')
CREATE UNIQUE NONCLUSTERED INDEX [username_unique] ON dbo.[user] ([username]);
GO
IF OBJECT_ID(N'dbo.paidinvoices') IS NULL
EXEC(N'CREATE
VIEW [dbo].[paidinvoices]
AS
SELECT
  cust_account,
  name,
 invoice_no,
  amount,
  monthyear,
  dn_no
FROM invoice_summary  s
  JOIN customer c
    ON s.cust_account=c.account
WHERE s.paid = 1;');
GO
IF OBJECT_ID(N'dbo.paidpettycash') IS NULL
EXEC(N'CREATE
VIEW [dbo].[paidpettycash]
AS
SELECT
  cc.account AS account,
  c.name AS name,
  cc.contact1 AS contact1,
  cc.contact2 AS contact2,
  cc.monthyear AS monthyear,
  cc.amount AS amount
FROM (cash_cust cc
  JOIN customer c
    ON ((cc.account = c.account)))
WHERE (cc.paid = 1);');
GO
IF OBJECT_ID(N'dbo.payment_history') IS NULL
EXEC(N'CREATE
VIEW [dbo].[payment_history]
AS
SELECT
  cc.account AS account,
  c.name AS name,
  cc.contact1 AS contact1,
  cc.contact2 AS contact2,
  cc.monthyear AS monthyear,
  cc.amount AS amount,
  cc.date AS date
FROM (cash_cust cc
  JOIN customer c
    ON ((cc.account = c.account)));');
GO
IF OBJECT_ID(N'dbo.sp_CustomerGetQuarterBalance') IS NULL
EXEC(N'CREATE PROCEDURE [dbo].[sp_CustomerGetQuarterBalance] (@_account VARCHAR(55), @_year INT)
AS
BEGIN
  DECLARE @firstPay DECIMAL(10, 2)
         ,@secondPay DECIMAL(10, 2)
         ,@payable DECIMAL(10, 2)
         ,@TotalAmount DECIMAL(10, 2)
         ,@bforward DECIMAL(10, 2)
         ,@thirdPay DECIMAL(10, 2)
         ,@fourthPay DECIMAL(10, 2)
         ,@Expected DECIMAL(10, 2);

  SELECT
    @payable =
    Charges * 3
  FROM customer
  WHERE Account = @_account;
  SELECT
    @Expected =
    Charges * 12
  FROM customer
  WHERE Account = @_account;
  SELECT
    @firstPay =
    FirstQuarterPay
  FROM quarterlybalances
  WHERE Account = @_account
  AND [Year] = @_year;

  SELECT
    @secondPay =
    SecondQuarterPay
  FROM quarterlybalances
  WHERE Account = @_account
  AND [Year] = @_year;

  SELECT
    @thirdPay =
    ThirdQuarterPay
  FROM quarterlybalances
  WHERE Account = @_account
  AND [Year] = @_year;

  SELECT
    @fourthPay =
    FourthQuarterPay
  FROM quarterlybalances
  WHERE Account = @_account
  AND [Year] = @_year;

  IF (@firstPay = 0)
    SELECT
      @payable;


  IF (@firstPay > 0
    AND @secondPay = 0)
    SELECT
      @payable

  IF (@firstPay > 0
    AND @secondPay > 0
    AND @thirdPay = 0)
    SELECT
      @payable

  IF (@firstPay > 0
    AND @secondPay > 0
    AND @thirdPay > 0
    AND @fourthPay = 0)
  BEGIN
    SELECT
      @TotalAmount =
      @firstPay + @secondPay + @thirdPay;
    SELECT
      @bforward
      bf
    FROM quarterlybalances
    WHERE Account = @_account;
  END

  IF (@TotalAmount = (@bforward + @Expected))
  BEGIN
    SELECT
      0;
  END
  ELSE
  IF (@TotalAmount < (@bforward + @Expected))
  BEGIN
    SELECT
      (@bforward + @Expected) - @TotalAmount;
  END
  ELSE
    SELECT
      @payable;
END');
GO
IF OBJECT_ID(N'dbo.sp_CustomerGetSemiBalance') IS NULL
EXEC(N'CREATE PROCEDURE [dbo].[sp_CustomerGetSemiBalance] (@_account VARCHAR(50), @_year INT)
AS
BEGIN
  DECLARE @firstPay DECIMAL(10, 2)
         ,@secondPay DECIMAL(10, 2)
         ,@payable DECIMAL(10, 2)
         ,@TotalAmount DECIMAL(10, 2)
         ,@bforward DECIMAL(10, 2)
         ,@thirdPay DECIMAL(10, 2)
         ,@fourthPay DECIMAL(10, 2)
         ,@Expected DECIMAL(10, 2);
  SELECT
    @payable =
    Charges * 6
  FROM customer
  WHERE Account = @_account;
  SELECT
    @Expected =
    Charges * 12
  FROM customer
  WHERE Account = @_account;
  SELECT
    @firstPay =
    FirstHalfPay
  FROM semiannualbalances
  WHERE account = @_account
  AND [YEAR] = @_year;

  SELECT
    @secondPay =
    SecondHalfPay
  FROM semiannualbalances
  WHERE account = @_account
  AND [YEAR] = @_year;

  IF (@firstPay = 0)
    SELECT
      @payable;

  IF (@firstPay > 0
    AND @secondPay = 0)
  BEGIN
    SELECT
      @TotalAmount =
      @firstPay;
    SELECT
      @bforward
      bf
    FROM quarterlybalances
    WHERE Account = @_account;
  END
  IF (@TotalAmount = (@bforward + @Expected))
  BEGIN
    SELECT
      0;
  END
  ELSE
  IF (@TotalAmount < (@bforward + @Expected))
  BEGIN
    SELECT
      (@bforward + @Expected) - @TotalAmount;
  END

  ELSE
    SELECT
      @payable;
END');
GO
IF OBJECT_ID(N'dbo.sp_FlagQuarterlyPay') IS NULL
EXEC(N'CREATE PROCEDURE [dbo].[sp_FlagQuarterlyPay] (@_year INT, @_account VARCHAR(50), @amount DECIMAL(10, 2), @trn VARCHAR(50), @payDate DATE)
AS
BEGIN
  DECLARE @firstPay DECIMAL(10, 2)
         ,@secondPay DECIMAL(10, 2)
         ,@thirdPay DECIMAL(10, 2)
         ,@fourthPay DECIMAL(10, 2);

  SELECT
    @firstPay =
    FirstQuarterPay
  FROM quarterlybalances
  WHERE account = @_account
  AND [YEAR] = @_year;

  SELECT
    @secondPay =
    SecondQuarterPay
  FROM quarterlybalances
  WHERE account = @_account
  AND [YEAR] = @_year;

  SELECT
    @thirdPay =
    ThirdQuarterPay
  FROM quarterlybalances
  WHERE account = @_account
  AND [YEAR] = @_year;

  SELECT
    @fourthPay =
    FourthQuarterPay
  FROM quarterlybalances
  WHERE account = @_account
  AND [YEAR] = @_year;

  IF (@firstPay = 0)
    UPDATE quarterlybalances
    SET FirstQuarterPay = @amount
       ,FirstQuarterPayDate = @payDate
       ,FirstTrnNo = @trn
       ,OpeningBal = OpeningBal - @amount
    WHERE account = @_account
    AND [YEAR] = @_year;

  IF (@firstPay > 0
    AND @secondPay = 0)
    UPDATE quarterlybalances
    SET SecondQuarterPay = @amount
       ,SecondQuarterPayDate = @payDate
       ,SecondTrnNo = @trn
       ,OpeningBal = OpeningBal - @amount
    WHERE account = @_account
    AND [YEAR] = @_year;

  IF (@firstPay > 0
    AND @secondPay > 0
    AND @thirdPay = 0)
    UPDATE quarterlybalances
    SET ThirdQuarterPay = @amount
       ,ThirdQuarterPayDate = @payDate
       ,ThirdTrnNo = @trn
    WHERE account = @_account
    AND [YEAR] = @_year;

  IF (@firstPay > 0
    AND @secondPay > 0
    AND @thirdPay > 0
    AND @fourthPay = 0)
    UPDATE quarterlybalances
    SET FourthQuarterPay = @amount
       ,FourthQuarterPayDate = @payDate
       ,FourthQuarterTrn = @trn
       ,OpeningBal = OpeningBal - @amount
    WHERE account = @_account
    AND [YEAR] = @_year;
END');
GO
IF OBJECT_ID(N'dbo.sp_FlagSemiPay') IS NULL
EXEC(N'CREATE PROCEDURE [dbo].[sp_FlagSemiPay] (@_year INT, @_account VARCHAR(50), @amount DECIMAL(10, 2), @trn VARCHAR(50), @payDate DATE)
AS
BEGIN
  DECLARE @firstPay DECIMAL(10, 2)
         ,@secondPay DECIMAL(10, 2);

  SELECT
    @firstPay =
    firsthalfpay
  FROM semiannualbalances
  WHERE account = @_account
  AND [YEAR] = @_year;

  SELECT
    @secondPay =
    secondhalfpay
  FROM semiannualbalances
  WHERE account = @_account
  AND [YEAR] = @_year;


  IF (@firstPay = 0)
    UPDATE semiannualbalances
    SET firsthalf = @amount
       ,firsthalfpaydate = @payDate
       ,firsthalftrn = @trn
       ,OpeningBal = OpeningBal - @amount
    WHERE account = @_account
    AND [YEAR] = @_year;

  IF (@firstPay > 0
    AND @secondPay = 0)
    UPDATE semiannualbalances
    SET secondhalfpay = @amount
       ,secondhalfpaydate = @payDate
       ,secondhalftrn = @trn
       ,OpeningBal = OpeningBal - @amount
    WHERE account = @_account
    AND [YEAR] = @_year;

END');
GO
IF OBJECT_ID(N'dbo.sp_PnL') IS NULL
EXEC(N'CREATE  PROCEDURE [dbo].[sp_PnL](@dateFrom date, @dateTo date)
  AS
BEGIN

  DECLARE @income decimal(12, 2),
          @expense decimal(12, 2);
  TRUNCATE TABLE pnl;

  INSERT INTO pnl (name
  , amount
  , no)
    (SELECT
        ''Income'',
        COALESCE(SUM(Debit), 0),
        1
      FROM invoicehistory
      WHERE ActionDate BETWEEN @dateFrom AND @dateTo);

  INSERT INTO pnl (name
  , amount
  , no)
    (SELECT
        ''Expenses'',
        COALESCE(SUM(amount), 0),
        2
      FROM monthly_expense
      WHERE date BETWEEN @dateFrom AND @dateTo);

  SELECT @income=
    amount  
  FROM pnl
  WHERE no = 1;

  SELECT @expense
    amount  
  FROM pnl
  WHERE no = 2;

  INSERT INTO pnl (name
  , amount
  , no)
    (SELECT
        ''Profit'',
        COALESCE(SUM(@income -@expense), 0),
        3);

  SELECT
    name,
    COALESCE(amount, 0) AS amount
  FROM pnl
  ORDER BY no ASC;
END');
GO
IF OBJECT_ID(N'dbo.spCreateBalances') IS NULL
EXEC(N'CREATE   PROCEDURE [dbo].[spCreateBalances](@year int)
as
BEGIN
  INSERT INTO balance (account, code, january, february, march, april, may, june, july, august, september, october, november, december, [year])
    SELECT
      account,
      estate_no,
      ''0'',
      ''0'',
      ''0'',
      ''0'',
      ''0'',
      ''0'',
      ''0'',
      ''0'',
      ''0'',
      ''0'',
      ''0'',
      ''0'',
      @year
    FROM customer;
END');
GO
IF OBJECT_ID(N'dbo.spCreateStatement') IS NULL
EXEC(N'CREATE PROCEDURE [dbo].[spCreateStatement] (@trxDate DATE, @trxNote VARCHAR(45), @Debit DECIMAL(10, 2),
@Credit DECIMAL(10, 2), @Entry VARCHAR(45), @account VARCHAR(100))
AS
BEGIN
  DECLARE @currentBal DECIMAL(10, 2)
         ,@recuring DECIMAL(10, 2);
  DECLARE @cdExits INT;
  SELECT
    @cdExits =
    COUNT(*)
  FROM customerdetailedstatement
  WHERE cust_account = @account;
  SELECT
    @currentBal =
    COALESCE(balance, 0)
  FROM customerdetailedstatement
  WHERE cust_account = @account
  AND ID = (SELECT
      MAX(ID)
    FROM customerdetailedstatement
    WHERE cust_account = @account);
  IF (@Debit > 0)
    SET @recuring = @currentBal - @Debit;
  IF (@Credit > 0)
    SET @recuring = @currentBal + @Credit;

  IF (@cdExits <= 0)
  BEGIN
    INSERT INTO customerdetailedstatement (date, note, debit, credit, balance, entryby)
      VALUES (GETDATE(), ''Opening'', 0, 0, 0, @Entry);
  END
  ELSE
    INSERT INTO customerdetailedstatement (date, note, debit, credit, balance, entryby)
      VALUES (@trxDate, @trxNote, @Debit, @Credit, @recuring, @Entry)

END');
GO
IF OBJECT_ID(N'dbo.spCustomerCreateByPaymentPeriod') IS NULL
EXEC(N'CREATE PROCEDURE [dbo].[spCustomerCreateByPaymentPeriod](@XId int, @code varchar(50))
AS
BEGIN
  DECLARE @Period int;
  SELECT @Period=
    [Months]
  FROM tblpaymentperiod
  WHERE ID = @XId;
  SELECT
    account,
    name,
    contact1,
    contact2,
    charges,
    estate_no AS code
  FROM customer
  WHERE estate_no = @code
  AND status = ''Active''
  AND category = ''Cash''
  AND paymentPeriod = @XId;
END');
GO
IF OBJECT_ID(N'dbo.spCustomerFilterByPaymentPeriod') IS NULL
EXEC(N'CREATE  PROCEDURE [dbo].[spCustomerFilterByPaymentPeriod](@XId int)
  AS
BEGIN
  DECLARE @Period int;
  SELECT @Period
    [Months] 
  FROM tblpaymentperiod
  WHERE ID = @XId;
 SELECT
    contact1 AS mobileno,
    name,
    ISNULL(previouspaydate,DATEADD(MONTH, -@Period, GETDATE())) AS LastPaid
  FROM customer
  WHERE paymentPeriod = @XId;
END');
GO
IF OBJECT_ID(N'dbo.spCustomersLoadAll') IS NULL
EXEC(N'CREATE PROCEDURE [dbo].[spCustomersLoadAll]
AS
BEGIN
  SELECT
    idcustomer,
    account,
    name,
    contact1,
    contact2,
    status,
    account_date,
    estate,
    Description,
    p.ID,
    category,
    e.estate_no,
    c.estate_no AS eNumber,
    gate_house_no,
    c.estate_no,
    paymentPeriod,
    c.charges,
    previouspaydate
  FROM customer c
    INNER JOIN estate e
      ON c.estate_no = e.estate_no
    LEFT JOIN tblpaymentperiod p
      ON c.paymentPeriod = p.ID;
END');
GO
IF OBJECT_ID(N'dbo.spCustomersLoadFilter') IS NULL
EXEC(N'CREATE  PROCEDURE [dbo].[spCustomersLoadFilter](@value varchar(50))
As
BEGIN
  SELECT
    account,
    name,
    contact1,
    contact2,
    estate,
    Description,
    gate_house_no,
    paymentPeriod,
    c.charges
  FROM customer c
    INNER JOIN estate e
      ON c.estate_no = e.estate_no
    LEFT JOIN tblpaymentperiod p
      ON c.paymentPeriod = p.ID
  WHERE name LIKE CONCAT(''%'', @value, ''%'')
  OR contact1 LIKE CONCAT(''%'', @value, ''%'')
  OR contact2 LIKE CONCAT(''%'', @value, ''%'')
  OR estate LIKE CONCAT(''%'', @value, ''%'')
  OR Description LIKE CONCAT(''%'', @value, ''%'')
  OR gate_house_no LIKE CONCAT(''%'', @value, ''%'')
  OR paymentPeriod LIKE CONCAT(''%'', @value, ''%'');
END');
GO
