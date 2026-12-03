namespace ECWatchdog;

public sealed class WatchdogOptions
{
    /// <summary>Endpoint Central web console URL to probe.</summary>
    public string Url { get; set; } = "https://localhost:8383/";

    /// <summary>Accept self-signed / mismatched certs (normal for localhost on EC).</summary>
    public bool IgnoreCertificateErrors { get; set; } = true;

    /// <summary>Case-insensitive regular expressions. If any matches the page body, it counts as a DB error page.</summary>
    public List<string> ErrorPatterns { get; set; } = new();

    public int CheckIntervalSeconds { get; set; } = 60;
    public int RequestTimeoutSeconds { get; set; } = 30;

    /// <summary>Consecutive DB-error checks required before restarting.</summary>
    public int FailureThreshold { get; set; } = 3;

    /// <summary>Also restart if the web console doesn't respond at all (off by default).</summary>
    public bool RestartWhenUnreachable { get; set; } = false;
    public int UnreachableThreshold { get; set; } = 10;

    /// <summary>Service short names or display names, tried in order; the first one that exists is restarted.</summary>
    public List<string> ServiceNames { get; set; } = new();

    public int StopTimeoutSeconds { get; set; } = 300;
    public int StartTimeoutSeconds { get; set; } = 300;

    /// <summary>If the service hangs in StopPending, kill its process tree so it can be started again.</summary>
    public bool KillProcessOnStopTimeout { get; set; } = true;

    /// <summary>After a restart, wait this long before checking again (EC takes several minutes to come up).</summary>
    public int CooldownAfterRestartSeconds { get; set; } = 900;

    /// <summary>Safety valve against restart loops.</summary>
    public int MaxRestartsPerDay { get; set; } = 6;

    /// <summary>
    /// Optional: SQL Server host and port. If set, a restart only happens once SQL is accepting TCP
    /// connections again, since restarting EC while SQL is still down accomplishes nothing.
    /// </summary>
    public string? SqlHost { get; set; }
    public int SqlPort { get; set; } = 1433;

    /// <summary>Log what would happen but never touch the service.</summary>
    public bool DryRun { get; set; } = false;

    public string LogDirectory { get; set; } = @"%ProgramData%\ECWatchdog";
}
