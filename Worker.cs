using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace ECWatchdog;

public sealed class Worker : BackgroundService
{
    private readonly WatchdogOptions _opt;
    private readonly PageProbe _probe;
    private readonly ServiceRestarter _restarter;
    private readonly ILogger<Worker> _log;

    private int _dbErrorStreak;
    private int _unreachableStreak;
    private DateTime _cooldownUntil = DateTime.MinValue;
    private readonly Queue<DateTime> _restartHistory = new();

    public Worker(IOptions<WatchdogOptions> options, PageProbe probe, ServiceRestarter restarter, ILogger<Worker> log)
    {
        _opt = options.Value;
        _probe = probe;
        _restarter = restarter;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using (var svc = _restarter.FindService())
        {
            _log.LogInformation(
                "ECWatchdog started. Probing {Url} every {Int}s; threshold {Thr}; target service: {Svc}{Dry}",
                _opt.Url, _opt.CheckIntervalSeconds, _opt.FailureThreshold,
                svc is null ? "NOT FOUND (" + string.Join(", ", _opt.ServiceNames) + ")" : $"'{svc.DisplayName}' ({svc.ServiceName})",
                _opt.DryRun ? " [DRY RUN]" : "");
        }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await TickAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _log.LogError(ex, "Unexpected error during check");
            }

            try { await Task.Delay(TimeSpan.FromSeconds(_opt.CheckIntervalSeconds), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        if (DateTime.UtcNow < _cooldownUntil)
            return; // EC is still starting up after our restart.

        // Don't probe while the EC service itself is stopped/starting; that's someone else's maintenance.
        using (var svc = _restarter.FindService())
        {
            svc?.Refresh();
            if (svc != null && svc.Status != System.ServiceProcess.ServiceControllerStatus.Running)
            {
                if (_dbErrorStreak > 0 || _unreachableStreak > 0)
                    _log.LogInformation("Service is {State}; resetting counters", svc.Status);
                _dbErrorStreak = _unreachableStreak = 0;
                return;
            }
        }

        var result = await _probe.CheckAsync(ct);

        switch (result.Status)
        {
            case ProbeStatus.Healthy:
                if (_dbErrorStreak > 0 || _unreachableStreak > 0)
                    _log.LogInformation("Console healthy again ({Detail})", result.Detail);
                _dbErrorStreak = _unreachableStreak = 0;
                return;

            case ProbeStatus.DatabaseError:
                _unreachableStreak = 0;
                _dbErrorStreak++;
                _log.LogWarning("Database error page detected ({N}/{Thr}): {Detail}",
                    _dbErrorStreak, _opt.FailureThreshold, result.Detail);
                if (_dbErrorStreak >= _opt.FailureThreshold)
                    await TryRestartAsync("database connection error page", ct);
                return;

            case ProbeStatus.Unreachable:
                _dbErrorStreak = 0;
                _unreachableStreak++;
                _log.LogWarning("Web console unreachable ({N}): {Detail}", _unreachableStreak, result.Detail);
                if (_opt.RestartWhenUnreachable && _unreachableStreak >= _opt.UnreachableThreshold)
                    await TryRestartAsync("web console unreachable", ct);
                return;
        }
    }

    private async Task TryRestartAsync(string reason, CancellationToken ct)
    {
        // Restarting EC is pointless until SQL is back; keep waiting and retry next tick.
        if (!string.IsNullOrWhiteSpace(_opt.SqlHost) && !await SqlReachableAsync(ct))
        {
            _log.LogWarning("SQL Server {Host}:{Port} is not accepting connections yet; holding off restart",
                _opt.SqlHost, _opt.SqlPort);
            return;
        }

        while (_restartHistory.Count > 0 && _restartHistory.Peek() < DateTime.UtcNow.AddHours(-24))
            _restartHistory.Dequeue();
        if (_restartHistory.Count >= _opt.MaxRestartsPerDay)
        {
            _log.LogError("Restart needed ({Reason}) but limit of {Max} restarts in 24h reached; not restarting",
                reason, _opt.MaxRestartsPerDay);
            return;
        }

        if (_opt.DryRun)
        {
            _log.LogWarning("[DRY RUN] Would restart Endpoint Central now ({Reason})", reason);
            _dbErrorStreak = _unreachableStreak = 0;
            _cooldownUntil = DateTime.UtcNow.AddSeconds(_opt.CooldownAfterRestartSeconds);
            return;
        }

        _log.LogWarning("Restarting Endpoint Central: {Reason}", reason);
        _restartHistory.Enqueue(DateTime.UtcNow);
        var ok = await _restarter.RestartAsync(ct);

        _dbErrorStreak = _unreachableStreak = 0;
        _cooldownUntil = DateTime.UtcNow.AddSeconds(_opt.CooldownAfterRestartSeconds);
        _log.LogInformation("{Outcome}; next check after {Until:u}",
            ok ? "Restart completed" : "Restart FAILED", _cooldownUntil);
    }

    private async Task<bool> SqlReachableAsync(CancellationToken ct)
    {
        try
        {
            using var tcp = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            await tcp.ConnectAsync(_opt.SqlHost!, _opt.SqlPort, cts.Token);
            return true;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }
}
