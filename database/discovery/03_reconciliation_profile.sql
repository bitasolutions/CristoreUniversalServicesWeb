SET NOCOUNT ON;
SELECT N'Duplicate customer accounts' Finding,COUNT_BIG(*) Occurrences FROM (SELECT account FROM dbo.customer GROUP BY account HAVING COUNT(*)>1) x
UNION ALL SELECT N'Duplicate estate codes',COUNT_BIG(*) FROM (SELECT estate_no FROM dbo.estate GROUP BY estate_no HAVING COUNT(*)>1) x
UNION ALL SELECT N'Duplicate monthly account/year',COUNT_BIG(*) FROM (SELECT account,[year] FROM dbo.balance GROUP BY account,[year] HAVING COUNT(*)>1) x
UNION ALL SELECT N'Statement rows without customer',COUNT_BIG(*) FROM dbo.customer_statement s WHERE NOT EXISTS(SELECT 1 FROM dbo.customer c WHERE c.account=s.cust_acc)
UNION ALL SELECT N'Monthly balance rows without customer',COUNT_BIG(*) FROM dbo.balance b WHERE NOT EXISTS(SELECT 1 FROM dbo.customer c WHERE c.account=b.account)
UNION ALL SELECT N'Customers without estate id',COUNT_BIG(*) FROM dbo.customer c WHERE NOT EXISTS(SELECT 1 FROM dbo.estate e WHERE e.id=c.estateid)
UNION ALL SELECT N'Duplicate nonblank M-Pesa transaction ids',COUNT_BIG(*) FROM (SELECT transaction_number FROM dbo.mpesa_details WHERE NULLIF(LTRIM(RTRIM(transaction_number)),'') IS NOT NULL GROUP BY transaction_number HAVING COUNT(*)>1) x;
