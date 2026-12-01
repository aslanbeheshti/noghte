IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261003143958_InitialCreate'
)
BEGIN
    CREATE TABLE [AppSettings] (
        [Key] nvarchar(100) NOT NULL,
        [Value] nvarchar(max) NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        [UpdatedBy] nvarchar(100) NOT NULL,
        CONSTRAINT [PK_AppSettings] PRIMARY KEY ([Key])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261003143958_InitialCreate'
)
BEGIN
    CREATE TABLE [AppUsers] (
        [Id] int NOT NULL IDENTITY,
        [Username] nvarchar(100) NOT NULL,
        [DisplayName] nvarchar(200) NOT NULL,
        [PasswordHash] nvarchar(200) NOT NULL,
        [Role] nvarchar(20) NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_AppUsers] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261003143958_InitialCreate'
)
BEGIN
    CREATE TABLE [PriceSnapshots] (
        [Id] int NOT NULL IDENTITY,
        [PriceDate] date NOT NULL,
        [PeriodId] int NULL,
        [PeriodTitle] nvarchar(200) NOT NULL,
        [FacilityId] int NULL,
        [FacilityTitle] nvarchar(200) NOT NULL,
        [MultiVariantRule] nvarchar(10) NOT NULL,
        [Source] nvarchar(20) NOT NULL,
        [CreatedBy] nvarchar(100) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_PriceSnapshots] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261003143958_InitialCreate'
)
BEGIN
    CREATE TABLE [UserSessions] (
        [Id] int NOT NULL IDENTITY,
        [AppUserId] int NOT NULL,
        [Token] nvarchar(200) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [ExpiresAt] datetime2 NOT NULL,
        [IsRevoked] bit NOT NULL,
        CONSTRAINT [PK_UserSessions] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_UserSessions_AppUsers_AppUserId] FOREIGN KEY ([AppUserId]) REFERENCES [AppUsers] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261003143958_InitialCreate'
)
BEGIN
    CREATE TABLE [PriceSnapshotItems] (
        [Id] int NOT NULL IDENTITY,
        [PriceSnapshotId] int NOT NULL,
        [PfaId] int NOT NULL,
        [ProductId] int NOT NULL,
        [Code] nvarchar(100) NOT NULL,
        [Title] nvarchar(300) NOT NULL,
        [Kind] nvarchar(10) NOT NULL,
        [Unit] nvarchar(100) NOT NULL,
        [LastPrice] decimal(18,2) NULL,
        [AvgPrice] decimal(18,2) NULL,
        [Waste] decimal(18,2) NOT NULL,
        [Overhead] decimal(18,2) NOT NULL,
        [Labor] decimal(18,2) NOT NULL,
        [IncompleteLast] bit NOT NULL,
        [IncompleteAvg] bit NOT NULL,
        [Warnings] nvarchar(max) NOT NULL,
        [DetailJson] nvarchar(max) NOT NULL,
        CONSTRAINT [PK_PriceSnapshotItems] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_PriceSnapshotItems_PriceSnapshots_PriceSnapshotId] FOREIGN KEY ([PriceSnapshotId]) REFERENCES [PriceSnapshots] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261003143958_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AppUsers_Username] ON [AppUsers] ([Username]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261003143958_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_PriceSnapshotItems_PfaId] ON [PriceSnapshotItems] ([PfaId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261003143958_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_PriceSnapshotItems_PriceSnapshotId_PfaId] ON [PriceSnapshotItems] ([PriceSnapshotId], [PfaId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261003143958_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_PriceSnapshots_PriceDate] ON [PriceSnapshots] ([PriceDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261003143958_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_UserSessions_AppUserId] ON [UserSessions] ([AppUserId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261003143958_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_UserSessions_Token] ON [UserSessions] ([Token]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261003143958_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261003143958_InitialCreate', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004104639_OpeningBalances'
)
BEGIN
    CREATE TABLE [OpeningBalances] (
        [Id] int NOT NULL IDENTITY,
        [PeriodId] int NOT NULL,
        [FacilityId] int NOT NULL,
        [ProductId] int NOT NULL,
        [ProductCode] nvarchar(100) NOT NULL,
        [ProductTitle] nvarchar(300) NOT NULL,
        [Qty] decimal(18,3) NOT NULL,
        [Fee] decimal(18,2) NOT NULL,
        [ImportedBy] nvarchar(100) NOT NULL,
        [ImportedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_OpeningBalances] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004104639_OpeningBalances'
)
BEGIN
    CREATE UNIQUE INDEX [IX_OpeningBalances_PeriodId_FacilityId_ProductId] ON [OpeningBalances] ([PeriodId], [FacilityId], [ProductId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004104639_OpeningBalances'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261004104639_OpeningBalances', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004111759_Invoices'
)
BEGIN
    CREATE TABLE [Branches] (
        [Id] int NOT NULL IDENTITY,
        [Title] nvarchar(200) NOT NULL,
        [ErpFacilityId] int NULL,
        [IsActive] bit NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_Branches] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004111759_Invoices'
)
BEGIN
    CREATE TABLE [Invoices] (
        [Id] int NOT NULL IDENTITY,
        [Number] nvarchar(20) NOT NULL,
        [IssueDate] date NOT NULL,
        [SendDate] date NOT NULL,
        [BranchId] int NOT NULL,
        [BranchTitle] nvarchar(200) NOT NULL,
        [PriceSnapshotId] int NOT NULL,
        [PriceDate] date NOT NULL,
        [Method] nvarchar(10) NOT NULL,
        [Note] nvarchar(1000) NOT NULL,
        [Total] decimal(18,2) NOT NULL,
        [Status] nvarchar(20) NOT NULL,
        [CreatedBy] nvarchar(100) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CancelledBy] nvarchar(100) NULL,
        [CancelledAt] datetime2 NULL,
        [CancelReason] nvarchar(500) NULL,
        CONSTRAINT [PK_Invoices] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Invoices_Branches_BranchId] FOREIGN KEY ([BranchId]) REFERENCES [Branches] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004111759_Invoices'
)
BEGIN
    CREATE TABLE [InvoiceLines] (
        [Id] int NOT NULL IDENTITY,
        [InvoiceId] int NOT NULL,
        [RowNo] int NOT NULL,
        [PfaId] int NOT NULL,
        [Code] nvarchar(100) NOT NULL,
        [Title] nvarchar(300) NOT NULL,
        [Kind] nvarchar(10) NOT NULL,
        [Unit] nvarchar(100) NOT NULL,
        [Qty] decimal(18,3) NOT NULL,
        [UnitPrice] decimal(18,2) NOT NULL,
        [LineTotal] decimal(18,2) NOT NULL,
        [Incomplete] bit NOT NULL,
        [StockAtIssue] decimal(18,3) NULL,
        CONSTRAINT [PK_InvoiceLines] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_InvoiceLines_Invoices_InvoiceId] FOREIGN KEY ([InvoiceId]) REFERENCES [Invoices] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004111759_Invoices'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_Branches_ErpFacilityId] ON [Branches] ([ErpFacilityId]) WHERE [ErpFacilityId] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004111759_Invoices'
)
BEGIN
    CREATE INDEX [IX_InvoiceLines_InvoiceId] ON [InvoiceLines] ([InvoiceId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004111759_Invoices'
)
BEGIN
    CREATE INDEX [IX_Invoices_BranchId] ON [Invoices] ([BranchId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004111759_Invoices'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Invoices_Number] ON [Invoices] ([Number]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004111759_Invoices'
)
BEGIN
    CREATE INDEX [IX_Invoices_SendDate] ON [Invoices] ([SendDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004111759_Invoices'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261004111759_Invoices', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004121806_AppPriceSources'
)
BEGIN
    DELETE FROM [OpeningBalances];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004121806_AppPriceSources'
)
BEGIN
    DROP INDEX [IX_OpeningBalances_PeriodId_FacilityId_ProductId] ON [OpeningBalances];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004121806_AppPriceSources'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[OpeningBalances]') AND [c].[name] = N'Qty');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [OpeningBalances] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [OpeningBalances] DROP COLUMN [Qty];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004121806_AppPriceSources'
)
BEGIN
    EXEC sp_rename N'[OpeningBalances].[PeriodId]', N'PfaId', 'COLUMN';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004121806_AppPriceSources'
)
BEGIN
    CREATE TABLE [PurchaseInvoiceCaches] (
        [Id] int NOT NULL,
        [InvoiceDate] date NULL,
        [Status] int NOT NULL,
        [Signature] nvarchar(300) NOT NULL,
        [ReferenceNos] nvarchar(max) NOT NULL,
        [FetchedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_PurchaseInvoiceCaches] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004121806_AppPriceSources'
)
BEGIN
    CREATE TABLE [PurchaseInvoiceCacheLines] (
        [Id] bigint NOT NULL IDENTITY,
        [PurchaseInvoiceCacheId] int NOT NULL,
        [PfaId] int NOT NULL,
        [Qty] decimal(18,6) NOT NULL,
        [UnitId] int NOT NULL,
        [Fee] decimal(18,4) NOT NULL,
        CONSTRAINT [PK_PurchaseInvoiceCacheLines] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_PurchaseInvoiceCacheLines_PurchaseInvoiceCaches_PurchaseInvoiceCacheId] FOREIGN KEY ([PurchaseInvoiceCacheId]) REFERENCES [PurchaseInvoiceCaches] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004121806_AppPriceSources'
)
BEGIN
    CREATE UNIQUE INDEX [IX_OpeningBalances_FacilityId_PfaId] ON [OpeningBalances] ([FacilityId], [PfaId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004121806_AppPriceSources'
)
BEGIN
    CREATE INDEX [IX_PurchaseInvoiceCacheLines_PfaId] ON [PurchaseInvoiceCacheLines] ([PfaId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004121806_AppPriceSources'
)
BEGIN
    CREATE INDEX [IX_PurchaseInvoiceCacheLines_PurchaseInvoiceCacheId] ON [PurchaseInvoiceCacheLines] ([PurchaseInvoiceCacheId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261004121806_AppPriceSources'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261004121806_AppPriceSources', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261005091340_TransferInvoices'
)
BEGIN
    ALTER TABLE [Invoices] ADD [ErpIssuanceId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261005091340_TransferInvoices'
)
BEGIN
    ALTER TABLE [Invoices] ADD [ErpReferenceNo] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261005091340_TransferInvoices'
)
BEGIN
    ALTER TABLE [Invoices] ADD [ErpStatusDrift] nvarchar(200) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261005091340_TransferInvoices'
)
BEGIN
    ALTER TABLE [Invoices] ADD [PriceWarning] nvarchar(500) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261005091340_TransferInvoices'
)
BEGIN
    ALTER TABLE [Invoices] ADD [Source] nvarchar(20) NOT NULL DEFAULT N'manual';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261005091340_TransferInvoices'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_Invoices_ErpIssuanceId_Active] ON [Invoices] ([ErpIssuanceId]) WHERE [ErpIssuanceId] IS NOT NULL AND [Status] = ''Active''');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261005091340_TransferInvoices'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261005091340_TransferInvoices', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261005093325_TransferSourceFacility'
)
BEGIN
    ALTER TABLE [Invoices] ADD [ErpSourceFacilityId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261005093325_TransferSourceFacility'
)
BEGIN
    CREATE INDEX [IX_Invoices_ErpSourceFacilityId] ON [Invoices] ([ErpSourceFacilityId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261005093325_TransferSourceFacility'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261005093325_TransferSourceFacility', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261007092301_InvoiceLineMarkup'
)
BEGIN
    ALTER TABLE [InvoiceLines] ADD [BaseUnitPrice] decimal(18,2) NOT NULL DEFAULT 0.0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261007092301_InvoiceLineMarkup'
)
BEGIN
    ALTER TABLE [InvoiceLines] ADD [MarkupPct] decimal(9,3) NOT NULL DEFAULT 0.0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261007092301_InvoiceLineMarkup'
)
BEGIN
    EXEC(N'UPDATE [InvoiceLines] SET [BaseUnitPrice] = [UnitPrice], [MarkupPct] = 0;');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261007092301_InvoiceLineMarkup'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261007092301_InvoiceLineMarkup', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110841_UnifiedIdentity'
)
BEGIN
    EXEC sp_rename N'[AppUsers].[Role]', N'PricingRole', 'COLUMN';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110841_UnifiedIdentity'
)
BEGIN
    DECLARE @var1 nvarchar(max);
    SELECT @var1 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[AppUsers]') AND [c].[name] = N'PricingRole');
    IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [AppUsers] DROP CONSTRAINT ' + @var1 + ';');
    ALTER TABLE [AppUsers] ALTER COLUMN [PricingRole] nvarchar(20) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110841_UnifiedIdentity'
)
BEGIN
    ALTER TABLE [UserSessions] ADD [ImpersonatorUserId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110841_UnifiedIdentity'
)
BEGIN
    ALTER TABLE [UserSessions] ADD [Module] nvarchar(20) NOT NULL DEFAULT N'pricing';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110841_UnifiedIdentity'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261010110841_UnifiedIdentity', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014103309_InvoiceKind'
)
BEGIN
    DECLARE @var2 nvarchar(max);
    SELECT @var2 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Invoices]') AND [c].[name] = N'BranchId');
    IF @var2 IS NOT NULL EXEC(N'ALTER TABLE [Invoices] DROP CONSTRAINT ' + @var2 + ';');
    ALTER TABLE [Invoices] ALTER COLUMN [BranchId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014103309_InvoiceKind'
)
BEGIN
    ALTER TABLE [Invoices] ADD [Kind] nvarchar(20) NOT NULL DEFAULT N'goods';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014103309_InvoiceKind'
)
BEGIN
    EXEC(N'UPDATE [Invoices] SET [Kind] = N''goods'' WHERE [Kind] IS NULL OR [Kind] = N'''';');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014103309_InvoiceKind'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261014103309_InvoiceKind', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014131044_SepidzSales'
)
BEGIN
    CREATE TABLE [SepidzBranchMaps] (
        [SepidzBranchId] int NOT NULL,
        [SepidzTitle] nvarchar(200) NOT NULL,
        [BranchId] int NULL,
        [Ignored] bit NOT NULL,
        [Source] nvarchar(20) NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        [UpdatedBy] nvarchar(100) NOT NULL,
        CONSTRAINT [PK_SepidzBranchMaps] PRIMARY KEY ([SepidzBranchId]),
        CONSTRAINT [FK_SepidzBranchMaps_Branches_BranchId] FOREIGN KEY ([BranchId]) REFERENCES [Branches] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014131044_SepidzSales'
)
BEGIN
    CREATE TABLE [SepidzDailySales] (
        [Id] int NOT NULL IDENTITY,
        [SaleDate] date NOT NULL,
        [SepidzBranchId] int NOT NULL,
        [SepidzBranchTitle] nvarchar(200) NOT NULL,
        [BranchId] int NULL,
        [PayableTotal] decimal(18,2) NOT NULL,
        [TotalTax] decimal(18,2) NOT NULL,
        [TotalShippingCost] decimal(18,2) NOT NULL,
        [TotalDiscount] decimal(18,2) NOT NULL,
        [TotalDebit] decimal(18,2) NOT NULL,
        [InvoiceCount] int NOT NULL,
        [NetSales] AS [PayableTotal] - [TotalTax] - [TotalShippingCost] PERSISTED,
        [FetchedAt] datetime2 NOT NULL,
        [FetchedBy] nvarchar(100) NOT NULL,
        CONSTRAINT [PK_SepidzDailySales] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SepidzDailySales_Branches_BranchId] FOREIGN KEY ([BranchId]) REFERENCES [Branches] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014131044_SepidzSales'
)
BEGIN
    CREATE INDEX [IX_SepidzBranchMaps_BranchId] ON [SepidzBranchMaps] ([BranchId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014131044_SepidzSales'
)
BEGIN
    CREATE INDEX [IX_SepidzDailySales_BranchId_SaleDate] ON [SepidzDailySales] ([BranchId], [SaleDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014131044_SepidzSales'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SepidzDailySales_SaleDate_SepidzBranchId] ON [SepidzDailySales] ([SaleDate], [SepidzBranchId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261014131044_SepidzSales'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261014131044_SepidzSales', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017093819_LoginLockout'
)
BEGIN
    ALTER TABLE [AppUsers] ADD [FailedLoginCount] int NOT NULL DEFAULT 0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017093819_LoginLockout'
)
BEGIN
    ALTER TABLE [AppUsers] ADD [LockedUntil] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017093819_LoginLockout'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261017093819_LoginLockout', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261024093111_ManualItemPrices'
)
BEGIN
    ALTER TABLE [InvoiceLines] ADD [ManualPriceId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261024093111_ManualItemPrices'
)
BEGIN
    ALTER TABLE [InvoiceLines] ADD [PriceSource] nvarchar(20) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261024093111_ManualItemPrices'
)
BEGIN
    CREATE TABLE [ManualItemPrices] (
        [Id] int NOT NULL IDENTITY,
        [PfaId] int NOT NULL,
        [Code] nvarchar(100) NOT NULL,
        [Title] nvarchar(300) NOT NULL,
        [Unit] nvarchar(100) NOT NULL,
        [UnitPrice] decimal(18,2) NOT NULL,
        [EffectiveFrom] date NOT NULL,
        [IsActive] bit NOT NULL,
        [Note] nvarchar(500) NULL,
        [CreatedBy] nvarchar(100) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [DeactivatedBy] nvarchar(100) NULL,
        [DeactivatedAt] datetime2 NULL,
        CONSTRAINT [PK_ManualItemPrices] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261024093111_ManualItemPrices'
)
BEGIN
    CREATE INDEX [IX_ManualItemPrices_PfaId_EffectiveFrom] ON [ManualItemPrices] ([PfaId], [EffectiveFrom]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261024093111_ManualItemPrices'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261024093111_ManualItemPrices', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261025101214_HifoCosting'
)
BEGIN
    CREATE TABLE [HifoRuns] (
        [Id] int NOT NULL IDENTITY,
        [RunDate] date NOT NULL,
        [PeriodId] int NULL,
        [PeriodTitle] nvarchar(200) NOT NULL,
        [FacilityId] int NULL,
        [FacilityTitle] nvarchar(200) NOT NULL,
        [MultiVariantRule] nvarchar(10) NOT NULL,
        [RunWarnings] nvarchar(max) NOT NULL,
        [SavedBy] nvarchar(100) NOT NULL,
        [SavedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_HifoRuns] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261025101214_HifoCosting'
)
BEGIN
    CREATE TABLE [HifoRunItems] (
        [Id] int NOT NULL IDENTITY,
        [HifoRunId] int NOT NULL,
        [PfaId] int NOT NULL,
        [ProductId] int NOT NULL,
        [Code] nvarchar(100) NOT NULL,
        [Title] nvarchar(300) NOT NULL,
        [Kind] nvarchar(10) NOT NULL,
        [Unit] nvarchar(100) NOT NULL,
        [LastPrice] decimal(18,2) NULL,
        [AvgPrice] decimal(18,2) NULL,
        [Last3Price] decimal(18,2) NULL,
        [Last3Count] int NULL,
        [HifoPrice] decimal(18,2) NULL,
        [HifoSource] nvarchar(10) NULL,
        [Incomplete] bit NOT NULL,
        [Warnings] nvarchar(max) NOT NULL,
        [DetailJson] nvarchar(max) NOT NULL,
        CONSTRAINT [PK_HifoRunItems] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_HifoRunItems_HifoRuns_HifoRunId] FOREIGN KEY ([HifoRunId]) REFERENCES [HifoRuns] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261025101214_HifoCosting'
)
BEGIN
    CREATE UNIQUE INDEX [IX_HifoRunItems_HifoRunId_PfaId] ON [HifoRunItems] ([HifoRunId], [PfaId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261025101214_HifoCosting'
)
BEGIN
    CREATE UNIQUE INDEX [IX_HifoRuns_RunDate] ON [HifoRuns] ([RunDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261025101214_HifoCosting'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261025101214_HifoCosting', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261025114500_SepidzItemSales'
)
BEGIN
    CREATE TABLE [SepidzItemMaps] (
        [ItemNumber] bigint NOT NULL,
        [ItemTitle] nvarchar(200) NOT NULL,
        [GoodsCode] nvarchar(50) NOT NULL,
        [PfaId] int NULL,
        [PfaCode] nvarchar(100) NOT NULL,
        [PfaTitle] nvarchar(300) NOT NULL,
        [Confirmed] bit NOT NULL,
        [Ignored] bit NOT NULL,
        [Source] nvarchar(20) NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        [UpdatedBy] nvarchar(100) NOT NULL,
        CONSTRAINT [PK_SepidzItemMaps] PRIMARY KEY ([ItemNumber])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261025114500_SepidzItemSales'
)
BEGIN
    CREATE TABLE [SepidzItemSales] (
        [Id] int NOT NULL IDENTITY,
        [SaleDate] date NOT NULL,
        [SepidzBranchId] int NOT NULL,
        [ItemNumber] bigint NOT NULL,
        [ItemTitle] nvarchar(200) NOT NULL,
        [GoodsCode] nvarchar(50) NOT NULL,
        [Quantity] decimal(18,3) NOT NULL,
        [GrossTotal] decimal(18,2) NOT NULL,
        [TotalDiscount] decimal(18,2) NOT NULL,
        [TotalTax] decimal(18,2) NOT NULL,
        [TotalService] decimal(18,2) NOT NULL,
        [NetSales] decimal(18,2) NOT NULL,
        [FetchedAt] datetime2 NOT NULL,
        [FetchedBy] nvarchar(100) NOT NULL,
        CONSTRAINT [PK_SepidzItemSales] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261025114500_SepidzItemSales'
)
BEGIN
    CREATE INDEX [IX_SepidzItemMaps_PfaId] ON [SepidzItemMaps] ([PfaId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261025114500_SepidzItemSales'
)
BEGIN
    CREATE INDEX [IX_SepidzItemSales_ItemNumber_SaleDate] ON [SepidzItemSales] ([ItemNumber], [SaleDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261025114500_SepidzItemSales'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SepidzItemSales_SaleDate_SepidzBranchId_ItemNumber] ON [SepidzItemSales] ([SaleDate], [SepidzBranchId], [ItemNumber]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261025114500_SepidzItemSales'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261025114500_SepidzItemSales', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026093020_HifoBrandMenu'
)
BEGIN
    CREATE TABLE [HifoBrands] (
        [Id] int NOT NULL IDENTITY,
        [Title] nvarchar(200) NOT NULL,
        [IsActive] bit NOT NULL,
        [SortOrder] int NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(100) NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        [UpdatedBy] nvarchar(100) NOT NULL,
        CONSTRAINT [PK_HifoBrands] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026093020_HifoBrandMenu'
)
BEGIN
    CREATE TABLE [HifoMenus] (
        [Id] int NOT NULL IDENTITY,
        [BrandId] int NOT NULL,
        [Title] nvarchar(200) NOT NULL,
        [IsActive] bit NOT NULL,
        [SortOrder] int NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(100) NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        [UpdatedBy] nvarchar(100) NOT NULL,
        CONSTRAINT [PK_HifoMenus] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_HifoMenus_HifoBrands_BrandId] FOREIGN KEY ([BrandId]) REFERENCES [HifoBrands] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026093020_HifoBrandMenu'
)
BEGIN
    CREATE TABLE [HifoMenuAssignments] (
        [Id] int NOT NULL IDENTITY,
        [PfaId] int NOT NULL,
        [MenuId] int NOT NULL,
        [EffectiveFrom] date NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedBy] nvarchar(100) NOT NULL,
        CONSTRAINT [PK_HifoMenuAssignments] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_HifoMenuAssignments_HifoMenus_MenuId] FOREIGN KEY ([MenuId]) REFERENCES [HifoMenus] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026093020_HifoBrandMenu'
)
BEGIN
    CREATE UNIQUE INDEX [IX_HifoBrands_Title] ON [HifoBrands] ([Title]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026093020_HifoBrandMenu'
)
BEGIN
    CREATE INDEX [IX_HifoMenuAssignments_MenuId] ON [HifoMenuAssignments] ([MenuId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026093020_HifoBrandMenu'
)
BEGIN
    CREATE UNIQUE INDEX [IX_HifoMenuAssignments_PfaId_EffectiveFrom] ON [HifoMenuAssignments] ([PfaId], [EffectiveFrom]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026093020_HifoBrandMenu'
)
BEGIN
    CREATE UNIQUE INDEX [IX_HifoMenus_BrandId_Title] ON [HifoMenus] ([BrandId], [Title]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261026093020_HifoBrandMenu'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261026093020_HifoBrandMenu', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110090418_InvoicePeriodApprovals'
)
BEGIN
    CREATE TABLE [InvoicePeriodApprovalLogs] (
        [Id] int NOT NULL IDENTITY,
        [BranchId] int NOT NULL,
        [JalaliYear] int NOT NULL,
        [JalaliMonth] int NOT NULL,
        [Action] nvarchar(20) NOT NULL,
        [By] nvarchar(100) NOT NULL,
        [At] datetime2 NOT NULL,
        [NetSales] decimal(18,2) NOT NULL,
        [ShippedGoods] decimal(18,2) NOT NULL,
        [ShippedStaffMeal] decimal(18,2) NOT NULL,
        CONSTRAINT [PK_InvoicePeriodApprovalLogs] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_InvoicePeriodApprovalLogs_Branches_BranchId] FOREIGN KEY ([BranchId]) REFERENCES [Branches] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110090418_InvoicePeriodApprovals'
)
BEGIN
    CREATE TABLE [InvoicePeriodApprovals] (
        [Id] int NOT NULL IDENTITY,
        [BranchId] int NOT NULL,
        [JalaliYear] int NOT NULL,
        [JalaliMonth] int NOT NULL,
        [ApprovedBy] nvarchar(100) NOT NULL,
        [ApprovedAt] datetime2 NOT NULL,
        [ApprovedNetSales] decimal(18,2) NOT NULL,
        [ApprovedShippedGoods] decimal(18,2) NOT NULL,
        [ApprovedShippedStaffMeal] decimal(18,2) NOT NULL,
        CONSTRAINT [PK_InvoicePeriodApprovals] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_InvoicePeriodApprovals_Branches_BranchId] FOREIGN KEY ([BranchId]) REFERENCES [Branches] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110090418_InvoicePeriodApprovals'
)
BEGIN
    CREATE INDEX [IX_InvoicePeriodApprovalLogs_BranchId_JalaliYear_JalaliMonth] ON [InvoicePeriodApprovalLogs] ([BranchId], [JalaliYear], [JalaliMonth]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110090418_InvoicePeriodApprovals'
)
BEGIN
    CREATE UNIQUE INDEX [IX_InvoicePeriodApprovals_BranchId_JalaliYear_JalaliMonth] ON [InvoicePeriodApprovals] ([BranchId], [JalaliYear], [JalaliMonth]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110090418_InvoicePeriodApprovals'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261110090418_InvoicePeriodApprovals', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110111659_HifoBrandFoodCostRedline'
)
BEGIN
    ALTER TABLE [HifoBrands] ADD [FoodCostRedlinePct] decimal(5,2) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110111659_HifoBrandFoodCostRedline'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261110111659_HifoBrandFoodCostRedline', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110141803_ConsolidatedInvoices'
)
BEGIN
    CREATE TABLE [ConsolidatedInvoices] (
        [Id] int NOT NULL IDENTITY,
        [Number] nvarchar(20) NOT NULL,
        [IssueDate] date NOT NULL,
        [BranchId] int NOT NULL,
        [BranchTitle] nvarchar(200) NOT NULL,
        [Kind] nvarchar(20) NOT NULL,
        [PeriodType] nvarchar(10) NOT NULL,
        [PeriodFrom] date NOT NULL,
        [PeriodTo] date NOT NULL,
        [Total] decimal(18,2) NOT NULL,
        [InvoiceCount] int NOT NULL,
        [Status] nvarchar(20) NOT NULL,
        [CreatedBy] nvarchar(100) NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CancelledBy] nvarchar(100) NULL,
        [CancelledAt] datetime2 NULL,
        [CancelReason] nvarchar(500) NULL,
        CONSTRAINT [PK_ConsolidatedInvoices] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ConsolidatedInvoices_Branches_BranchId] FOREIGN KEY ([BranchId]) REFERENCES [Branches] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110141803_ConsolidatedInvoices'
)
BEGIN
    CREATE TABLE [ConsolidatedInvoiceLines] (
        [Id] int NOT NULL IDENTITY,
        [ConsolidatedInvoiceId] int NOT NULL,
        [RowNo] int NOT NULL,
        [PfaId] int NOT NULL,
        [Code] nvarchar(100) NOT NULL,
        [Title] nvarchar(300) NOT NULL,
        [Kind] nvarchar(10) NOT NULL,
        [Unit] nvarchar(100) NOT NULL,
        [Qty] decimal(18,3) NOT NULL,
        [UnitPrice] decimal(18,2) NOT NULL,
        [LineTotal] decimal(18,2) NOT NULL,
        [BaseUnitPrice] decimal(18,2) NULL,
        [MarkupPct] decimal(9,3) NULL,
        CONSTRAINT [PK_ConsolidatedInvoiceLines] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ConsolidatedInvoiceLines_ConsolidatedInvoices_ConsolidatedInvoiceId] FOREIGN KEY ([ConsolidatedInvoiceId]) REFERENCES [ConsolidatedInvoices] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110141803_ConsolidatedInvoices'
)
BEGIN
    CREATE TABLE [ConsolidatedInvoiceMembers] (
        [Id] int NOT NULL IDENTITY,
        [ConsolidatedInvoiceId] int NOT NULL,
        [InvoiceId] int NOT NULL,
        [InvoiceNumber] nvarchar(20) NOT NULL,
        [SendDate] date NOT NULL,
        [InvoiceTotal] decimal(18,2) NOT NULL,
        [ErpReferenceNo] nvarchar(100) NULL,
        [IsActive] bit NOT NULL,
        CONSTRAINT [PK_ConsolidatedInvoiceMembers] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ConsolidatedInvoiceMembers_ConsolidatedInvoices_ConsolidatedInvoiceId] FOREIGN KEY ([ConsolidatedInvoiceId]) REFERENCES [ConsolidatedInvoices] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_ConsolidatedInvoiceMembers_Invoices_InvoiceId] FOREIGN KEY ([InvoiceId]) REFERENCES [Invoices] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110141803_ConsolidatedInvoices'
)
BEGIN
    CREATE INDEX [IX_ConsolidatedInvoiceLines_ConsolidatedInvoiceId] ON [ConsolidatedInvoiceLines] ([ConsolidatedInvoiceId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110141803_ConsolidatedInvoices'
)
BEGIN
    CREATE INDEX [IX_ConsolidatedInvoiceMembers_ConsolidatedInvoiceId] ON [ConsolidatedInvoiceMembers] ([ConsolidatedInvoiceId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110141803_ConsolidatedInvoices'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_ConsolidatedInvoiceMembers_InvoiceId_Active] ON [ConsolidatedInvoiceMembers] ([InvoiceId]) WHERE [IsActive] = 1');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110141803_ConsolidatedInvoices'
)
BEGIN
    CREATE INDEX [IX_ConsolidatedInvoices_BranchId_PeriodFrom] ON [ConsolidatedInvoices] ([BranchId], [PeriodFrom]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110141803_ConsolidatedInvoices'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ConsolidatedInvoices_Number] ON [ConsolidatedInvoices] ([Number]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110141803_ConsolidatedInvoices'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261110141803_ConsolidatedInvoices', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114092940_ConsolidatedMemberPeriodType'
)
BEGIN
    DROP INDEX [IX_ConsolidatedInvoiceMembers_InvoiceId_Active] ON [ConsolidatedInvoiceMembers];
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114092940_ConsolidatedMemberPeriodType'
)
BEGIN
    ALTER TABLE [ConsolidatedInvoiceMembers] ADD [PeriodType] nvarchar(10) NOT NULL DEFAULT N'';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114092940_ConsolidatedMemberPeriodType'
)
BEGIN
    EXEC(N'UPDATE m SET m.PeriodType = c.PeriodType FROM [ConsolidatedInvoiceMembers] AS m INNER JOIN [ConsolidatedInvoices] AS c ON c.[Id] = m.[ConsolidatedInvoiceId]');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114092940_ConsolidatedMemberPeriodType'
)
BEGIN
    EXEC(N'DECLARE @dc sysname; SELECT @dc = d.[name] FROM sys.default_constraints AS d INNER JOIN sys.columns AS col ON col.[object_id] = d.[parent_object_id] AND col.[column_id] = d.[parent_column_id] WHERE d.[parent_object_id] = OBJECT_ID(N''[ConsolidatedInvoiceMembers]'') AND col.[name] = N''PeriodType''; IF @dc IS NOT NULL EXEC(N''ALTER TABLE [ConsolidatedInvoiceMembers] DROP CONSTRAINT ['' + @dc + N'']'');');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114092940_ConsolidatedMemberPeriodType'
)
BEGIN
    EXEC(N'ALTER TABLE [ConsolidatedInvoiceMembers] ADD CONSTRAINT [CK_ConsolidatedInvoiceMembers_PeriodType] CHECK ([PeriodType] IN (''day'', ''week'', ''month''))');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114092940_ConsolidatedMemberPeriodType'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_ConsolidatedInvoiceMembers_InvoiceId_PeriodType_Active] ON [ConsolidatedInvoiceMembers] ([InvoiceId], [PeriodType]) WHERE [IsActive] = 1');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114092940_ConsolidatedMemberPeriodType'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261114092940_ConsolidatedMemberPeriodType', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114102116_ErpStatusReports'
)
BEGIN
    CREATE TABLE [ErpStatusReports] (
        [Id] int NOT NULL IDENTITY,
        [PeriodType] nvarchar(10) NOT NULL,
        [PeriodFrom] date NOT NULL,
        [PeriodTo] date NOT NULL,
        [Payload] nvarchar(max) NULL,
        [ComputedAt] datetime2 NULL,
        [ComputedBy] nvarchar(100) NULL,
        [Status] nvarchar(10) NOT NULL,
        [Error] nvarchar(1000) NULL,
        [PreviousPayload] nvarchar(max) NULL,
        [PreviousComputedAt] datetime2 NULL,
        [StartedAt] datetime2 NULL,
        [StartedBy] nvarchar(100) NULL,
        CONSTRAINT [PK_ErpStatusReports] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_ErpStatusReports_PeriodType] CHECK ([PeriodType] IN ('month', 'range')),
        CONSTRAINT [CK_ErpStatusReports_Status] CHECK ([Status] IN ('running', 'done', 'failed'))
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114102116_ErpStatusReports'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ErpStatusReports_PeriodType_PeriodFrom_PeriodTo] ON [ErpStatusReports] ([PeriodType], [PeriodFrom], [PeriodTo]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261114102116_ErpStatusReports'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261114102116_ErpStatusReports', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117095409_SepidzItemChannelSales'
)
BEGIN
    CREATE TABLE [SepidzItemChannelSales] (
        [Id] int NOT NULL IDENTITY,
        [SaleDate] date NOT NULL,
        [SepidzBranchId] int NOT NULL,
        [ItemNumber] bigint NOT NULL,
        [GoodsCode] nvarchar(50) NOT NULL,
        [ItemTitle] nvarchar(200) NOT NULL,
        [SaleMethodTitle] nvarchar(100) NOT NULL,
        [Quantity] decimal(18,3) NOT NULL,
        [GrossTotal] decimal(18,2) NOT NULL,
        [TotalDiscount] decimal(18,2) NOT NULL,
        [TotalTax] decimal(18,2) NOT NULL,
        [TotalService] decimal(18,2) NOT NULL,
        [NetSales] decimal(18,2) NOT NULL,
        [FetchedAt] datetime2 NOT NULL,
        [FetchedBy] nvarchar(100) NOT NULL,
        CONSTRAINT [PK_SepidzItemChannelSales] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117095409_SepidzItemChannelSales'
)
BEGIN
    CREATE INDEX [IX_SepidzItemChannelSales_SaleMethodTitle_SaleDate] ON [SepidzItemChannelSales] ([SaleMethodTitle], [SaleDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117095409_SepidzItemChannelSales'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SepidzItemChannelSales_SaleDate_SepidzBranchId_ItemNumber_SaleMethodTitle] ON [SepidzItemChannelSales] ([SaleDate], [SepidzBranchId], [ItemNumber], [SaleMethodTitle]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117095409_SepidzItemChannelSales'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261117095409_SepidzItemChannelSales', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117114520_HifoRunItemChannelCost'
)
BEGIN
    ALTER TABLE [HifoRunItems] ADD [ChannelCostJson] nvarchar(max) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117114520_HifoRunItemChannelCost'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261117114520_HifoRunItemChannelCost', N'10.0.11');
END;

COMMIT;
GO

IF OBJECT_ID(N'[branch].[__EFMigrationsHistory]') IS NULL
BEGIN
    IF SCHEMA_ID(N'branch') IS NULL EXEC(N'CREATE SCHEMA [branch];');
    CREATE TABLE [branch].[__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    IF SCHEMA_ID(N'branch') IS NULL EXEC(N'CREATE SCHEMA [branch];');
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[BranchProfiles] (
        [AppUserId] int NOT NULL,
        [BranchRole] nvarchar(20) NOT NULL,
        [FacilityId] int NOT NULL,
        [FacilityName] nvarchar(200) NOT NULL,
        [ErpUsername] nvarchar(200) NOT NULL,
        [ErpPasswordEncrypted] nvarchar(max) NOT NULL,
        [HasAllFacilityAccess] bit NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_BranchProfiles] PRIMARY KEY ([AppUserId])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[DailyInventoryLedgerEntries] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [UnitId] int NOT NULL,
        [UnitTitle] nvarchar(100) NOT NULL,
        [CategoryId] int NULL,
        [CategoryTitle] nvarchar(300) NULL,
        [ProductId] int NULL,
        [ProductTitle] nvarchar(300) NULL,
        [LedgerDate] date NOT NULL,
        [OpeningQty] decimal(18,3) NOT NULL,
        [ReceiptsQty] decimal(18,3) NOT NULL,
        [ConsumptionQty] decimal(18,3) NOT NULL,
        [IssuancesQty] decimal(18,3) NOT NULL,
        [ClosingQty] decimal(18,3) NOT NULL,
        [ActualClosingQty] decimal(18,3) NULL,
        [VarianceQty] decimal(18,3) NULL,
        [OpeningSourcedFromSnapshotAt] datetime2 NULL,
        [ReconciledAt] datetime2 NULL,
        [CalculatedAt] datetime2 NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_DailyInventoryLedgerEntries] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[DayClosureRecords] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [LedgerDate] date NOT NULL,
        [IsClosed] bit NOT NULL,
        [ClosedAt] datetime2 NULL,
        [ClosedByUserId] int NULL,
        [ReopenedAt] datetime2 NULL,
        [ReopenedByUserId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_DayClosureRecords] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[InventoryCountEntries] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [WorkingDate] date NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [UnitId] int NOT NULL,
        [CountedQty] decimal(18,3) NOT NULL,
        [IsConfirmed] bit NOT NULL,
        [CreatedByUserId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_InventoryCountEntries] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[MonthlyConfirmationLogs] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [WorkingDate] date NOT NULL,
        [ReferenceNo] nvarchar(200) NOT NULL,
        [ItemCount] int NOT NULL,
        [ConfirmedByUserId] int NULL,
        [ConfirmedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_MonthlyConfirmationLogs] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[MonthlyCountEntries] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [WorkingDate] date NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [UnitId] int NOT NULL,
        [CountedQty] decimal(18,3) NOT NULL,
        [IsConfirmed] bit NOT NULL,
        [CreatedByUserId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_MonthlyCountEntries] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[MrpCalculations] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [WorkingDate] date NOT NULL,
        [Status] int NOT NULL,
        [IssuanceReferenceNo] nvarchar(500) NULL,
        [IssuanceMode] nvarchar(30) NULL,
        [CreatedByUserId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CompletedAt] datetime2 NULL,
        CONSTRAINT [PK_MrpCalculations] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[RequirementCalculations] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [WorkingDate] date NOT NULL,
        [Status] int NOT NULL,
        [IssuanceReferenceNo] nvarchar(500) NULL,
        [IssuanceMode] nvarchar(30) NULL,
        [CreatedByUserId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CompletedAt] datetime2 NULL,
        CONSTRAINT [PK_RequirementCalculations] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[SafetyStockItems] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [MinimumQty] decimal(18,3) NOT NULL,
        [IsActive] bit NOT NULL,
        [CreatedByUserId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_SafetyStockItems] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[SalesActualEntries] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [SaleDate] date NOT NULL,
        [QtySold] decimal(18,3) NOT NULL,
        [Price] decimal(18,2) NOT NULL,
        [UnitId] int NOT NULL,
        [UnitTitle] nvarchar(100) NOT NULL,
        [CategoryId] int NULL,
        [CategoryTitle] nvarchar(300) NULL,
        [ProductId] int NULL,
        [ProductTitle] nvarchar(300) NULL,
        [CreatedByUserId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_SalesActualEntries] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[SalesConsumptionEntries] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [UnitId] int NOT NULL,
        [UnitTitle] nvarchar(100) NOT NULL,
        [CategoryId] int NULL,
        [CategoryTitle] nvarchar(300) NULL,
        [ProductId] int NULL,
        [ProductTitle] nvarchar(300) NULL,
        [ConsumptionDate] date NOT NULL,
        [ConsumedQty] decimal(18,3) NOT NULL,
        [IsSemiFinishedException] bit NOT NULL,
        [CalculatedAt] datetime2 NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_SalesConsumptionEntries] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[SalesForecastEntries] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [ForecastDate] date NOT NULL,
        [Quantity] decimal(18,3) NOT NULL,
        [CreatedByUserId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_SalesForecastEntries] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[AdminFacilityAccesses] (
        [Id] int NOT NULL IDENTITY,
        [AppUserId] int NOT NULL,
        [FacilityId] int NOT NULL,
        CONSTRAINT [PK_AdminFacilityAccesses] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AdminFacilityAccesses_BranchProfiles_AppUserId] FOREIGN KEY ([AppUserId]) REFERENCES [branch].[BranchProfiles] ([AppUserId]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[MrpCalculationItems] (
        [Id] int NOT NULL IDENTITY,
        [MrpCalculationId] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [UnitId] int NOT NULL,
        [SafetyStockQty] decimal(18,3) NOT NULL,
        [OnHandQty] decimal(18,3) NOT NULL,
        [ShortageQty] decimal(18,3) NOT NULL,
        CONSTRAINT [PK_MrpCalculationItems] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_MrpCalculationItems_MrpCalculations_MrpCalculationId] FOREIGN KEY ([MrpCalculationId]) REFERENCES [branch].[MrpCalculations] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE TABLE [branch].[RequirementCalculationItems] (
        [Id] int NOT NULL IDENTITY,
        [RequirementCalculationId] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [UnitId] int NOT NULL,
        [RequiredQty] decimal(18,3) NOT NULL,
        [OnHandQty] decimal(18,3) NOT NULL,
        [ShortageQty] decimal(18,3) NOT NULL,
        [IncludedInIssuance] bit NOT NULL,
        [IsSemiFinishedItem] bit NOT NULL,
        CONSTRAINT [PK_RequirementCalculationItems] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_RequirementCalculationItems_RequirementCalculations_RequirementCalculationId] FOREIGN KEY ([RequirementCalculationId]) REFERENCES [branch].[RequirementCalculations] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_AdminFacilityAccesses_AppUserId_FacilityId] ON [branch].[AdminFacilityAccesses] ([AppUserId], [FacilityId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE INDEX [IX_BranchProfiles_FacilityId] ON [branch].[BranchProfiles] ([FacilityId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_DailyInventoryLedgerEntries_FacilityId_ItemId_LedgerDate] ON [branch].[DailyInventoryLedgerEntries] ([FacilityId], [ItemId], [LedgerDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_DayClosureRecords_FacilityId_LedgerDate] ON [branch].[DayClosureRecords] ([FacilityId], [LedgerDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_InventoryCountEntries_FacilityId_WorkingDate_ItemId] ON [branch].[InventoryCountEntries] ([FacilityId], [WorkingDate], [ItemId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_MonthlyCountEntries_FacilityId_WorkingDate_ItemId] ON [branch].[MonthlyCountEntries] ([FacilityId], [WorkingDate], [ItemId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE INDEX [IX_MrpCalculationItems_MrpCalculationId] ON [branch].[MrpCalculationItems] ([MrpCalculationId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE INDEX [IX_RequirementCalculationItems_RequirementCalculationId] ON [branch].[RequirementCalculationItems] ([RequirementCalculationId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SafetyStockItems_FacilityId_ItemId] ON [branch].[SafetyStockItems] ([FacilityId], [ItemId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SalesActualEntries_FacilityId_ItemId_SaleDate] ON [branch].[SalesActualEntries] ([FacilityId], [ItemId], [SaleDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SalesConsumptionEntries_FacilityId_ItemId_ConsumptionDate] ON [branch].[SalesConsumptionEntries] ([FacilityId], [ItemId], [ConsumptionDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_SalesForecastEntries_FacilityId_ItemId_ForecastDate] ON [branch].[SalesForecastEntries] ([FacilityId], [ItemId], [ForecastDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    ALTER TABLE [branch].[BranchProfiles] WITH CHECK
        ADD CONSTRAINT [FK_BranchProfiles_AppUsers_AppUserId] FOREIGN KEY ([AppUserId]) REFERENCES [dbo].[AppUsers] ([Id]) ON DELETE CASCADE;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN

    DECLARE @col sysname = CASE WHEN COL_LENGTH('dbo.AppUsers', 'PricingRole') IS NOT NULL THEN N'PricingRole' ELSE N'Role' END;
    DECLARE @sql nvarchar(max) = N'
    INSERT INTO [branch].[BranchProfiles] ([AppUserId], [BranchRole], [FacilityId], [FacilityName], [ErpUsername], [ErpPasswordEncrypted], [HasAllFacilityAccess], [IsActive], [CreatedAt])
    SELECT u.[Id], N''SuperAdmin'', 0, N''ادمین کل'', N'''', N'''', 1, 1, SYSUTCDATETIME()
    FROM [dbo].[AppUsers] u
    WHERE u.' + QUOTENAME(@col) + N' = N''Admin'' AND u.[IsActive] = 1
      AND NOT EXISTS (SELECT 1 FROM [branch].[BranchProfiles] p WHERE p.[AppUserId] = u.[Id]);';
    EXEC sp_executesql @sql;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261010110907_Branch_Initial'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261010110907_Branch_Initial', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017110126_Requirement_PartialIssuance'
)
BEGIN
    ALTER TABLE [branch].[RequirementCalculations] ADD [SemiFinishedIssuanceReferenceNo] nvarchar(200) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261017110126_Requirement_PartialIssuance'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261017110126_Requirement_PartialIssuance', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021125134_BranchOrdering'
)
BEGIN
    CREATE TABLE [branch].[BranchOrderItemListEntries] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [UnitId] int NOT NULL,
        [UnitTitle] nvarchar(100) NOT NULL,
        [AddedAt] datetime2 NOT NULL,
        [AddedByUserId] int NULL,
        [IsActive] bit NOT NULL,
        CONSTRAINT [PK_BranchOrderItemListEntries] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021125134_BranchOrdering'
)
BEGIN
    CREATE TABLE [branch].[BranchOrders] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [RequiredDate] date NOT NULL,
        [Status] int NOT NULL,
        [ErpReferenceNo] nvarchar(500) NULL,
        [CreatedByUserId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedByUserId] int NULL,
        [UpdatedAt] datetime2 NULL,
        [ApprovedByUserId] int NULL,
        [ApprovedAt] datetime2 NULL,
        [SentByUserId] int NULL,
        [SentAt] datetime2 NULL,
        CONSTRAINT [PK_BranchOrders] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021125134_BranchOrdering'
)
BEGIN
    CREATE TABLE [branch].[BranchOrderLines] (
        [Id] int NOT NULL IDENTITY,
        [BranchOrderId] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [UnitId] int NOT NULL,
        [UnitTitle] nvarchar(100) NOT NULL,
        [Qty] decimal(18,3) NOT NULL,
        CONSTRAINT [PK_BranchOrderLines] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_BranchOrderLines_BranchOrders_BranchOrderId] FOREIGN KEY ([BranchOrderId]) REFERENCES [branch].[BranchOrders] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021125134_BranchOrdering'
)
BEGIN
    CREATE UNIQUE INDEX [IX_BranchOrderItemListEntries_FacilityId_ItemId] ON [branch].[BranchOrderItemListEntries] ([FacilityId], [ItemId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021125134_BranchOrdering'
)
BEGIN
    CREATE INDEX [IX_BranchOrderLines_BranchOrderId] ON [branch].[BranchOrderLines] ([BranchOrderId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021125134_BranchOrdering'
)
BEGIN
    CREATE INDEX [IX_BranchOrders_FacilityId_CreatedAt] ON [branch].[BranchOrders] ([FacilityId], [CreatedAt]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021125134_BranchOrdering'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261021125134_BranchOrdering', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021153300_BranchOrderItemMeta'
)
BEGIN
    ALTER TABLE [branch].[BranchOrderItemListEntries] ADD [CategoryId] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021153300_BranchOrderItemMeta'
)
BEGIN
    ALTER TABLE [branch].[BranchOrderItemListEntries] ADD [CategoryTitle] nvarchar(200) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021153300_BranchOrderItemMeta'
)
BEGIN
    ALTER TABLE [branch].[BranchOrderItemListEntries] ADD [MetaFetchedAt] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021153300_BranchOrderItemMeta'
)
BEGIN
    ALTER TABLE [branch].[BranchOrderItemListEntries] ADD [ProductType] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021153300_BranchOrderItemMeta'
)
BEGIN
    ALTER TABLE [branch].[BranchOrderItemListEntries] ADD [ProductTypeTitle] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021153300_BranchOrderItemMeta'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261021153300_BranchOrderItemMeta', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021153950_BranchOrderItemPins'
)
BEGIN
    ALTER TABLE [branch].[BranchOrderItemListEntries] ADD [IsPinned] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021153950_BranchOrderItemPins'
)
BEGIN
    ALTER TABLE [branch].[BranchOrderItemListEntries] ADD [PinOrder] int NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261021153950_BranchOrderItemPins'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261021153950_BranchOrderItemPins', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104145507_BranchOrderSource'
)
BEGIN
    ALTER TABLE [branch].[BranchOrders] ADD [Source] nvarchar(16) NOT NULL DEFAULT N'list';
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261104145507_BranchOrderSource'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261104145507_BranchOrderSource', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261107081802_StaffMealCalendar'
)
BEGIN
    CREATE TABLE [branch].[StaffMealMenuItems] (
        [Id] int NOT NULL IDENTITY,
        [Date] date NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [UnitId] int NOT NULL,
        [UnitTitle] nvarchar(100) NOT NULL,
        [SortOrder] int NOT NULL,
        [CreatedByUserId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_StaffMealMenuItems] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261107081802_StaffMealCalendar'
)
BEGIN
    CREATE TABLE [branch].[StaffMealOrders] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [Date] date NOT NULL,
        [Status] int NOT NULL,
        [SourceFacilityId] int NOT NULL,
        [ErpReferenceNo] nvarchar(500) NULL,
        [CreatedByUserId] int NULL,
        [CreatedAt] datetime2 NOT NULL,
        [IssuedAt] datetime2 NULL,
        CONSTRAINT [PK_StaffMealOrders] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261107081802_StaffMealCalendar'
)
BEGIN
    CREATE TABLE [branch].[StaffMealOrderLines] (
        [Id] int NOT NULL IDENTITY,
        [StaffMealOrderId] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [UnitId] int NOT NULL,
        [UnitTitle] nvarchar(100) NOT NULL,
        [Qty] decimal(18,3) NOT NULL,
        CONSTRAINT [PK_StaffMealOrderLines] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_StaffMealOrderLines_StaffMealOrders_StaffMealOrderId] FOREIGN KEY ([StaffMealOrderId]) REFERENCES [branch].[StaffMealOrders] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261107081802_StaffMealCalendar'
)
BEGIN
    CREATE UNIQUE INDEX [IX_StaffMealMenuItems_Date_ItemId] ON [branch].[StaffMealMenuItems] ([Date], [ItemId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261107081802_StaffMealCalendar'
)
BEGIN
    CREATE INDEX [IX_StaffMealOrderLines_StaffMealOrderId] ON [branch].[StaffMealOrderLines] ([StaffMealOrderId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261107081802_StaffMealCalendar'
)
BEGIN
    CREATE INDEX [IX_StaffMealOrders_Date] ON [branch].[StaffMealOrders] ([Date]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261107081802_StaffMealCalendar'
)
BEGIN
    CREATE UNIQUE INDEX [IX_StaffMealOrders_FacilityId_Date] ON [branch].[StaffMealOrders] ([FacilityId], [Date]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261107081802_StaffMealCalendar'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261107081802_StaffMealCalendar', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261107092646_StaffMealOrderSeq'
)
BEGIN
    DROP INDEX [IX_StaffMealOrders_FacilityId_Date] ON [branch].[StaffMealOrders];
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261107092646_StaffMealOrderSeq'
)
BEGIN
    ALTER TABLE [branch].[StaffMealOrders] ADD [Seq] int NOT NULL DEFAULT 1;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261107092646_StaffMealOrderSeq'
)
BEGIN
    CREATE UNIQUE INDEX [IX_StaffMealOrders_FacilityId_Date_Seq] ON [branch].[StaffMealOrders] ([FacilityId], [Date], [Seq]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261107092646_StaffMealOrderSeq'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261107092646_StaffMealOrderSeq', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261109134024_ItemLotSizes'
)
BEGIN
    CREATE TABLE [branch].[ItemLotSizes] (
        [ItemId] int NOT NULL,
        [LotSize] decimal(18,3) NOT NULL,
        [UpdatedByUserId] int NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_ItemLotSizes] PRIMARY KEY ([ItemId]),
        CONSTRAINT [CK_ItemLotSizes_LotSize_Positive] CHECK ([LotSize] > 0)
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261109134024_ItemLotSizes'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261109134024_ItemLotSizes', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110100307_BranchOrderLineRequestedQty'
)
BEGIN
    ALTER TABLE [branch].[BranchOrderLines] ADD [RequestedQty] decimal(18,3) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261110100307_BranchOrderLineRequestedQty'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261110100307_BranchOrderLineRequestedQty', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261116085415_BranchProfileCanEditReceipts'
)
BEGIN
    ALTER TABLE [branch].[BranchProfiles] ADD [CanEditReceipts] bit NOT NULL DEFAULT CAST(1 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261116085415_BranchProfileCanEditReceipts'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261116085415_BranchProfileCanEditReceipts', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261122094554_ConsumptionVariance'
)
BEGIN
    ALTER TABLE [branch].[BranchProfiles] ADD [CanUseConsumptionVariance] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261122094554_ConsumptionVariance'
)
BEGIN
    CREATE TABLE [branch].[ConsumptionVarianceDays] (
        [Id] int NOT NULL IDENTITY,
        [FacilityId] int NOT NULL,
        [Date] date NOT NULL,
        [Status] int NOT NULL,
        [SalesIssuanceStatus] int NOT NULL,
        [SalesIssuanceErpId] int NULL,
        [SalesIssuanceReferenceNo] nvarchar(500) NULL,
        [SalesLinesHash] nvarchar(100) NULL,
        [SalesLinesJson] nvarchar(max) NULL,
        [SalesIssuanceAt] datetime2 NULL,
        [SalesIssuanceByUserId] int NULL,
        [SalesIssuanceUpdatedAt] datetime2 NULL,
        [SalesFetchedAt] datetime2 NULL,
        [SalesFetchedBy] nvarchar(100) NULL,
        [ComputedAt] datetime2 NULL,
        [ComputedByUserId] int NULL,
        [ComputedBy] nvarchar(100) NULL,
        [CountedExists] bit NOT NULL,
        [WarningsJson] nvarchar(max) NULL,
        [ComputedSalesStatus] int NULL,
        [ComputedCountRows] int NOT NULL,
        [ComputedCountUpdatedAt] datetime2 NULL,
        [SkippedJson] nvarchar(max) NULL,
        [ClosedAt] datetime2 NULL,
        [ClosedByUserId] int NULL,
        [ClosedBy] nvarchar(100) NULL,
        [ReopenedAt] datetime2 NULL,
        [ReopenedByUserId] int NULL,
        [ReopenedBy] nvarchar(100) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NOT NULL,
        CONSTRAINT [PK_ConsumptionVarianceDays] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261122094554_ConsumptionVariance'
)
BEGIN
    CREATE TABLE [branch].[ConsumptionVarianceLines] (
        [Id] int NOT NULL IDENTITY,
        [ConsumptionVarianceDayId] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [UnitId] int NOT NULL,
        [UnitTitle] nvarchar(100) NOT NULL,
        [OpeningQty] decimal(18,4) NOT NULL,
        [ReceiptsQty] decimal(18,4) NOT NULL,
        [IssuancesQty] decimal(18,4) NOT NULL,
        [IssuancesByPurposeJson] nvarchar(max) NULL,
        [SalesQty] decimal(18,4) NOT NULL,
        [ComputedClosingQty] decimal(18,4) NULL,
        [HasUnconvertedUnits] bit NOT NULL,
        [CountedQty] decimal(18,4) NULL,
        [VarianceQty] decimal(18,4) NULL,
        [UnitPrice] decimal(18,2) NULL,
        [VarianceAmount] decimal(18,2) NULL,
        CONSTRAINT [PK_ConsumptionVarianceLines] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ConsumptionVarianceLines_ConsumptionVarianceDays_ConsumptionVarianceDayId] FOREIGN KEY ([ConsumptionVarianceDayId]) REFERENCES [branch].[ConsumptionVarianceDays] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261122094554_ConsumptionVariance'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ConsumptionVarianceDays_FacilityId_Date] ON [branch].[ConsumptionVarianceDays] ([FacilityId], [Date]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261122094554_ConsumptionVariance'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ConsumptionVarianceLines_ConsumptionVarianceDayId_ItemId] ON [branch].[ConsumptionVarianceLines] ([ConsumptionVarianceDayId], [ItemId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261122094554_ConsumptionVariance'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261122094554_ConsumptionVariance', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261123164023_ConsumptionVarianceIssuanceStages'
)
BEGIN
    ALTER TABLE [branch].[ConsumptionVarianceLines] ADD [IssuedSalesQty] decimal(18,4) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261123164023_ConsumptionVarianceIssuanceStages'
)
BEGIN
    ALTER TABLE [branch].[ConsumptionVarianceLines] ADD [NotIssuedQty] decimal(18,4) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261123164023_ConsumptionVarianceIssuanceStages'
)
BEGIN
    ALTER TABLE [branch].[ConsumptionVarianceLines] ADD [RequiredSalesQty] decimal(18,4) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261123164023_ConsumptionVarianceIssuanceStages'
)
BEGIN
    ALTER TABLE [branch].[ConsumptionVarianceDays] ADD [ComputedStagesHash] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261123164023_ConsumptionVarianceIssuanceStages'
)
BEGIN
    ALTER TABLE [branch].[ConsumptionVarianceDays] ADD [SalesLinesFrozenAt] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261123164023_ConsumptionVarianceIssuanceStages'
)
BEGIN
    ALTER TABLE [branch].[ConsumptionVarianceDays] ADD [SalesLinesFrozenBy] nvarchar(100) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261123164023_ConsumptionVarianceIssuanceStages'
)
BEGIN
    CREATE TABLE [branch].[ConsumptionVarianceIssuances] (
        [Id] int NOT NULL IDENTITY,
        [ConsumptionVarianceDayId] int NOT NULL,
        [StageNo] int NOT NULL,
        [Status] int NOT NULL,
        [ErpId] int NULL,
        [ReferenceNo] nvarchar(500) NULL,
        [LinesJson] nvarchar(max) NULL,
        [LinesHash] nvarchar(100) NULL,
        [CreatedAt] datetime2 NOT NULL,
        [CreatedByUserId] int NULL,
        [CreatedBy] nvarchar(100) NULL,
        [UpdatedAt] datetime2 NOT NULL,
        [AcceptedAt] datetime2 NULL,
        [AcceptedByUserId] int NULL,
        [AcceptedBy] nvarchar(100) NULL,
        CONSTRAINT [PK_ConsumptionVarianceIssuances] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ConsumptionVarianceIssuances_ConsumptionVarianceDays_ConsumptionVarianceDayId] FOREIGN KEY ([ConsumptionVarianceDayId]) REFERENCES [branch].[ConsumptionVarianceDays] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261123164023_ConsumptionVarianceIssuanceStages'
)
BEGIN
    CREATE TABLE [branch].[ConsumptionVarianceItemClosures] (
        [Id] int NOT NULL IDENTITY,
        [ConsumptionVarianceDayId] int NOT NULL,
        [ItemId] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        [UnitId] int NOT NULL,
        [UnitTitle] nvarchar(100) NOT NULL,
        [ClosedQty] decimal(18,4) NOT NULL,
        [Reason] nvarchar(500) NOT NULL,
        [ClosedByUserId] int NULL,
        [ClosedBy] nvarchar(100) NULL,
        [ClosedAt] datetime2 NOT NULL,
        [Undone] bit NOT NULL,
        [UndoneAt] datetime2 NULL,
        [UndoneByUserId] int NULL,
        [UndoneBy] nvarchar(100) NULL,
        CONSTRAINT [PK_ConsumptionVarianceItemClosures] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ConsumptionVarianceItemClosures_ConsumptionVarianceDays_ConsumptionVarianceDayId] FOREIGN KEY ([ConsumptionVarianceDayId]) REFERENCES [branch].[ConsumptionVarianceDays] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261123164023_ConsumptionVarianceIssuanceStages'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ConsumptionVarianceIssuances_ConsumptionVarianceDayId_StageNo] ON [branch].[ConsumptionVarianceIssuances] ([ConsumptionVarianceDayId], [StageNo]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261123164023_ConsumptionVarianceIssuanceStages'
)
BEGIN
    CREATE INDEX [IX_ConsumptionVarianceItemClosures_ConsumptionVarianceDayId_ItemId] ON [branch].[ConsumptionVarianceItemClosures] ([ConsumptionVarianceDayId], [ItemId]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261123164023_ConsumptionVarianceIssuanceStages'
)
BEGIN
    INSERT INTO [branch].[ConsumptionVarianceIssuances]
        ([ConsumptionVarianceDayId], [StageNo], [Status], [ErpId], [ReferenceNo], [LinesJson], [LinesHash],
         [CreatedAt], [CreatedByUserId], [CreatedBy], [UpdatedAt], [AcceptedAt], [AcceptedByUserId], [AcceptedBy])
    SELECT d.[Id], 1, d.[SalesIssuanceStatus], d.[SalesIssuanceErpId], d.[SalesIssuanceReferenceNo], d.[SalesLinesJson], d.[SalesLinesHash],
           COALESCE(d.[SalesIssuanceUpdatedAt], d.[CreatedAt]), d.[SalesIssuanceByUserId], NULL,
           COALESCE(d.[SalesIssuanceUpdatedAt], d.[UpdatedAt]), d.[SalesIssuanceAt],
           CASE WHEN d.[SalesIssuanceStatus] = 4 THEN d.[SalesIssuanceByUserId] ELSE NULL END, NULL
    FROM [branch].[ConsumptionVarianceDays] d
    WHERE d.[SalesIssuanceStatus] <> 0
      AND NOT EXISTS (SELECT 1 FROM [branch].[ConsumptionVarianceIssuances] i WHERE i.[ConsumptionVarianceDayId] = d.[Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261123164023_ConsumptionVarianceIssuanceStages'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261123164023_ConsumptionVarianceIssuanceStages', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124102206_ConsumptionVarianceErpStockBasis'
)
BEGIN
    ALTER TABLE [branch].[ConsumptionVarianceLines] ADD [ErpClosingQty] decimal(18,3) NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124102206_ConsumptionVarianceErpStockBasis'
)
BEGIN
    ALTER TABLE [branch].[ConsumptionVarianceDays] ADD [ErpStockReadAt] datetime2 NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124102206_ConsumptionVarianceErpStockBasis'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261124102206_ConsumptionVarianceErpStockBasis', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128145439_InventoryCountClasses'
)
BEGIN
    CREATE TABLE [branch].[InventoryCountClasses] (
        [FacilityId] int NOT NULL,
        [ItemId] int NOT NULL,
        [CountClass] int NOT NULL,
        [ItemName] nvarchar(300) NOT NULL,
        CONSTRAINT [PK_InventoryCountClasses] PRIMARY KEY ([FacilityId], [ItemId]),
        CONSTRAINT [CK_InventoryCountClasses_CountClass] CHECK (CountClass BETWEEN 1 AND 3)
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261128145439_InventoryCountClasses'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261128145439_InventoryCountClasses', N'10.0.11');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129132228_TransferReceiptDraftApproval'
)
BEGIN
    CREATE TABLE [branch].[TransferReceiptDrafts] (
        [IssuanceId] int NOT NULL,
        [SourceFacilityId] int NOT NULL,
        [SourceFacilityTitle] nvarchar(200) NOT NULL,
        [DestinationFacilityId] int NOT NULL,
        [DestinationFacilityTitle] nvarchar(200) NOT NULL,
        [ReferenceNo] nvarchar(100) NOT NULL,
        [OccuredOn] datetime2 NOT NULL,
        [OriginalItemsJson] nvarchar(max) NOT NULL,
        [ProposedItemsJson] nvarchar(max) NOT NULL,
        [SubmittedByUserId] int NOT NULL,
        [SubmittedBy] nvarchar(200) NOT NULL,
        [SubmittedAtUtc] datetime2 NOT NULL,
        [SubmittedByImpersonatorUserId] int NULL,
        [CreationAttempted] bit NOT NULL,
        [ApprovedByUserId] int NULL,
        [ApprovedBy] nvarchar(200) NULL,
        [ApprovedAtUtc] datetime2 NULL,
        [ReceiptId] int NULL,
        [ReceiptReferenceNo] nvarchar(100) NULL,
        CONSTRAINT [PK_TransferReceiptDrafts] PRIMARY KEY ([IssuanceId])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129132228_TransferReceiptDraftApproval'
)
BEGIN
    CREATE INDEX [IX_TransferReceiptDrafts_DestinationFacilityId_ApprovedAtUtc] ON [branch].[TransferReceiptDrafts] ([DestinationFacilityId], [ApprovedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [branch].[__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129132228_TransferReceiptDraftApproval'
)
BEGIN
    INSERT INTO [branch].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261129132228_TransferReceiptDraftApproval', N'10.0.11');
END;

COMMIT;
GO
