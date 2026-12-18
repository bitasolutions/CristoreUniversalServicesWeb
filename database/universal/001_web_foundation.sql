-- Approved additive web schema for universal. No legacy dbo records are imported or modified.
-- Opening balances remain synthetic fixtures until reconciliation rules are approved.
IF SCHEMA_ID(N'app') IS NULL EXEC(N'CREATE SCHEMA app AUTHORIZATION dbo');
GO
CREATE TABLE app.Users (
 Id bigint IDENTITY PRIMARY KEY, Username nvarchar(100) NOT NULL UNIQUE,
 PasswordHash nvarchar(1000) NOT NULL, Enabled bit NOT NULL DEFAULT 1,
 FailedAttempts int NOT NULL DEFAULT 0, LockedUntilUtc datetime2 NULL,
 SecurityStamp nvarchar(36) NOT NULL
);
CREATE TABLE app.UserPermissions (
 UserId bigint NOT NULL REFERENCES app.Users(Id), Permission nvarchar(100) NOT NULL,
 CONSTRAINT PK_UserPermissions PRIMARY KEY(UserId,Permission),
 CONSTRAINT CK_Permission CHECK (Permission IN (N'estates.read',N'estates.write',N'customers.read',N'customers.write',N'opening-balances.read',N'users.manage'))
);
CREATE TABLE app.Estates (
 Id bigint IDENTITY PRIMARY KEY, Code nvarchar(30) NOT NULL UNIQUE,
 Name nvarchar(150) NOT NULL, DefaultCharge decimal(18,2) NOT NULL CHECK(DefaultCharge>0)
);
CREATE TABLE app.Customers (
 Id bigint IDENTITY PRIMARY KEY,
 AccountNumber AS (N'WEB-' + CONVERT(nvarchar(20),Id)) PERSISTED,
 EstateId bigint NOT NULL REFERENCES app.Estates(Id), Name nvarchar(150) NOT NULL,
 Contact nvarchar(100) NOT NULL, BillingStartDate date NOT NULL,
 CONSTRAINT UQ_Customers_Account UNIQUE(AccountNumber)
);
CREATE INDEX IX_Customers_Estate ON app.Customers(EstateId);
CREATE TABLE app.OpeningBalances (
 CustomerId bigint NOT NULL PRIMARY KEY REFERENCES app.Customers(Id),
 Amount decimal(18,2) NOT NULL, BusinessDate date NOT NULL,
 Currency nchar(3) NOT NULL, Reason nvarchar(500) NOT NULL,
 Provenance nvarchar(100) NOT NULL CHECK(Provenance=N'Synthetic test fixture'),
 ActorId bigint NOT NULL REFERENCES app.Users(Id), RecordedUtc datetime2 NOT NULL,
 CorrelationId nvarchar(100) NOT NULL
);
CREATE TABLE app.AuditEvents (
 Id bigint IDENTITY PRIMARY KEY, ActorId bigint NOT NULL REFERENCES app.Users(Id),
 Action nvarchar(100) NOT NULL, EntityType nvarchar(100) NOT NULL, EntityId bigint NOT NULL,
 Details nvarchar(max) NOT NULL, RecordedUtc datetime2 NOT NULL, CorrelationId nvarchar(100) NOT NULL
);
CREATE INDEX IX_AuditEvents_Entity ON app.AuditEvents(EntityType,EntityId,Id);
CREATE ROLE app_runtime;
GRANT SELECT ON SCHEMA::app TO app_runtime;
GRANT INSERT ON app.Estates TO app_runtime;
GRANT INSERT ON app.Customers TO app_runtime;
GRANT INSERT ON app.OpeningBalances TO app_runtime;
GRANT INSERT ON app.AuditEvents TO app_runtime;
GRANT UPDATE (FailedAttempts,LockedUntilUtc) ON app.Users TO app_runtime;
DENY UPDATE, DELETE ON app.OpeningBalances TO app_runtime;
DENY UPDATE, DELETE ON app.AuditEvents TO app_runtime;

