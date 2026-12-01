BEGIN TRANSACTION;
CREATE TABLE [Categories] (
    [Id] int NOT NULL IDENTITY,
    [Code] nvarchar(64) NOT NULL,
    [Name] nvarchar(200) NOT NULL,
    [ParentId] int NULL,
    [IsActive] bit NOT NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [PK_Categories] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_Categories_Categories_ParentId] FOREIGN KEY ([ParentId]) REFERENCES [Categories] ([Id]) ON DELETE NO ACTION
);

CREATE TABLE [Product] (
    [Id] int NOT NULL IDENTITY,
    [SupplierId] int NOT NULL,
    [CategoryId] int NOT NULL,
    [Name] nvarchar(200) NOT NULL,
    [Description] nvarchar(2000) NOT NULL,
    [Price] decimal(18,2) NOT NULL,
    [StockQuantity] int NOT NULL,
    [WarrantyDurationMonths] int NOT NULL,
    [Status] int NOT NULL,
    [ModerationStatus] int NOT NULL,
    [SuspensionReason] nvarchar(max) NULL,
    [SuspendedAt] datetime2 NULL,
    [CreatedAt] datetime2 NOT NULL,
    [UpdatedAt] datetime2 NULL,
    CONSTRAINT [PK_Product] PRIMARY KEY ([Id])
);

CREATE TABLE [ProductImage] (
    [Id] int NOT NULL IDENTITY,
    [ProductId] int NOT NULL,
    [StorageKey] nvarchar(max) NOT NULL,
    [IsPrimary] bit NOT NULL,
    [DisplayOrder] int NOT NULL,
    [ModerationStatus] int NOT NULL,
    [RejectionReason] nvarchar(max) NULL,
    CONSTRAINT [PK_ProductImage] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_ProductImage_Product_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Product] ([Id]) ON DELETE NO ACTION
);

CREATE TABLE [ProductSpecification] (
    [Id] int NOT NULL IDENTITY,
    [ProductId] int NOT NULL,
    [Key] nvarchar(100) NOT NULL,
    [Value] nvarchar(500) NOT NULL,
    CONSTRAINT [PK_ProductSpecification] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_ProductSpecification_Product_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Product] ([Id]) ON DELETE NO ACTION
);

CREATE UNIQUE INDEX [IX_Categories_Code] ON [Categories] ([Code]);

CREATE INDEX [IX_Categories_ParentId] ON [Categories] ([ParentId]);

CREATE INDEX [IX_ProductImage_ProductId] ON [ProductImage] ([ProductId]);

CREATE INDEX [IX_ProductSpecification_ProductId] ON [ProductSpecification] ([ProductId]);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261201000200_AddCategoryAndProductManagement', N'10.0.15');

COMMIT;
GO
