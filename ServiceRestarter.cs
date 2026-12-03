using System.Diagnostics;
using System.Management;
using System.ServiceProcess;
using Microsoft.Extensions.Options;

namespace ECWatchdog;

public sealed class ServiceRestarter
{
    private readonly WatchdogOptions _opt;
    private readonly ILogger<ServiceRestarter> _log;

    public ServiceRestarter(IOptions<WatchdogOptions> options, ILogger<ServiceRestarter> log)
    {
        _opt = options.Value;
        _log = log;
    }

    /// <summary>Finds the first configured service that exists, matching short name or display name.</summary>
    public ServiceController? FindService()
    {
        var all = ServiceController.GetServices();
        ServiceController? hit = null;
        foreach (var wanted in _opt.ServiceNames)
        {
            hit = all.FirstOrDefault(s =>
                s.ServiceName.Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
                s.DisplayName.Equals(wanted, StringComparison.OrdinalIgnoreCase));
            if (hit != null) break;
        }
        foreach (var s in all)
            if (!ReferenceEquals(s, hit)) s.Dispose();
        return hit;
    }

    public async Task<bool> RestartAsync(CancellationToken ct)
    {
        using var svc = FindService();
        if (svc == null)
        {
            _log.LogError("None of the configured services were found: {Names}", string.Join(", ", _opt.ServiceNames));
            return false;
        }

        _log.LogWarning("Restarting service '{Display}' ({Name}), current state {State}",
            svc.DisplayName, svc.ServiceName, svc.Status);

        // ---- Stop ----
        svc.Refresh();
        if (svc.Status != ServiceControllerStatus.Stopped)
        {
            if (svc.Status != ServiceControllerStatus.StopPending)
            {
                try { svc.Stop(); }
                catch (InvalidOperationException ex) { _log.LogWarning(ex, "Stop request failed"); }
            }

            if (!await WaitForStatusAsync(svc, ServiceControllerStatus.Stopped, _opt.StopTimeoutSeconds, ct))
            {
                if (!_opt.KillProcessOnStopTimeout)
                {
                    _log.LogError("Service did not stop within {Sec}s; giving up this attempt", _opt.StopTimeoutSeconds);
                    return false;
                }
                KillServiceProcess(svc.ServiceName);
                if (!await WaitForStatusAsync(svc, ServiceControllerStatus.Stopped, 60, ct))
                {
                    _log.LogError("Service still not stopped after killing its process");
                    return false;
                }
            }
        }
        _log.LogInformation("Service stopped");

        // Small pause so ports/file handles are released before the start.
        await Task.Delay(TimeSpan.FromSeconds(10), ct);

        // ---- Start ----
        try { svc.Start(); }
        catch (InvalidOperationException ex)
        {
            _log.LogError(ex, "Start request failed");
            return false;
        }

        if (!await WaitForStatusAsync(svc, ServiceControllerStatus.Running, _opt.StartTimeoutSeconds, ct))
        {
            _log.LogError("Service did not reach Running within {Sec}s (state {State})", _opt.StartTimeoutSeconds, svc.Status);
            return false;
        }

        _log.LogWarning("Service '{Display}' restarted successfully", svc.DisplayName);
        return true;
    }

    private static async Task<bool> WaitForStatusAsync(ServiceController svc, ServiceControllerStatus target, int timeoutSec, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSec);
        while (DateTime.UtcNow < deadline)
        {
            svc.Refresh();
            if (svc.Status == target) return true;
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
        svc.Refresh();
        return svc.Status == target;
    }

    private void KillServiceProcess(string serviceName)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                $"SELECT ProcessId FROM Win32_Service WHERE Name = '{serviceName.Replace("'", "\\'")}'");
            foreach (ManagementObject mo in searcher.Get())
            {
                var pid = Convert.ToInt32(mo["ProcessId"]);
                if (pid <= 0) continue;
                using var p = Process.GetProcessById(pid);
                _log.LogWarning("Killing hung service process {Name} (PID {Pid}) and its child processes", p.ProcessName, pid);
                // wrapper.exe launches java.exe, so the whole tree must go.
                p.Kill(entireProcessTree: true);
                p.WaitForExit(30000);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Failed to kill service process");
        }
    }
}
