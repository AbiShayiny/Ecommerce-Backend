BEGIN TRANSACTION;
DROP INDEX [IX_Orders_BuyerUserId] ON [dbo].[Orders];

ALTER TABLE [dbo].[Orders] ADD [CheckoutKey] uniqueidentifier NULL;
GO

CREATE TABLE [dbo].[Carts] (
    [BuyerUserId] uniqueidentifier NOT NULL,
    CONSTRAINT [PK_Carts] PRIMARY KEY ([BuyerUserId]),
    CONSTRAINT [FK_Carts_AspNetUsers_BuyerUserId] FOREIGN KEY ([BuyerUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION
);

CREATE TABLE [dbo].[OrderItems] (
    [OrderId] uniqueidentifier NOT NULL,
    [ProductId] int NOT NULL,
    [ProductName] nvarchar(200) NOT NULL,
    [Quantity] int NOT NULL,
    [UnitPrice] decimal(18,2) NOT NULL,
    [LineTotal] decimal(18,2) NOT NULL,
    CONSTRAINT [PK_OrderItems] PRIMARY KEY ([OrderId], [ProductId]),
    CONSTRAINT [CK_OrderItems_PositiveQuantity] CHECK ([Quantity] > 0),
    CONSTRAINT [FK_OrderItems_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [dbo].[Orders] ([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_OrderItems_Product_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Product] ([Id]) ON DELETE NO ACTION
);

CREATE TABLE [dbo].[CartItems] (
    [BuyerUserId] uniqueidentifier NOT NULL,
    [ProductId] int NOT NULL,
    [Quantity] int NOT NULL,
    CONSTRAINT [PK_CartItems] PRIMARY KEY ([BuyerUserId], [ProductId]),
    CONSTRAINT [CK_CartItems_PositiveQuantity] CHECK ([Quantity] > 0),
    CONSTRAINT [FK_CartItems_Carts_BuyerUserId] FOREIGN KEY ([BuyerUserId]) REFERENCES [dbo].[Carts] ([BuyerUserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CartItems_Product_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Product] ([Id]) ON DELETE NO ACTION
);

CREATE UNIQUE INDEX [IX_Orders_BuyerUserId_CheckoutKey_SupplierId] ON [dbo].[Orders] ([BuyerUserId], [CheckoutKey], [SupplierId]) WHERE [CheckoutKey] IS NOT NULL;

CREATE INDEX [IX_CartItems_ProductId] ON [dbo].[CartItems] ([ProductId]);

CREATE INDEX [IX_OrderItems_ProductId] ON [dbo].[OrderItems] ([ProductId]);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261201000300_AddCartAndCheckoutManagement', N'10.0.15');

COMMIT;
GO
