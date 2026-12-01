BEGIN TRANSACTION;
CREATE TABLE [dbo].[Orders] (
    [Id] uniqueidentifier NOT NULL,
    [BuyerUserId] uniqueidentifier NOT NULL,
    [SupplierId] int NOT NULL,
    [Total] decimal(18,2) NOT NULL,
    [Currency] varchar(3) NOT NULL,
    [PaymentMethod] int NOT NULL,
    [PaymentState] int NOT NULL,
    CONSTRAINT [PK_Orders] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_Orders_AspNetUsers_BuyerUserId] FOREIGN KEY ([BuyerUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_Orders_Suppliers_SupplierId] FOREIGN KEY ([SupplierId]) REFERENCES [dbo].[Suppliers] ([Id]) ON DELETE NO ACTION
);

CREATE TABLE [dbo].[Payments] (
    [OrderId] uniqueidentifier NOT NULL,
    [Method] int NOT NULL,
    [AmountDue] decimal(18,2) NOT NULL,
    [Status] int NOT NULL,
    [TransactionReference] nvarchar(max) NULL,
    [ConfirmedBySupplierUserId] uniqueidentifier NULL,
    [ConfirmedAtUtc] datetimeoffset NULL,
    CONSTRAINT [PK_Payments] PRIMARY KEY ([OrderId]),
    CONSTRAINT [FK_Payments_AspNetUsers_ConfirmedBySupplierUserId] FOREIGN KEY ([ConfirmedBySupplierUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_Payments_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [dbo].[Orders] ([Id]) ON DELETE NO ACTION
);

CREATE INDEX [IX_Orders_BuyerUserId] ON [dbo].[Orders] ([BuyerUserId]);

CREATE INDEX [IX_Orders_SupplierId] ON [dbo].[Orders] ([SupplierId]);

CREATE INDEX [IX_Payments_ConfirmedBySupplierUserId] ON [dbo].[Payments] ([ConfirmedBySupplierUserId]);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261201000100_AddOrderAndPaymentManagement', N'10.0.15');

COMMIT;
GO
