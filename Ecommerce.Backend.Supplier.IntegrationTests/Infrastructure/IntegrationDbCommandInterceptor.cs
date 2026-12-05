using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Ecommerce.Backend.Supplier.IntegrationTests.Infrastructure;

internal sealed class IntegrationDbCommandInterceptor : DbCommandInterceptor
{
    private string? _registrationEmailToFail;
    private int _failReviewInsert;
    private int _failDocumentAuditInsert;
    private int _failDocumentAuditBeforeExecution;
    private int _failReapplicationHistoryInsert;
    private int _failPasswordResetSessionRevocation;
    private int _failAfterProductImageInsert;
    private int _failPendingProductImageQuery;
    private int _failAdminProductImagePreviewKeyQuery;
    private int _registrationFailureCount;
    private int _reviewFailureCount;
    private int _documentAuditFailureCount;
    private int _reapplicationFailureCount;
    private int _passwordResetRevocationFailureCount;
    private int _productImageFailureCount;
    private int _queryCount;
    private TaskCompletionSource<bool>? _nextSupplierStateRead;
    private ReorderLockPause? _nextReorderLockPause;
    private ModerationAuthorizationPause? _nextModerationAuthorizationPause;

    internal int RegistrationFailureCount => Volatile.Read(ref _registrationFailureCount);
    internal int ReviewFailureCount => Volatile.Read(ref _reviewFailureCount);
    internal int DocumentAuditFailureCount => Volatile.Read(ref _documentAuditFailureCount);
    internal int ReapplicationFailureCount => Volatile.Read(ref _reapplicationFailureCount);
    internal int PasswordResetRevocationFailureCount => Volatile.Read(ref _passwordResetRevocationFailureCount);
    internal int ProductImageFailureCount => Volatile.Read(ref _productImageFailureCount);
    internal int QueryCount => Volatile.Read(ref _queryCount);

    internal void ResetQueryCount() => Interlocked.Exchange(ref _queryCount, 0);

    internal TaskCompletionSource<bool> ObserveNextSupplierStateRead()
    {
        var observation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (Interlocked.CompareExchange(ref _nextSupplierStateRead, observation, null) is not null)
        {
            throw new InvalidOperationException("A Supplier-state query observation is already armed.");
        }

        return observation;
    }

    internal ReorderLockPause PauseNextProductImageReorderLock(string tag)
    {
        if (tag is not ("ProductImageReorderAccountLock" or "ProductImageReorderSupplierLock" or
            "ProductImageReorderProductLock"))
        {
            throw new ArgumentException("Unsupported Product Image reorder lock tag.", nameof(tag));
        }

        var pause = new ReorderLockPause(tag);
        if (Interlocked.CompareExchange(ref _nextReorderLockPause, pause, null) is not null)
        {
            throw new InvalidOperationException("A Product Image reorder lock pause is already armed.");
        }

        return pause;
    }

    internal ModerationAuthorizationPause PauseNextAdminProductImageModerationAuthorizationCheck()
    {
        var pause = new ModerationAuthorizationPause();
        if (Interlocked.CompareExchange(ref _nextModerationAuthorizationPause, pause, null) is not null)
        {
            throw new InvalidOperationException("An Admin Product Image moderation authorization pause is already armed.");
        }

        return pause;
    }

    internal void FailAfterUserInsertFor(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        if (Interlocked.CompareExchange(ref _registrationEmailToFail, email, null) is not null)
        {
            throw new InvalidOperationException("A registration failure is already armed.");
        }
    }

    internal void FailAfterReviewInsert()
    {
        if (Interlocked.CompareExchange(ref _failReviewInsert, 1, 0) != 0)
        {
            throw new InvalidOperationException("A review failure is already armed.");
        }
    }

    internal void FailAfterDocumentAuditInsert()
    {
        if (Interlocked.CompareExchange(ref _failDocumentAuditInsert, 1, 0) != 0)
        {
            throw new InvalidOperationException("A document-audit failure is already armed.");
        }
    }

    internal void FailDocumentAuditInsertBeforeExecution()
    {
        if (Interlocked.CompareExchange(ref _failDocumentAuditBeforeExecution, 1, 0) != 0)
        {
            throw new InvalidOperationException("A document-audit failure is already armed.");
        }
    }

    internal void FailAfterReapplicationHistoryInsert()
    {
        if (Interlocked.CompareExchange(ref _failReapplicationHistoryInsert, 1, 0) != 0)
        {
            throw new InvalidOperationException("A reapplication failure is already armed.");
        }
    }

    internal void FailBeforePasswordResetSessionRevocation()
    {
        if (Interlocked.CompareExchange(ref _failPasswordResetSessionRevocation, 1, 0) != 0)
        {
            throw new InvalidOperationException("A password reset session-revocation failure is already armed.");
        }
    }

    internal void FailAfterProductImageInsert()
    {
        if (Interlocked.CompareExchange(ref _failAfterProductImageInsert, 1, 0) != 0)
        {
            throw new InvalidOperationException("A Product Image persistence failure is already armed.");
        }
    }

    internal void FailNextAdminPendingProductImageQuery(bool temporaryDatabaseFailure)
    {
        var failureKind = temporaryDatabaseFailure ? 1 : 2;
        if (Interlocked.CompareExchange(ref _failPendingProductImageQuery, failureKind, 0) != 0)
        {
            throw new InvalidOperationException("An Admin pending Product Image query failure is already armed.");
        }
    }

    internal void FailNextAdminProductImagePreviewKeyQuery(bool temporaryDatabaseFailure)
    {
        var failureKind = temporaryDatabaseFailure ? 1 : 2;
        if (Interlocked.CompareExchange(ref _failAdminProductImagePreviewKeyQuery, failureKind, 0) != 0)
        {
            throw new InvalidOperationException("An Admin Product Image preview-key query failure is already armed.");
        }
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("UPDATE [dbo].[AuthSessions]", StringComparison.OrdinalIgnoreCase) &&
            command.CommandText.Contains("[RevokedAtUtc]", StringComparison.OrdinalIgnoreCase) &&
            Interlocked.CompareExchange(ref _failPasswordResetSessionRevocation, 0, 1) == 1)
        {
            Interlocked.Increment(ref _passwordResetRevocationFailureCount);
            throw new InjectedIntegrationDatabaseFailureException(
                "Injected failure before SQL Server executed password-reset session revocation.");
        }

        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        ObserveSupplierStateRead(command);
        ThrowIfAdminPendingProductImageQueryFailure(command);
        ThrowIfAdminProductImagePreviewKeyQueryFailure(command);
        var pause = Volatile.Read(ref _nextReorderLockPause);
        if (pause is not null && command.CommandText.Contains(pause.Tag, StringComparison.Ordinal) &&
            ReferenceEquals(Interlocked.CompareExchange(ref _nextReorderLockPause, null, pause), pause))
        {
            pause.Reached.TrySetResult(true);
            await pause.Release.Task.WaitAsync(cancellationToken);
        }

        var moderationPause = Volatile.Read(ref _nextModerationAuthorizationPause);
        if (moderationPause is not null &&
            command.CommandText.Contains("AdminProductImageModerationAccountLock", StringComparison.Ordinal) &&
            ReferenceEquals(Interlocked.CompareExchange(
                ref _nextModerationAuthorizationPause, null, moderationPause), moderationPause))
        {
            moderationPause.Reached.TrySetResult(true);
            await moderationPause.Release.Task.WaitAsync(cancellationToken);
        }

        if (command.CommandText.Contains("INSERT INTO [SupplierIdentityDocumentAccessAudit]", StringComparison.OrdinalIgnoreCase)
            && Interlocked.CompareExchange(ref _failDocumentAuditBeforeExecution, 0, 1) == 1)
        {
            Interlocked.Increment(ref _documentAuditFailureCount);
            throw new InjectedIntegrationDatabaseFailureException(
                "Injected failure before SQL Server executed the Supplier document access audit insert.");
        }

        return await base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    internal sealed class ReorderLockPause(string tag)
    {
        internal string Tag { get; } = tag;
        internal TaskCompletionSource<bool> Reached { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    internal sealed class ModerationAuthorizationPause
    {
        internal TaskCompletionSource<bool> Reached { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        ObserveSupplierStateRead(command);
        ThrowIfAdminPendingProductImageQueryFailure(command);
        ThrowIfAdminProductImagePreviewKeyQueryFailure(command);
        return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _queryCount);
        if (ConsumeRegistrationFailure(command))
        {
            Interlocked.Increment(ref _registrationFailureCount);
            await result.DisposeAsync();
            throw new InjectedIntegrationDatabaseFailureException(
                "Injected failure after SQL Server executed the Supplier registration user insert.");
        }

        if (ConsumeReviewFailure(command))
        {
            Interlocked.Increment(ref _reviewFailureCount);
            await result.DisposeAsync();
            throw new InjectedIntegrationDatabaseFailureException(
                "Injected failure after SQL Server executed the Supplier review history insert.");
        }

        if (ConsumeDocumentAuditFailure(command))
        {
            Interlocked.Increment(ref _documentAuditFailureCount);
            await result.DisposeAsync();
            throw new InjectedIntegrationDatabaseFailureException(
                "Injected failure after SQL Server executed the Supplier document access audit insert.");
        }

        if (ConsumeReapplicationFailure(command))
        {
            Interlocked.Increment(ref _reapplicationFailureCount);
            await result.DisposeAsync();
            throw new InjectedIntegrationDatabaseFailureException(
                "Injected failure after SQL Server executed the Supplier reapplication history insert.");
        }

        if (command.CommandText.Contains("INSERT INTO [ProductImage]", StringComparison.OrdinalIgnoreCase) &&
            Interlocked.CompareExchange(ref _failAfterProductImageInsert, 0, 1) == 1)
        {
            Interlocked.Increment(ref _productImageFailureCount);
            await result.DisposeAsync();
            throw new InjectedIntegrationDatabaseFailureException(
                "Injected failure after SQL Server executed the Product Image insert.");
        }

        return await base.ReaderExecutedAsync(command, eventData, result, cancellationToken);
    }

    public override async ValueTask<object?> ScalarExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        object? result,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _queryCount);
        return await base.ScalarExecutedAsync(command, eventData, result, cancellationToken);
    }

    private bool ConsumeRegistrationFailure(DbCommand command)
    {
        var email = Volatile.Read(ref _registrationEmailToFail);
        if (email is null ||
            !command.CommandText.Contains("INSERT INTO [AspNetUsers]", StringComparison.OrdinalIgnoreCase) ||
            !command.Parameters.Cast<DbParameter>().Any(parameter =>
                string.Equals(Convert.ToString(parameter.Value), email, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return ReferenceEquals(Interlocked.CompareExchange(ref _registrationEmailToFail, null, email), email);
    }

    private bool ConsumeReviewFailure(DbCommand command) =>
        command.CommandText.Contains("INSERT INTO [SupplierReviewHistory]", StringComparison.OrdinalIgnoreCase) &&
        Interlocked.CompareExchange(ref _failReviewInsert, 0, 1) == 1;

    private bool ConsumeDocumentAuditFailure(DbCommand command) =>
        command.CommandText.Contains("INSERT INTO [SupplierIdentityDocumentAccessAudit]", StringComparison.OrdinalIgnoreCase) &&
        Interlocked.CompareExchange(ref _failDocumentAuditInsert, 0, 1) == 1;

    private bool ConsumeReapplicationFailure(DbCommand command) =>
        command.CommandText.Contains("INSERT INTO [SupplierReapplicationHistory]", StringComparison.OrdinalIgnoreCase) &&
        Interlocked.CompareExchange(ref _failReapplicationHistoryInsert, 0, 1) == 1;

    private void ObserveSupplierStateRead(DbCommand command)
    {
        if (command.CommandText.Contains("[Suppliers]", StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Exchange(ref _nextSupplierStateRead, null)?.TrySetResult(true);
        }
    }

    private void ThrowIfAdminPendingProductImageQueryFailure(DbCommand command)
    {
        if (!command.CommandText.Contains("AdminPendingProductImages", StringComparison.Ordinal))
        {
            return;
        }

        var failureKind = Interlocked.Exchange(ref _failPendingProductImageQuery, 0);
        if (failureKind == 1)
        {
            throw new TimeoutException("Synthetic temporary database failure for the Admin pending image query.");
        }

        if (failureKind == 2)
        {
            throw new InjectedIntegrationDatabaseFailureException(
                "Synthetic private SQL details must not be returned to the client.");
        }
    }

    private void ThrowIfAdminProductImagePreviewKeyQueryFailure(DbCommand command)
    {
        if (!command.CommandText.Contains("AdminProductImagePreviewKey", StringComparison.Ordinal))
        {
            return;
        }

        var failureKind = Interlocked.Exchange(ref _failAdminProductImagePreviewKeyQuery, 0);
        if (failureKind == 1)
        {
            throw new TimeoutException("Synthetic temporary database failure for the Admin Product Image preview key.");
        }

        if (failureKind == 2)
        {
            throw new InjectedIntegrationDatabaseFailureException(
                "Synthetic private SQL details must not be returned to the client.");
        }
    }
}

internal sealed class InjectedIntegrationDatabaseFailureException(string message) : Exception(message);
