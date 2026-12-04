using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
{
    /// <summary>Forward-only reconciliation from legacy singular Supplier tables to develop's canonical plural tables.</summary>
    public partial class SupplierDevelopSchemaReconciliation : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
            """
            SET XACT_ABORT ON;
            IF @@TRANCOUNT = 0 OR XACT_STATE() <> 1
                THROW 51000, 'Supplier schema reconciliation requires an active transaction.', 1;
            IF OBJECT_ID(N'dbo.Suppliers', N'U') IS NULL OR OBJECT_ID(N'dbo.Categories', N'U') IS NULL
               OR OBJECT_ID(N'dbo.Supplier', N'U') IS NULL OR OBJECT_ID(N'dbo.Category', N'U') IS NULL
                THROW 51001, 'Canonical or legacy Supplier/Category tables are missing; reconciliation stopped.', 1;
            IF OBJECT_ID(N'dbo.SupplierIdentityDocument', N'U') IS NULL
               OR OBJECT_ID(N'dbo.SupplierIdentityDocumentScanJob', N'U') IS NULL
               OR OBJECT_ID(N'dbo.SupplierRegistrationOperation', N'U') IS NULL
               OR OBJECT_ID(N'dbo.SupplierRegistrationOperationDocument', N'U') IS NULL
               OR OBJECT_ID(N'dbo.SupplierReviewHistory', N'U') IS NULL
               OR OBJECT_ID(N'dbo.SupplierIdentityDocumentAccessAudit', N'U') IS NULL
               OR OBJECT_ID(N'dbo.SupplierIdentityDocumentHistory', N'U') IS NULL
               OR OBJECT_ID(N'dbo.SupplierReapplicationHistory', N'U') IS NULL
                THROW 51002, 'Supplier document or history tables are missing; reconciliation stopped.', 1;

            IF COL_LENGTH(N'dbo.Suppliers', N'BusinessRegistrationNumber') IS NULL ALTER TABLE dbo.Suppliers ADD BusinessRegistrationNumber nvarchar(50) NULL;
            IF COL_LENGTH(N'dbo.Suppliers', N'BusinessType') IS NULL ALTER TABLE dbo.Suppliers ADD BusinessType nvarchar(max) NULL;
            IF COL_LENGTH(N'dbo.Suppliers', N'BusinessOfficialMail') IS NULL ALTER TABLE dbo.Suppliers ADD BusinessOfficialMail nvarchar(max) NULL;
            IF COL_LENGTH(N'dbo.Suppliers', N'CompanyDescription') IS NULL ALTER TABLE dbo.Suppliers ADD CompanyDescription nvarchar(max) NULL;
            IF COL_LENGTH(N'dbo.Suppliers', N'CityOrTown') IS NULL ALTER TABLE dbo.Suppliers ADD CityOrTown nvarchar(max) NULL;
            IF COL_LENGTH(N'dbo.Suppliers', N'OwnerResidentialAddress') IS NULL ALTER TABLE dbo.Suppliers ADD OwnerResidentialAddress nvarchar(max) NULL;
            IF COL_LENGTH(N'dbo.Suppliers', N'OwnerNicNumber') IS NULL ALTER TABLE dbo.Suppliers ADD OwnerNicNumber nvarchar(max) NULL;
            IF COL_LENGTH(N'dbo.Suppliers', N'OwnerMobileNumber') IS NULL ALTER TABLE dbo.Suppliers ADD OwnerMobileNumber nvarchar(max) NULL;
            IF COL_LENGTH(N'dbo.Suppliers', N'RejectionReason') IS NULL ALTER TABLE dbo.Suppliers ADD RejectionReason nvarchar(1000) NULL;
            IF COL_LENGTH(N'dbo.Suppliers', N'RowVersion') IS NULL ALTER TABLE dbo.Suppliers ADD RowVersion rowversion NOT NULL;
            IF COL_LENGTH(N'dbo.Categories', N'Description') IS NULL ALTER TABLE dbo.Categories ADD Description nvarchar(max) NULL;
            IF COL_LENGTH(N'dbo.SupplierReviewHistory', N'SupplierApprovalAuditId') IS NULL ALTER TABLE dbo.SupplierReviewHistory ADD SupplierApprovalAuditId uniqueidentifier NULL;
            """);
            migrationBuilder.Sql(
            """
            IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Suppliers') AND name = N'CK_Suppliers_RejectionReason_ApprovalStatus')
                ALTER TABLE dbo.Suppliers WITH CHECK ADD CONSTRAINT CK_Suppliers_RejectionReason_ApprovalStatus
                CHECK (RejectionReason IS NULL OR (ApprovalStatus = 3 AND LEN(LTRIM(RTRIM(RejectionReason))) > 0));
            IF EXISTS (SELECT 1 FROM dbo.SupplierReviewHistory WHERE NOT
                ((PreviousApprovalStatus = 1 AND ResultingApprovalStatus = 2 AND RejectionReason IS NULL)
                 OR (PreviousApprovalStatus = 1 AND ResultingApprovalStatus = 3 AND RejectionReason IS NOT NULL
                     AND LEN(LTRIM(RTRIM(RejectionReason))) > 0)))
                THROW 51003, 'Review history has a transition outside the approved policy; manual review is required.', 1;
            IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.SupplierReviewHistory') AND name = N'CK_SupplierReviewHistory_ValidTransition')
                ALTER TABLE dbo.SupplierReviewHistory DROP CONSTRAINT CK_SupplierReviewHistory_ValidTransition;
            ALTER TABLE dbo.SupplierReviewHistory WITH CHECK ADD CONSTRAINT CK_SupplierReviewHistory_ValidTransition
            CHECK ((PreviousApprovalStatus = 1 AND ResultingApprovalStatus = 2 AND RejectionReason IS NULL)
                OR (PreviousApprovalStatus = 1 AND ResultingApprovalStatus = 3 AND RejectionReason IS NOT NULL
                    AND LEN(LTRIM(RTRIM(RejectionReason))) > 0));

            IF EXISTS (SELECT 1 FROM dbo.Categories GROUP BY Name COLLATE Latin1_General_100_CI_AS_SC HAVING COUNT_BIG(*) > 1)
                THROW 51004, 'Canonical category names collide under the required collation.', 1;
            ALTER TABLE dbo.Categories ALTER COLUMN Name nvarchar(200) COLLATE Latin1_General_100_CI_AS_SC NOT NULL;
            IF NOT EXISTS (SELECT 1 FROM sys.default_constraints dc JOIN sys.columns c ON c.object_id=dc.parent_object_id AND c.column_id=dc.parent_column_id WHERE dc.parent_object_id=OBJECT_ID(N'dbo.Categories') AND c.name=N'IsActive')
                ALTER TABLE dbo.Categories ADD CONSTRAINT DF_Categories_IsActive DEFAULT (CONVERT(bit,1)) FOR IsActive;

            DECLARE @ElectronicsByCode int = NULL, @ElectronicsByName int = NULL, @ElectronicsId int = NULL;
            SELECT @ElectronicsByCode=Id FROM dbo.Categories WHERE Code COLLATE Latin1_General_100_CI_AS_SC=N'electronics';
            SELECT @ElectronicsByName=Id FROM dbo.Categories WHERE Name COLLATE Latin1_General_100_CI_AS_SC=N'Electronics';
            IF @ElectronicsByCode IS NOT NULL AND @ElectronicsByName IS NOT NULL AND @ElectronicsByCode<>@ElectronicsByName
                THROW 51005, 'Electronics name and code identify different categories.', 1;
            IF @ElectronicsByCode IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.Categories WHERE Id=@ElectronicsByCode AND Name COLLATE Latin1_General_100_CI_AS_SC<>N'Electronics')
                THROW 51006, 'The reserved Electronics code belongs to another category.', 1;
            SET @ElectronicsId=COALESCE(@ElectronicsByCode,@ElectronicsByName);
            IF @ElectronicsId IS NULL
            BEGIN
                INSERT dbo.Categories(Code,Name,Description,ParentId,IsActive) VALUES(N'electronics',N'Electronics',NULL,NULL,1);
                SET @ElectronicsId=CONVERT(int,SCOPE_IDENTITY());
            END
            ELSE
            BEGIN
                IF EXISTS (SELECT 1 FROM dbo.Categories WHERE Id=@ElectronicsId AND IsActive=0)
                    THROW 51007, 'Electronics is inactive; manual correction is required.', 1;
                IF NOT EXISTS (SELECT 1 FROM dbo.Categories WHERE Id=@ElectronicsId AND Code=N'electronics')
                BEGIN
                    IF EXISTS (SELECT 1 FROM dbo.Categories WHERE Code=N'electronics')
                        THROW 51008, 'The Electronics code cannot be assigned without a conflict.', 1;
                    UPDATE dbo.Categories SET Code=N'electronics' WHERE Id=@ElectronicsId;
                END;
                UPDATE dbo.Categories SET ParentId=NULL WHERE Id=@ElectronicsId AND ParentId IS NOT NULL;
            END;
            UPDATE dbo.Categories SET ParentId=@ElectronicsId WHERE ParentId IS NULL AND Id<>@ElectronicsId;IF EXISTS (SELECT 1 FROM dbo.Supplier WHERE BusinessAddress IS NULL)
                THROW 51009, 'A legacy Supplier is missing its business address; manual reconciliation is required.', 1;
            IF EXISTS (
                SELECT 1 FROM dbo.Supplier s JOIN dbo.Suppliers t ON t.ApplicationUserId=s.ApplicationUserId
                WHERE t.ApprovalStatus<>s.ApprovalStatus
                   OR (NULLIF(LTRIM(RTRIM(t.BusinessName)),N'') IS NOT NULL AND CONVERT(varbinary(max),t.BusinessName)<>CONVERT(varbinary(max),s.BusinessName))
                   OR (NULLIF(LTRIM(RTRIM(t.OwnerContactName)),N'') IS NOT NULL AND CONVERT(varbinary(max),t.OwnerContactName)<>CONVERT(varbinary(max),s.OwnerContactName))
                   OR (NULLIF(LTRIM(RTRIM(t.Phone)),N'') IS NOT NULL AND CONVERT(varbinary(max),t.Phone)<>CONVERT(varbinary(max),s.Phone))
                   OR (NULLIF(LTRIM(RTRIM(t.District)),N'') IS NOT NULL AND CONVERT(varbinary(max),t.District)<>CONVERT(varbinary(max),s.District))
                   OR (NULLIF(LTRIM(RTRIM(t.Address)),N'') IS NOT NULL AND CONVERT(varbinary(max),t.Address)<>CONVERT(varbinary(max),s.BusinessAddress))
                   OR (t.BusinessRegistrationNumber IS NOT NULL AND s.BusinessRegistrationNumber IS NOT NULL AND CONVERT(varbinary(max),t.BusinessRegistrationNumber)<>CONVERT(varbinary(max),s.BusinessRegistrationNumber))
                   OR (t.BusinessType IS NOT NULL AND s.BusinessType IS NOT NULL AND CONVERT(varbinary(max),t.BusinessType)<>CONVERT(varbinary(max),s.BusinessType))
                   OR (t.BusinessOfficialMail IS NOT NULL AND s.BusinessOfficialMail IS NOT NULL AND CONVERT(varbinary(max),t.BusinessOfficialMail)<>CONVERT(varbinary(max),s.BusinessOfficialMail))
                   OR (t.CompanyDescription IS NOT NULL AND s.CompanyDescription IS NOT NULL AND CONVERT(varbinary(max),t.CompanyDescription)<>CONVERT(varbinary(max),s.CompanyDescription))
                   OR (t.CityOrTown IS NOT NULL AND s.CityOrTown IS NOT NULL AND CONVERT(varbinary(max),t.CityOrTown)<>CONVERT(varbinary(max),s.CityOrTown))
                   OR (t.OwnerResidentialAddress IS NOT NULL AND s.OwnerResidentialAddress IS NOT NULL AND CONVERT(varbinary(max),t.OwnerResidentialAddress)<>CONVERT(varbinary(max),s.OwnerResidentialAddress))
                   OR (t.OwnerNicNumber IS NOT NULL AND s.OwnerNicNumber IS NOT NULL AND CONVERT(varbinary(max),t.OwnerNicNumber)<>CONVERT(varbinary(max),s.OwnerNicNumber))
                   OR (t.OwnerMobileNumber IS NOT NULL AND s.OwnerMobileNumber IS NOT NULL AND CONVERT(varbinary(max),t.OwnerMobileNumber)<>CONVERT(varbinary(max),s.OwnerMobileNumber))
                   OR (t.RejectionReason IS NOT NULL AND s.RejectionReason IS NOT NULL AND CONVERT(varbinary(max),t.RejectionReason)<>CONVERT(varbinary(max),s.RejectionReason)))
                THROW 51010, 'A canonical and legacy Supplier account has conflicting profile or approval data.', 1;
            IF EXISTS (SELECT 1 FROM dbo.Supplier s JOIN dbo.Suppliers t ON t.BusinessRegistrationNumber=s.BusinessRegistrationNumber AND t.ApplicationUserId<>s.ApplicationUserId WHERE s.BusinessRegistrationNumber IS NOT NULL)
                THROW 51011, 'A legacy business registration number belongs to a different canonical Supplier.', 1;
            IF EXISTS (SELECT 1 FROM dbo.Supplier WHERE RejectionReason IS NOT NULL AND (ApprovalStatus<>3 OR LEN(LTRIM(RTRIM(RejectionReason)))=0))
                THROW 51012, 'Legacy rejection data violates the current approval contract.', 1;
            IF EXISTS (SELECT 1 FROM dbo.Suppliers WHERE BusinessRegistrationNumber IS NOT NULL GROUP BY BusinessRegistrationNumber HAVING COUNT_BIG(*)>1)
                THROW 51013, 'Canonical business registration numbers are not unique.', 1;

            BEGIN TRY
                SET IDENTITY_INSERT dbo.Suppliers ON;
                INSERT dbo.Suppliers
                    (Id,BusinessName,OwnerContactName,ApplicationUserId,Phone,District,ApprovalStatus,Address,
                     BusinessRegistrationNumber,BusinessType,BusinessOfficialMail,CompanyDescription,CityOrTown,
                     OwnerResidentialAddress,OwnerNicNumber,OwnerMobileNumber,RejectionReason)
                SELECT s.Id,s.BusinessName,s.OwnerContactName,s.ApplicationUserId,s.Phone,s.District,s.ApprovalStatus,s.BusinessAddress,
                       s.BusinessRegistrationNumber,s.BusinessType,s.BusinessOfficialMail,s.CompanyDescription,s.CityOrTown,
                       s.OwnerResidentialAddress,s.OwnerNicNumber,s.OwnerMobileNumber,s.RejectionReason
                FROM dbo.Supplier s
                WHERE NOT EXISTS (SELECT 1 FROM dbo.Suppliers t WHERE t.ApplicationUserId=s.ApplicationUserId)
                  AND NOT EXISTS (SELECT 1 FROM dbo.Suppliers t WHERE t.Id=s.Id);
                SET IDENTITY_INSERT dbo.Suppliers OFF;
            END TRY
            BEGIN CATCH
                SET IDENTITY_INSERT dbo.Suppliers OFF;
                THROW;
            END CATCH;

            INSERT dbo.Suppliers
                (BusinessName,OwnerContactName,ApplicationUserId,Phone,District,ApprovalStatus,Address,
                 BusinessRegistrationNumber,BusinessType,BusinessOfficialMail,CompanyDescription,CityOrTown,
                 OwnerResidentialAddress,OwnerNicNumber,OwnerMobileNumber,RejectionReason)
            SELECT s.BusinessName,s.OwnerContactName,s.ApplicationUserId,s.Phone,s.District,s.ApprovalStatus,s.BusinessAddress,
                   s.BusinessRegistrationNumber,s.BusinessType,s.BusinessOfficialMail,s.CompanyDescription,s.CityOrTown,
                   s.OwnerResidentialAddress,s.OwnerNicNumber,s.OwnerMobileNumber,s.RejectionReason
            FROM dbo.Supplier s
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Suppliers t WHERE t.ApplicationUserId=s.ApplicationUserId);

            UPDATE t SET
                BusinessName=CASE WHEN NULLIF(LTRIM(RTRIM(t.BusinessName)),N'') IS NULL THEN s.BusinessName ELSE t.BusinessName END,
                OwnerContactName=CASE WHEN NULLIF(LTRIM(RTRIM(t.OwnerContactName)),N'') IS NULL THEN s.OwnerContactName ELSE t.OwnerContactName END,
                Phone=CASE WHEN NULLIF(LTRIM(RTRIM(t.Phone)),N'') IS NULL THEN s.Phone ELSE t.Phone END,
                District=CASE WHEN NULLIF(LTRIM(RTRIM(t.District)),N'') IS NULL THEN s.District ELSE t.District END,
                Address=CASE WHEN NULLIF(LTRIM(RTRIM(t.Address)),N'') IS NULL THEN s.BusinessAddress ELSE t.Address END,
                BusinessRegistrationNumber=COALESCE(t.BusinessRegistrationNumber,s.BusinessRegistrationNumber),
                BusinessType=COALESCE(t.BusinessType,s.BusinessType),
                BusinessOfficialMail=COALESCE(t.BusinessOfficialMail,s.BusinessOfficialMail),
                CompanyDescription=COALESCE(t.CompanyDescription,s.CompanyDescription),
                CityOrTown=COALESCE(t.CityOrTown,s.CityOrTown),
                OwnerResidentialAddress=COALESCE(t.OwnerResidentialAddress,s.OwnerResidentialAddress),
                OwnerNicNumber=COALESCE(t.OwnerNicNumber,s.OwnerNicNumber),
                OwnerMobileNumber=COALESCE(t.OwnerMobileNumber,s.OwnerMobileNumber),
                RejectionReason=COALESCE(t.RejectionReason,s.RejectionReason)
            FROM dbo.Suppliers t JOIN dbo.Supplier s ON s.ApplicationUserId=t.ApplicationUserId;

            CREATE TABLE #SupplierMap (LegacyId int NOT NULL PRIMARY KEY, CanonicalId int NOT NULL UNIQUE);
            INSERT #SupplierMap(LegacyId,CanonicalId)
            SELECT s.Id,t.Id FROM dbo.Supplier s JOIN dbo.Suppliers t ON t.ApplicationUserId=s.ApplicationUserId;
            IF (SELECT COUNT_BIG(*) FROM #SupplierMap)<>(SELECT COUNT_BIG(*) FROM dbo.Supplier)
                THROW 51014, 'A legacy Supplier did not map to exactly one canonical record.', 1;CREATE TABLE #CategoryMap (LegacyId int NOT NULL PRIMARY KEY, CanonicalId int NOT NULL UNIQUE);
            IF EXISTS (SELECT 1 FROM dbo.Category WHERE Name COLLATE Latin1_General_100_CI_AS_SC=N'Electronics' AND ParentCategoryId IS NOT NULL)
                THROW 51015, 'Legacy Electronics is nested; manual category reconciliation is required.', 1;
            DECLARE @LegacyCategoryId int, @CanonicalCategoryId int, @LegacyCategoryName nvarchar(200),
                    @LegacyCategoryDescription nvarchar(max), @LegacyCategoryActive bit, @DesiredParentId int,
                    @ExistingParentId int, @LegacyCategoryCode nvarchar(64);
            WHILE EXISTS (SELECT 1 FROM dbo.Category s WHERE NOT EXISTS (SELECT 1 FROM #CategoryMap m WHERE m.LegacyId=s.Id))
            BEGIN
                SET @LegacyCategoryId=NULL; SET @CanonicalCategoryId=NULL; SET @ExistingParentId=NULL; SET @DesiredParentId=NULL;
                SELECT TOP (1) @LegacyCategoryId=s.Id,@LegacyCategoryName=s.Name,
                    @LegacyCategoryDescription=s.Description,@LegacyCategoryActive=s.IsActive,
                    @DesiredParentId=CASE WHEN s.ParentCategoryId IS NULL AND s.Name COLLATE Latin1_General_100_CI_AS_SC=N'Electronics'
                                          THEN NULL WHEN s.ParentCategoryId IS NULL THEN @ElectronicsId ELSE p.CanonicalId END
                FROM dbo.Category s LEFT JOIN #CategoryMap p ON p.LegacyId=s.ParentCategoryId
                WHERE NOT EXISTS (SELECT 1 FROM #CategoryMap m WHERE m.LegacyId=s.Id)
                  AND (s.ParentCategoryId IS NULL OR p.CanonicalId IS NOT NULL)
                ORDER BY CASE WHEN s.ParentCategoryId IS NULL THEN 0 ELSE 1 END,s.Id;
                IF @LegacyCategoryId IS NULL THROW 51016, 'Legacy Category hierarchy contains a cycle or unmappable parent.', 1;

                SELECT @CanonicalCategoryId=Id,@ExistingParentId=ParentId
                FROM dbo.Categories WHERE Name COLLATE Latin1_General_100_CI_AS_SC=@LegacyCategoryName COLLATE Latin1_General_100_CI_AS_SC;
                IF @CanonicalCategoryId IS NOT NULL
                BEGIN
                    IF ISNULL(@ExistingParentId,-1)<>ISNULL(@DesiredParentId,-1)
                        THROW 51017, 'A Category name already exists under a different canonical parent.', 1;
                    IF EXISTS (SELECT 1 FROM dbo.Categories WHERE Id=@CanonicalCategoryId AND IsActive<>@LegacyCategoryActive)
                        THROW 51018, 'Matching Categories have conflicting activity states.', 1;
                    IF EXISTS (SELECT 1 FROM dbo.Categories WHERE Id=@CanonicalCategoryId AND Description IS NOT NULL
                               AND @LegacyCategoryDescription IS NOT NULL
                               AND CONVERT(varbinary(max),Description)<>CONVERT(varbinary(max),@LegacyCategoryDescription))
                        THROW 51019, 'Matching Categories have conflicting descriptions.', 1;
                    UPDATE dbo.Categories SET Description=COALESCE(Description,@LegacyCategoryDescription) WHERE Id=@CanonicalCategoryId;
                END
                ELSE
                BEGIN
                    SET @LegacyCategoryCode=N'legacy-'+CONVERT(nvarchar(11),@LegacyCategoryId);
                    IF EXISTS (SELECT 1 FROM dbo.Categories WHERE Code=@LegacyCategoryCode)
                        THROW 51020, 'Generated legacy Category code conflicts with an existing code.', 1;
                    INSERT dbo.Categories(Code,Name,Description,ParentId,IsActive)
                    VALUES(@LegacyCategoryCode,@LegacyCategoryName,@LegacyCategoryDescription,@DesiredParentId,@LegacyCategoryActive);
                    SET @CanonicalCategoryId=CONVERT(int,SCOPE_IDENTITY());
                END;
                INSERT #CategoryMap(LegacyId,CanonicalId) VALUES(@LegacyCategoryId,@CanonicalCategoryId);
            END;

            -- Drop every constraint pointing at either legacy principal, without touching develop FKs.
            DECLARE @DropLegacyFks nvarchar(max)=N'';
            SELECT @DropLegacyFks += N'ALTER TABLE '+QUOTENAME(OBJECT_SCHEMA_NAME(parent_object_id))+N'.'+QUOTENAME(OBJECT_NAME(parent_object_id))+
                N' DROP CONSTRAINT '+QUOTENAME(name)+N';'
            FROM sys.foreign_keys
            WHERE referenced_object_id IN (OBJECT_ID(N'dbo.Supplier'),OBJECT_ID(N'dbo.Category'));
            IF LEN(@DropLegacyFks)>0 EXEC sys.sp_executesql @DropLegacyFks;

            IF EXISTS (SELECT 1 FROM dbo.SupplierCategory c LEFT JOIN #SupplierMap s ON s.LegacyId=c.SupplierId WHERE s.LegacyId IS NULL)
             OR EXISTS (SELECT 1 FROM dbo.SupplierCategory c LEFT JOIN #CategoryMap k ON k.LegacyId=c.CategoryId WHERE k.LegacyId IS NULL)
                THROW 51021, 'Supplier category association IDs could not be mapped.', 1;
            IF EXISTS (SELECT 1 FROM dbo.SupplierIdentityDocument c LEFT JOIN #SupplierMap m ON m.LegacyId=c.SupplierId WHERE m.LegacyId IS NULL)
             OR EXISTS (SELECT 1 FROM dbo.SupplierReviewHistory c LEFT JOIN #SupplierMap m ON m.LegacyId=c.SupplierId WHERE m.LegacyId IS NULL)
             OR EXISTS (SELECT 1 FROM dbo.SupplierIdentityDocumentAccessAudit c LEFT JOIN #SupplierMap m ON m.LegacyId=c.SupplierId WHERE m.LegacyId IS NULL)
             OR EXISTS (SELECT 1 FROM dbo.SupplierIdentityDocumentHistory c LEFT JOIN #SupplierMap m ON m.LegacyId=c.SupplierId WHERE m.LegacyId IS NULL)
             OR EXISTS (SELECT 1 FROM dbo.SupplierReapplicationHistory c LEFT JOIN #SupplierMap m ON m.LegacyId=c.SupplierId WHERE m.LegacyId IS NULL)
             OR EXISTS (SELECT 1 FROM dbo.SupplierRegistrationOperation c LEFT JOIN #SupplierMap m ON m.LegacyId=c.SupplierId WHERE c.SupplierId IS NOT NULL AND m.LegacyId IS NULL)
                THROW 51022, 'Supplier documents, operations, or history IDs could not be mapped.', 1;UPDATE c SET SupplierId=m.CanonicalId FROM dbo.SupplierCategory c JOIN #SupplierMap m ON m.LegacyId=c.SupplierId;
            UPDATE c SET CategoryId=m.CanonicalId FROM dbo.SupplierCategory c JOIN #CategoryMap m ON m.LegacyId=c.CategoryId;
            UPDATE c SET SupplierId=m.CanonicalId FROM dbo.SupplierIdentityDocument c JOIN #SupplierMap m ON m.LegacyId=c.SupplierId;
            UPDATE c SET SupplierId=m.CanonicalId FROM dbo.SupplierRegistrationOperation c JOIN #SupplierMap m ON m.LegacyId=c.SupplierId;
            UPDATE c SET SupplierId=m.CanonicalId FROM dbo.SupplierReviewHistory c JOIN #SupplierMap m ON m.LegacyId=c.SupplierId;
            UPDATE c SET SupplierId=m.CanonicalId FROM dbo.SupplierIdentityDocumentAccessAudit c JOIN #SupplierMap m ON m.LegacyId=c.SupplierId;
            UPDATE c SET SupplierId=m.CanonicalId FROM dbo.SupplierIdentityDocumentHistory c JOIN #SupplierMap m ON m.LegacyId=c.SupplierId;
            UPDATE c SET SupplierId=m.CanonicalId FROM dbo.SupplierReapplicationHistory c JOIN #SupplierMap m ON m.LegacyId=c.SupplierId;

            IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.SupplierCategory') AND name=N'FK_SupplierCategory_Suppliers_SupplierId')
                ALTER TABLE dbo.SupplierCategory WITH CHECK ADD CONSTRAINT FK_SupplierCategory_Suppliers_SupplierId FOREIGN KEY(SupplierId) REFERENCES dbo.Suppliers(Id) ON DELETE NO ACTION;
            IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.SupplierCategory') AND name=N'FK_SupplierCategory_Categories_CategoryId')
                ALTER TABLE dbo.SupplierCategory WITH CHECK ADD CONSTRAINT FK_SupplierCategory_Categories_CategoryId FOREIGN KEY(CategoryId) REFERENCES dbo.Categories(Id) ON DELETE NO ACTION;
            IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.SupplierIdentityDocument') AND name=N'FK_SupplierIdentityDocument_Suppliers_SupplierId')
                ALTER TABLE dbo.SupplierIdentityDocument WITH CHECK ADD CONSTRAINT FK_SupplierIdentityDocument_Suppliers_SupplierId FOREIGN KEY(SupplierId) REFERENCES dbo.Suppliers(Id) ON DELETE NO ACTION;
            IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.SupplierRegistrationOperation') AND name=N'FK_SupplierRegistrationOperation_Suppliers_SupplierId')
                ALTER TABLE dbo.SupplierRegistrationOperation WITH CHECK ADD CONSTRAINT FK_SupplierRegistrationOperation_Suppliers_SupplierId FOREIGN KEY(SupplierId) REFERENCES dbo.Suppliers(Id) ON DELETE NO ACTION;
            IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.SupplierReviewHistory') AND name=N'FK_SupplierReviewHistory_Suppliers_SupplierId')
                ALTER TABLE dbo.SupplierReviewHistory WITH CHECK ADD CONSTRAINT FK_SupplierReviewHistory_Suppliers_SupplierId FOREIGN KEY(SupplierId) REFERENCES dbo.Suppliers(Id) ON DELETE NO ACTION;
            IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.SupplierIdentityDocumentAccessAudit') AND name=N'FK_SupplierIdentityDocumentAccessAudit_Suppliers_SupplierId')
                ALTER TABLE dbo.SupplierIdentityDocumentAccessAudit WITH CHECK ADD CONSTRAINT FK_SupplierIdentityDocumentAccessAudit_Suppliers_SupplierId FOREIGN KEY(SupplierId) REFERENCES dbo.Suppliers(Id) ON DELETE NO ACTION;
            IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.SupplierIdentityDocumentHistory') AND name=N'FK_SupplierIdentityDocumentHistory_Suppliers_SupplierId')
                ALTER TABLE dbo.SupplierIdentityDocumentHistory WITH CHECK ADD CONSTRAINT FK_SupplierIdentityDocumentHistory_Suppliers_SupplierId FOREIGN KEY(SupplierId) REFERENCES dbo.Suppliers(Id) ON DELETE NO ACTION;
            IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.SupplierReapplicationHistory') AND name=N'FK_SupplierReapplicationHistory_Suppliers_SupplierId')
                ALTER TABLE dbo.SupplierReapplicationHistory WITH CHECK ADD CONSTRAINT FK_SupplierReapplicationHistory_Suppliers_SupplierId FOREIGN KEY(SupplierId) REFERENCES dbo.Suppliers(Id) ON DELETE NO ACTION;

            IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE referenced_object_id IN (OBJECT_ID(N'dbo.Supplier'),OBJECT_ID(N'dbo.Category')))
                THROW 51023, 'A foreign key still targets a legacy singular principal.', 1;
            IF EXISTS (SELECT 1 FROM dbo.Suppliers WHERE BusinessRegistrationNumber IS NOT NULL GROUP BY BusinessRegistrationNumber HAVING COUNT_BIG(*)>1)
                THROW 51024, 'Business registration numbers collide after Supplier consolidation.', 1;
            IF EXISTS (SELECT 1 FROM dbo.Categories GROUP BY Name COLLATE Latin1_General_100_CI_AS_SC HAVING COUNT_BIG(*)>1)
                THROW 51025, 'Category names collide after consolidation.', 1;
            IF (SELECT COUNT(*) FROM dbo.Categories WHERE ParentId IS NULL AND Code=N'electronics')<>1
                THROW 51026, 'Electronics is not the sole canonical Category root.', 1;

            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.Suppliers') AND name=N'IX_Suppliers_BusinessRegistrationNumber')
                CREATE UNIQUE INDEX IX_Suppliers_BusinessRegistrationNumber ON dbo.Suppliers(BusinessRegistrationNumber) WHERE BusinessRegistrationNumber IS NOT NULL;
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.Categories') AND name=N'IX_Categories_Name')
                CREATE UNIQUE INDEX IX_Categories_Name ON dbo.Categories(Name);
            IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.SupplierReviewHistory') AND name=N'IX_SupplierReviewHistory_SupplierApprovalAuditId')
                CREATE UNIQUE INDEX IX_SupplierReviewHistory_SupplierApprovalAuditId ON dbo.SupplierReviewHistory(SupplierApprovalAuditId) WHERE SupplierApprovalAuditId IS NOT NULL;
            IF OBJECT_ID(N'dbo.SupplierApprovalAudits',N'U') IS NULL
                THROW 51027, 'Canonical Supplier approval audit table is missing.', 1;
            IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID(N'dbo.SupplierReviewHistory') AND name=N'FK_SupplierReviewHistory_SupplierApprovalAudits_SupplierApprovalAuditId')
                ALTER TABLE dbo.SupplierReviewHistory WITH CHECK ADD CONSTRAINT FK_SupplierReviewHistory_SupplierApprovalAudits_SupplierApprovalAuditId
                    FOREIGN KEY(SupplierApprovalAuditId) REFERENCES dbo.SupplierApprovalAudits(Id) ON DELETE NO ACTION;

            IF SCHEMA_ID(N'SupplierLegacy') IS NULL EXEC(N'CREATE SCHEMA SupplierLegacy AUTHORIZATION dbo;');
            IF OBJECT_ID(N'SupplierLegacy.Supplier',N'U') IS NOT NULL OR OBJECT_ID(N'SupplierLegacy.Category',N'U') IS NOT NULL
                THROW 51028, 'The SupplierLegacy archive destination is already occupied.', 1;
            ALTER SCHEMA SupplierLegacy TRANSFER dbo.Supplier;
            ALTER SCHEMA SupplierLegacy TRANSFER dbo.Category;
            """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("THROW 51050, 'Supplier/Develop reconciliation is forward-only because it consolidates live data.', 1;");
        }
    }
}