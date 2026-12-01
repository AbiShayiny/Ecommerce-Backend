BEGIN TRANSACTION;
CREATE TABLE [dbo].[ProductModerationAudits] (
    [Id] uniqueidentifier NOT NULL,
    [ProductId] int NOT NULL,
    [ActorUserId] uniqueidentifier NOT NULL,
    [PreviousStatus] int NOT NULL,
    [NewStatus] int NOT NULL,
    [Reason] nvarchar(max) NULL,
    [OccurredAtUtc] datetimeoffset NOT NULL,
    CONSTRAINT [PK_ProductModerationAudits] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_ProductModerationAudits_AspNetUsers_ActorUserId] FOREIGN KEY ([ActorUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_ProductModerationAudits_Product_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Product] ([Id]) ON DELETE NO ACTION
);

CREATE INDEX [IX_ProductModerationAudits_ActorUserId] ON [dbo].[ProductModerationAudits] ([ActorUserId]);

CREATE INDEX [IX_ProductModerationAudits_ProductId] ON [dbo].[ProductModerationAudits] ([ProductId]);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261201072724_AddProductModerationAudit', N'10.0.15');

COMMIT;
GO
