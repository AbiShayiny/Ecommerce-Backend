BEGIN TRANSACTION;
CREATE TABLE [dbo].[SupplierApprovalAudits] (
    [Id] uniqueidentifier NOT NULL,
    [SupplierId] int NOT NULL,
    [ActorUserId] uniqueidentifier NOT NULL,
    [PreviousStatus] int NOT NULL,
    [NewStatus] int NOT NULL,
    [OccurredAtUtc] datetimeoffset NOT NULL,
    CONSTRAINT [PK_SupplierApprovalAudits] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_SupplierApprovalAudits_AspNetUsers_ActorUserId] FOREIGN KEY ([ActorUserId]) REFERENCES [AspNetUsers] ([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_SupplierApprovalAudits_Suppliers_SupplierId] FOREIGN KEY ([SupplierId]) REFERENCES [Suppliers] ([Id]) ON DELETE NO ACTION
);

CREATE INDEX [IX_SupplierApprovalAudits_ActorUserId] ON [dbo].[SupplierApprovalAudits] ([ActorUserId]);

CREATE INDEX [IX_SupplierApprovalAudits_SupplierId] ON [dbo].[SupplierApprovalAudits] ([SupplierId]);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261201070055_AddSupplierApprovalAudit', N'10.0.15');

COMMIT;
GO
