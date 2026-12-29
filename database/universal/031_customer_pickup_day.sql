-- Tenant addition (29 December 2026): optional garbage pickup day per customer, Monday to Saturday (NULL = not set).
-- SQL Server 2014. Additive and replay-safe; dbo.customer UPDATE is already granted to app_runtime (005).
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
IF OBJECT_ID(N'dbo.customer', N'U') IS NOT NULL AND COL_LENGTH(N'dbo.customer', N'PickupDay') IS NULL
    ALTER TABLE dbo.customer ADD PickupDay varchar(9) NULL
        CONSTRAINT CK_customer_PickupDay CHECK (PickupDay IN ('Monday','Tuesday','Wednesday','Thursday','Friday','Saturday'));
GO
