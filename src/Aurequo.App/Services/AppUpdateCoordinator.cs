using Aurequo.App.State;
using Aurequo.Core.Services;

namespace Aurequo.App.Services;

/// <summary>Owns release checks independently of Settings; manual and scheduled checks use one slot.</summary>
internal sealed partial class AppUpdateCoordinator(
    AppStore store,
    Func<CancellationToken, Task<AppUpdateCheckResult>>? check = null,
    AppDistributionChannel? channel = null,
    TimeSpan? startupDelay = null) : IDisposable
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Func<CancellationToken, Task<AppUpdateCheckResult>> _check = check
        ?? (ct => new AppUpdateService().CheckForUpdateAsync(AppBuildInfo.AppVersion, cancellationToken: ct));
    private int _running;
    private int _started;
    private int _disposed;
    private int _failures;
    private DateTimeOffset _retryAfter;

    private bool IsStandalone => (channel ?? AppBuildInfo.DistributionChannel) == AppDistributionChannel.Standalone;

    public void Start()
    {
        if (IsStandalone && Volatile.Read(ref _disposed) == 0 && Interlocked.Exchange(ref _started, 1) == 0)
        {
            _ = RunScheduleAsync(_shutdown.Token);
        }
    }

    private async Task RunScheduleAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(startupDelay ?? TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            do
            {
                await CheckIfDueAsync().ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    internal Task CheckIfDueAsync() => CheckAsync(automatic: true, checkOverride: null);

    public Task CheckManuallyAsync(Func<CancellationToken, Task<AppUpdateCheckResult>>? checkOverride = null) =>
        CheckAsync(automatic: false, checkOverride);

    private async Task CheckAsync(bool automatic, Func<CancellationToken, Task<AppUpdateCheckResult>>? checkOverride)
    {
        if (!IsStandalone || Volatile.Read(ref _disposed) != 0 || Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            return;
        }

        bool started = false;
        long generation = store.BackgroundAppUpdateGeneration;
        AppUpdateCheckResult? result = null;
        try
        {
            var settings = store.GetSnapshot().Settings;
            DateTimeOffset now = store.Now;
            if (automatic && (!settings.EnableBackgroundAppUpdateChecks
                || now < _retryAfter
                || (settings.LastSuccessfulAppUpdateCheckUtc is { } last && now >= last && now - last < CheckInterval)))
            {
                return;
            }

            started = true;
            store.SetAppUpdateState(isChecking: true);
            try
            {
                result = await (checkOverride ?? _check)(_shutdown.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }
            catch (Exception ex)
            {
                result = new AppUpdateCheckResult(AppUpdateStatus.Error, AppBuildInfo.AppVersion,
                    ReleaseUrl: AppBuildInfo.ReleasesUrl, CheckedAt: store.Now, ErrorMessage: ex.Message);
            }

            if (Volatile.Read(ref _disposed) != 0 || (automatic && generation != store.BackgroundAppUpdateGeneration))
            {
                result = null;
                return;
            }

            if (result.Status != AppUpdateStatus.Error)
            {
                _failures = 0;
                _retryAfter = default;
                if (settings.EnableBackgroundAppUpdateChecks)
                {
                    DateTimeOffset checkedAt = store.Now;
                    try
                    {
                        store.UpdateSettings(s => s.EnableBackgroundAppUpdateChecks
                            && (!automatic || generation == store.BackgroundAppUpdateGeneration)
                            ? s with { LastSuccessfulAppUpdateCheckUtc = checkedAt }
                            : s);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // The network result is still valid; a locked settings file must not stop the schedule.
                        _retryAfter = checkedAt + CheckInterval;
                        System.Diagnostics.Debug.WriteLine(ex);
                    }
                }
            }
            else if (automatic)
            {
                _retryAfter = store.Now.AddMinutes(5 * (1 << Math.Min(_failures, 4)));
                _failures = Math.Min(_failures + 1, 4);
            }
        }
        finally
        {
            try
            {
                if (started)
                {
                    store.SetAppUpdateState(isChecking: false,
                        Volatile.Read(ref _disposed) == 0 ? result : null,
                        automatic ? generation : null);
                }
            }
            finally
            {
                Volatile.Write(ref _running, 0);
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _shutdown.Cancel();
            _shutdown.Dispose();
        }
    }
}
