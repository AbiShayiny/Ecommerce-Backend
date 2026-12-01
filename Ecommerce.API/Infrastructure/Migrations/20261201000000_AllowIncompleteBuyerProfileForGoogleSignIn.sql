BEGIN TRANSACTION;
DECLARE @var nvarchar(max);
SELECT @var = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Buyers]') AND [c].[name] = N'FullName');
IF @var IS NOT NULL EXEC(N'ALTER TABLE [Buyers] DROP CONSTRAINT ' + @var + ';');
ALTER TABLE [Buyers] ALTER COLUMN [FullName] nvarchar(max) NULL;

DECLARE @var1 nvarchar(max);
SELECT @var1 = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Buyers]') AND [c].[name] = N'Phone');
IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [Buyers] DROP CONSTRAINT ' + @var1 + ';');
ALTER TABLE [Buyers] ALTER COLUMN [Phone] nvarchar(max) NULL;

DECLARE @var2 nvarchar(max);
SELECT @var2 = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Buyers]') AND [c].[name] = N'Address');
IF @var2 IS NOT NULL EXEC(N'ALTER TABLE [Buyers] DROP CONSTRAINT ' + @var2 + ';');
ALTER TABLE [Buyers] ALTER COLUMN [Address] nvarchar(max) NULL;

DECLARE @var3 nvarchar(max);
SELECT @var3 = QUOTENAME([d].[name])
FROM [sys].[default_constraints] [d]
INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
WHERE ([d].[parent_object_id] = OBJECT_ID(N'[Buyers]') AND [c].[name] = N'District');
IF @var3 IS NOT NULL EXEC(N'ALTER TABLE [Buyers] DROP CONSTRAINT ' + @var3 + ';');
ALTER TABLE [Buyers] ALTER COLUMN [District] nvarchar(max) NULL;

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261201000000_AllowIncompleteBuyerProfileForGoogleSignIn', N'10.0.15');

COMMIT;
GO
