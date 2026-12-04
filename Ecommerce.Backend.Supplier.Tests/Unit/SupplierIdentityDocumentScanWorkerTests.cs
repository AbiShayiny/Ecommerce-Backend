using Ecommerce_Backend.Application.DTOs.Supplier;
using Ecommerce_Backend.Application.Repositories.Interfaces.Supplier;
using Ecommerce_Backend.Application.Services.Interfaces.Supplier;
using Ecommerce_Backend.Domain.Entities.Supplier;
using Ecommerce_Backend.Infrastructure.ExternalServices.MalwareScanning;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Ecommerce.Backend.Supplier.Tests.Unit;

public sealed class SupplierIdentityDocumentScanWorkerTests
{
    [Fact]
    public async Task DisabledWorker_CompletesWithoutCreatingScopeOrAccessingRepository()
    {
        using var harness = new WorkerHarness(new SupplierIdentityDocumentScanWorkerOptions());

        await harness.Worker.StartAsync(CancellationToken.None);
        await harness.Worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(harness.Worker.ExecuteTask!.IsCompleted);
        Assert.Equal(0, harness.State.RepositoryInstancesCreated);
        Assert.Equal(0, harness.State.RecoveryCalls);
        Assert.Equal(0, harness.State.DueJobReadCalls);
        Assert.Equal(0, harness.State.LegacyReconciliationCalls);
        Assert.Empty(harness.State.ProcessedScanJobIds);
    }

    [Fact]
    public async Task DisabledMalwareScanner_PreventsDatabasePollingEvenIfWorkerFlagIsEnabled()
    {
        using var harness = new WorkerHarness(
            EnabledOptions(),
            new ClamAvScannerOptions { Enabled = false });

        await harness.Worker.RunPollingLoopAsync(CancellationToken.None);

        Assert.Equal(0, harness.State.RepositoryInstancesCreated);
        Assert.Equal(0, harness.State.RecoveryCalls);
        Assert.Equal(0, harness.State.DueJobReadCalls);
        Assert.Equal(0, harness.State.LegacyReconciliationCalls);
    }

    [Fact]
    public async Task EnabledCycle_RecoversExpiredLeasesAndRetrievesDueJobs()
    {
        var options = EnabledOptions();
        using var harness = new WorkerHarness(options);
        harness.State.DueJobIds = [17];

        await harness.Worker.RunPollingCycleAsync(CancellationToken.None);

        Assert.Equal(1, harness.State.RecoveryCalls);
        Assert.Equal(1, harness.State.DueJobReadCalls);
        Assert.Equal(1, harness.State.LegacyReconciliationCalls);
        Assert.Equal(17, Assert.Single(harness.State.ClaimedIds));
    }

    [Fact]
    public async Task SuccessfullyClaimedJobs_AreSentToCoordinator()
    {
        using var harness = new WorkerHarness(EnabledOptions());
        harness.State.DueJobIds = [3, 4];
        harness.State.ClaimResults[3] = Claimed(3);
        harness.State.ClaimResults[4] = Claimed(4);

        await harness.Worker.RunPollingCycleAsync(CancellationToken.None);

        Assert.Equal([3, 4], harness.State.ProcessedScanJobIds);
        Assert.Equal(2, harness.State.CoordinatorInstancesCreated);
        Assert.Equal(harness.State.CoordinatorInstancesCreated, harness.State.CoordinatorInstancesDisposed);
    }

    [Fact]
    public async Task UnsuccessfulClaims_AreSkipped()
    {
        using var harness = new WorkerHarness(EnabledOptions());
        harness.State.DueJobIds = [10, 11];
        harness.State.ClaimResults[10] = new(
            SupplierIdentityDocumentScanJobClaimStatus.ConcurrencyConflict, null);
        harness.State.ClaimResults[11] = new(
            SupplierIdentityDocumentScanJobClaimStatus.Claimed, null);

        await harness.Worker.RunPollingCycleAsync(CancellationToken.None);

        Assert.Equal([10, 11], harness.State.ClaimedIds);
        Assert.Empty(harness.State.ProcessedScanJobIds);
        Assert.Equal(0, harness.State.CoordinatorInstancesCreated);
    }

    [Fact]
    public async Task JobFailure_DoesNotPreventFollowingJobFromBeingProcessed()
    {
        using var harness = new WorkerHarness(EnabledOptions());
        harness.State.DueJobIds = [1, 2];
        harness.State.ClaimResults[1] = Claimed(1);
        harness.State.ClaimResults[2] = Claimed(2);
        harness.State.ThrowForCoordinatorScanJobIds.Add(1);

        await harness.Worker.RunPollingCycleAsync(CancellationToken.None);

        Assert.Equal([1, 2], harness.State.ProcessedScanJobIds);
        Assert.Equal(harness.State.RepositoryInstancesCreated, harness.State.RepositoryInstancesDisposed);
        Assert.Equal(harness.State.CoordinatorInstancesCreated, harness.State.CoordinatorInstancesDisposed);
    }

    [Fact]
    public async Task EmptyBatch_OnlyRecoversAndQueriesOnce()
    {
        using var harness = new WorkerHarness(EnabledOptions());

        await harness.Worker.RunPollingCycleAsync(CancellationToken.None);

        Assert.Equal(1, harness.State.RecoveryCalls);
        Assert.Equal(1, harness.State.DueJobReadCalls);
        Assert.Empty(harness.State.ClaimedIds);
        Assert.Equal(1, harness.State.RepositoryInstancesCreated);
    }

    [Fact]
    public async Task PollingCancellation_StopsLoopWithoutWaitingForAnotherInterval()
    {
        using var cancellation = new CancellationTokenSource();
        using var harness = new WorkerHarness(EnabledOptions());
        harness.State.OnReadDueJobs = () => cancellation.Cancel();

        await harness.Worker.RunPollingLoopAsync(cancellation.Token);

        Assert.Equal(1, harness.State.DueJobReadCalls);
        Assert.Equal(harness.State.RepositoryInstancesCreated, harness.State.RepositoryInstancesDisposed);
    }

    [Fact]
    public async Task ConcurrentCycleRequests_AreSerialized()
    {
        using var harness = new WorkerHarness(EnabledOptions());
        var readStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowReadToFinish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var state = harness.State;
        harness.State.OnReadDueJobsAsync = async () =>
        {
            if (Interlocked.Increment(ref state.ConcurrentReadEntries) == 1)
            {
                readStarted.SetResult(true);
                await allowReadToFinish.Task;
            }
        };

        var firstCycle = harness.Worker.RunPollingCycleAsync(CancellationToken.None);
        await readStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var secondCycle = harness.Worker.RunPollingCycleAsync(CancellationToken.None);
        Assert.Equal(1, harness.State.DueJobReadCalls);

        allowReadToFinish.SetResult(true);
        await Task.WhenAll(firstCycle, secondCycle);

        Assert.Equal(2, harness.State.DueJobReadCalls);
    }

    [Fact]
    public async Task Shutdown_CancelsInFlightJobAndDisposesItsScope()
    {
        using var harness = new WorkerHarness(EnabledOptions());
        harness.State.DueJobIds = [27];
        harness.State.ClaimResults[27] = Claimed(27);
        harness.State.CoordinatorHandler = async (_, token) =>
        {
            harness.State.CoordinatorStarted.TrySetResult(true);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return CompletedResult();
        };

        await harness.Worker.StartAsync(CancellationToken.None);
        await harness.State.CoordinatorStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var shutdownTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await harness.Worker.StopAsync(shutdownTimeout.Token);

        Assert.Equal(harness.State.RepositoryInstancesCreated, harness.State.RepositoryInstancesDisposed);
        Assert.Equal(harness.State.CoordinatorInstancesCreated, harness.State.CoordinatorInstancesDisposed);
    }

    [Fact]
    public void WorkerConfiguration_ValidatesPollingAndLeaseSafety()
    {
        var defaults = new SupplierIdentityDocumentScanWorkerOptions();
        var jobs = new SupplierIdentityDocumentScanJobOptions();
        var scanner = new ClamAvScannerOptions();

        Assert.False(defaults.Enabled);
        Assert.True(SupplierIdentityDocumentScanWorkerOptions.IsValid(defaults));
        Assert.True(SupplierIdentityDocumentScanWorkerOptions.HasSufficientLease(defaults, jobs, scanner));
        Assert.False(SupplierIdentityDocumentScanWorkerOptions.IsValid(
            new SupplierIdentityDocumentScanWorkerOptions { PollingInterval = TimeSpan.Zero }));
        var shortLeaseJobs = new SupplierIdentityDocumentScanJobOptions
        {
            LeaseDuration = TimeSpan.FromMinutes(1)
        };
        Assert.False(SupplierIdentityDocumentScanWorkerOptions.HasSufficientLease(
            new SupplierIdentityDocumentScanWorkerOptions { Enabled = true },
            shortLeaseJobs,
            scanner));
        Assert.True(SupplierIdentityDocumentScanWorkerOptions.HasSufficientLease(
            new SupplierIdentityDocumentScanWorkerOptions { Enabled = true },
            jobs,
            scanner));
    }

    private static SupplierIdentityDocumentScanWorkerOptions EnabledOptions()
        => new()
        {
            Enabled = true,
            PollingInterval = TimeSpan.FromMinutes(1)
        };

    private static SupplierIdentityDocumentScanJobClaimResult Claimed(int scanJobId)
        => new(
            SupplierIdentityDocumentScanJobClaimStatus.Claimed,
            new SupplierIdentityDocumentScanJobLease(
                scanJobId,
                scanJobId + 100,
                1,
                Guid.NewGuid(),
                DateTime.UtcNow.AddMinutes(5),
                []));

    private static SupplierIdentityDocumentScanCoordinatorResult CompletedResult()
        => new() { Outcome = SupplierIdentityDocumentScanCoordinatorOutcome.Completed };

    private sealed class WorkerHarness : IDisposable
    {
        private readonly ServiceProvider _provider;

        internal WorkerHarness(
            SupplierIdentityDocumentScanWorkerOptions options,
            ClamAvScannerOptions? scannerOptions = null)
        {
            State = new WorkerState();
            var services = new ServiceCollection();
            services.AddSingleton(State);
            services.AddScoped<ISupplierIdentityDocumentScanJobRepository, FakeScanJobRepository>();
            services.AddScoped<ISupplierIdentityDocumentScanCoordinator, FakeCoordinator>();
            _provider = services.BuildServiceProvider();
            Worker = new SupplierIdentityDocumentScanWorker(
                _provider.GetRequiredService<IServiceScopeFactory>(),
                Options.Create(options),
                Options.Create(scannerOptions ?? new ClamAvScannerOptions { Enabled = options.Enabled }),
                TimeProvider.System,
                NullLogger<SupplierIdentityDocumentScanWorker>.Instance);
        }

        internal WorkerState State { get; }
        internal SupplierIdentityDocumentScanWorker Worker { get; }

        public void Dispose()
        {
            Worker.Dispose();
            _provider.Dispose();
        }
    }

    private sealed class WorkerState
    {
        internal List<int> DueJobIds { get; set; } = [];
        internal Dictionary<int, SupplierIdentityDocumentScanJobClaimResult> ClaimResults { get; } = [];
        internal HashSet<int> ThrowForCoordinatorScanJobIds { get; } = [];
        internal List<int> ClaimedIds { get; } = [];
        internal List<int> ProcessedScanJobIds { get; } = [];
        internal int RepositoryInstancesCreated;
        internal int RepositoryInstancesDisposed;
        internal int CoordinatorInstancesCreated;
        internal int CoordinatorInstancesDisposed;
        internal int RecoveryCalls;
        internal int LegacyReconciliationCalls;
        internal int DueJobReadCalls;
        internal int ConcurrentReadEntries;
        internal Action? OnReadDueJobs;
        internal Func<Task>? OnReadDueJobsAsync;
        internal Func<SupplierIdentityDocumentScanJobLease, CancellationToken,
            Task<SupplierIdentityDocumentScanCoordinatorResult>>? CoordinatorHandler;
        internal TaskCompletionSource<bool> CoordinatorStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class FakeScanJobRepository : ISupplierIdentityDocumentScanJobRepository, IDisposable
    {
        private readonly WorkerState _state;

        public FakeScanJobRepository(WorkerState state)
        {
            _state = state;
            Interlocked.Increment(ref state.RepositoryInstancesCreated);
        }

        public Task AddRangeAsync(
            IEnumerable<SupplierIdentityDocumentScanJob> scanJobs,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<int> ReconcileLegacyPendingDocumentsAsync(DateTime nowUtc, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _state.LegacyReconciliationCalls);
            return Task.FromResult(0);
        }

        public Task<IReadOnlyList<int>> GetDueJobIdsAsync(DateTime nowUtc, CancellationToken cancellationToken)
            => GetDueAsync(cancellationToken);

        private async Task<IReadOnlyList<int>> GetDueAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _state.DueJobReadCalls);
            _state.OnReadDueJobs?.Invoke();
            if (_state.OnReadDueJobsAsync is not null)
            {
                await _state.OnReadDueJobsAsync();
            }

            return _state.DueJobIds.ToArray();
        }

        public Task<SupplierIdentityDocumentScanJobClaimResult> TryClaimDueJobAsync(
            int scanJobId, DateTime nowUtc, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _state.ClaimedIds.Add(scanJobId);
            return Task.FromResult(_state.ClaimResults.TryGetValue(scanJobId, out var result)
                ? result
                : new SupplierIdentityDocumentScanJobClaimResult(
                    SupplierIdentityDocumentScanJobClaimStatus.NotDue, null));
        }

        public Task<SupplierIdentityDocumentScanJobRecoveryResult> RecoverExpiredLeasesAsync(
            DateTime nowUtc, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref _state.RecoveryCalls);
            return Task.FromResult(new SupplierIdentityDocumentScanJobRecoveryResult(0, 0));
        }

        public Task<SupplierIdentityDocumentScanJobMutationOutcome> CompleteAsync(
            int scanJobId, Guid leaseId, DateTime nowUtc, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<SupplierIdentityDocumentScanJobMutationOutcome> RecordFailureAsync(
            int scanJobId,
            Guid leaseId,
            DateTime nowUtc,
            SupplierIdentityDocumentScanJobFailureCode failureCode,
            bool transient,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<bool> OwnsActiveLeaseAsync(
            int scanJobId, int supplierIdentityDocumentId, Guid leaseId, DateTime nowUtc,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<SupplierIdentityDocumentScanFinalizationOutcome> FinalizeCleanScanAsync(
            int scanJobId,
            SupplierIdentityDocument expectedDocument,
            Guid leaseId,
            Func<CancellationToken, Task<SupplierIdentityDocumentScanPromotionDecision>> promoteAndVerifyFinalContent,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public Task<SupplierIdentityDocumentScanFinalizationOutcome> FailDocumentAsync(
            int scanJobId,
            SupplierIdentityDocument expectedDocument,
            Guid leaseId,
            SupplierIdentityDocumentScanJobFailureCode failureCode,
            CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public void Dispose() => Interlocked.Increment(ref _state.RepositoryInstancesDisposed);
    }

    private sealed class FakeCoordinator : ISupplierIdentityDocumentScanCoordinator, IDisposable
    {
        private readonly WorkerState _state;

        public FakeCoordinator(WorkerState state)
        {
            _state = state;
            Interlocked.Increment(ref state.CoordinatorInstancesCreated);
        }

        public async Task<SupplierIdentityDocumentScanCoordinatorResult> ProcessAsync(
            SupplierIdentityDocumentScanJobLease lease,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _state.ProcessedScanJobIds.Add(lease.ScanJobId);
            if (_state.ThrowForCoordinatorScanJobIds.Contains(lease.ScanJobId))
            {
                throw new InvalidOperationException("synthetic job failure");
            }

            return _state.CoordinatorHandler is null
                ? CompletedResult()
                : await _state.CoordinatorHandler(lease, cancellationToken);
        }

        public void Dispose() => Interlocked.Increment(ref _state.CoordinatorInstancesDisposed);
    }
}
