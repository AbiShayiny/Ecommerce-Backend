$ErrorActionPreference = 'Stop'

$RepositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Push-Location $RepositoryRoot
try {
    $RequiredSdk = '10.0.404'
    $DotnetRootPath = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
    if (-not (Test-Path -LiteralPath (Join-Path $DotnetRootPath 'dotnet.exe'))) {
        throw "Required SDK host not found under $DotnetRootPath"
    }
    $env:DOTNET_ROOT = $DotnetRootPath
    $env:PATH = "$DotnetRootPath;$env:PATH"
    $ActualSdk = (& dotnet --version).Trim()
    if ($LASTEXITCODE -ne 0 -or $ActualSdk -ne $RequiredSdk) {
        throw "Expected .NET SDK $RequiredSdk; found '$ActualSdk'."
    }

    dotnet restore .\Ecommerce-Backend.slnx
    if ($LASTEXITCODE -ne 0) { throw 'Restore failed.' }

    dotnet build .\Ecommerce-Backend.slnx --configuration Release --no-restore -m:1
    if ($LASTEXITCODE -ne 0) { throw 'Serialized Release build failed before migration generation.' }

    if ($env:BIDLIFY_API13_24_POLICIES_FINALIZED -ne 'YES') {
        throw 'API 13-24 policy record is not finalized. Set BIDLIFY_API13_24_POLICIES_FINALIZED=YES only after documenting approvals and release limitations, then rerun to generate the combined schema migration.'
    }

    $MigrationDirectory = Join-Path $RepositoryRoot 'Ecommerce.API\Infrastructure\Migrations'
    $BeforeMigrationCount = @(Get-ChildItem -LiteralPath $MigrationDirectory -Filter '*.cs' |
        Where-Object { $_.Name -match '^\d{14}_.+\.cs$' -and $_.Name -notmatch '\.Designer\.cs$' }).Count

    dotnet ef migrations add AddBiddingOffersExtensionsAwardsAndOrders `
        --project .\Ecommerce-Backend.csproj `
        --startup-project .\Ecommerce-Backend.csproj `
        --context ApplicationDbContext `
        --output-dir Ecommerce.API\Infrastructure\Migrations `
        --namespace Ecommerce_Backend.Ecommerce.API.Infrastructure.Migrations
    if ($LASTEXITCODE -ne 0) { throw 'EF migration generation failed.' }

    $MigrationFiles = @(Get-ChildItem -LiteralPath $MigrationDirectory -Filter '*.cs' |
        Where-Object { $_.Name -match '^\d{14}_.+\.cs$' -and $_.Name -notmatch '\.Designer\.cs$' } |
        Sort-Object Name)
    if ($MigrationFiles.Count -ne ($BeforeMigrationCount + 1)) {
        throw "Expected one combined reverse-bidding migration; found $($MigrationFiles.Count - $BeforeMigrationCount) new migrations."
    }
    $NewMigrationId = ($MigrationFiles[-1].BaseName -split '_', 2)[0]
    $SchemaReviewPath = Join-Path ([IO.Path]::GetTempPath()) "Bidlify-$NewMigrationId-schema-review.sql"
    dotnet ef migrations script 20261207082420_AddBuyerBiddingRequests $NewMigrationId `
        --project .\Ecommerce-Backend.csproj `
        --startup-project .\Ecommerce-Backend.csproj `
        --context ApplicationDbContext `
        --output $SchemaReviewPath
    if ($LASTEXITCODE -ne 0) { throw 'Migration SQL script generation failed.' }
    Write-Host "Review the generated schema script at: $SchemaReviewPath"
    Write-Host 'Review offer, extension, award, and bidding-order tables; Product constraints; composite foreign keys; unique indexes; checks; decimals; defaults; and rowversions before any database application.'
    $SchemaReviewApproval = Read-Host 'After reviewing the migration SQL and confirming it targets only the approved model, type REVIEWED to continue'
    if ($SchemaReviewApproval -cne 'REVIEWED') { throw 'Schema review was not approved; verification stopped before tests.' }

    dotnet ef migrations has-pending-model-changes `
        --project .\Ecommerce-Backend.csproj `
        --startup-project .\Ecommerce-Backend.csproj `
        --context ApplicationDbContext
    if ($LASTEXITCODE -ne 0) { throw 'EF reports pending model changes.' }

    dotnet build .\Ecommerce-Backend.slnx --configuration Release --no-restore -m:1
    if ($LASTEXITCODE -ne 0) { throw 'Final serialized Release build failed.' }

    dotnet test .\Ecommerce.Backend.Supplier.Tests\Ecommerce.Backend.Supplier.Tests.csproj `
        --configuration Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Complete unit test suite failed.' }

    # The integration fixture creates a random LocalDB name, verifies its ownership marker,
    # migrates only that database, and cleans up only resources carrying its marker.
    dotnet test .\Ecommerce.Backend.Supplier.IntegrationTests\Ecommerce.Backend.Supplier.IntegrationTests.csproj `
        --configuration Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'SQL integration suite failed.' }

    dotnet test .\Ecommerce.Backend.Supplier.IntegrationTests\Ecommerce.Backend.Supplier.IntegrationTests.csproj `
        --configuration Release --no-build `
        --filter 'FullyQualifiedName~MergedRouteIntegrationTests'
    if ($LASTEXITCODE -ne 0) { throw 'Runtime route inventory or duplicate-route verification failed.' }

    dotnet test .\Ecommerce.Backend.Supplier.IntegrationTests\Ecommerce.Backend.Supplier.IntegrationTests.csproj `
        --configuration Release --no-build `
        --filter 'FullyQualifiedName~BiddingRequestsIntegrationTests|FullyQualifiedName~BiddingOffersIntegrationTests|FullyQualifiedName~BuyerBiddingOffersIntegrationTests'
    if ($LASTEXITCODE -ne 0) { throw 'Reverse-bidding ownership, privacy, lifecycle, financial, conversion, or concurrency checks failed.' }

    Write-Host "Verification completed. Migration source count: $($MigrationFiles.Count). Runtime route target: 101; confirm actual test output."
}
finally {
    Pop-Location
}
