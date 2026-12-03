using System.Net.Http;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace ECWatchdog;

public enum ProbeStatus { Healthy, DatabaseError, Unreachable }

public sealed record ProbeResult(ProbeStatus Status, string Detail);

public sealed class PageProbe : IDisposable
{
    private readonly WatchdogOptions _opt;
    private readonly HttpClient _http;
    private readonly List<Regex> _patterns;

    public PageProbe(IOptions<WatchdogOptions> options)
    {
        _opt = options.Value;

        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
            UseCookies = true,
        };
        if (_opt.IgnoreCertificateErrors)
            handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;

        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(_opt.RequestTimeoutSeconds) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ECWatchdog/1.0");

        _patterns = _opt.ErrorPatterns
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => new Regex(p, RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled,
                                   TimeSpan.FromSeconds(2)))
            .ToList();
    }

    public async Task<ProbeResult> CheckAsync(CancellationToken ct)
    {
        string body;
        int code;
        try
        {
            // Read the body regardless of status code: the DB error page may come back as 200 or 500.
            using var resp = await _http.GetAsync(_opt.Url, ct);
            code = (int)resp.StatusCode;
            body = await resp.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return new ProbeResult(ProbeStatus.Unreachable, $"{_opt.Url} did not respond: {ex.Message}");
        }

        foreach (var re in _patterns)
        {
            var m = re.Match(body);
            if (m.Success)
            {
                var snippet = Regex.Replace(m.Value, @"\s+", " ");
                if (snippet.Length > 200) snippet = snippet[..200] + "...";
                return new ProbeResult(ProbeStatus.DatabaseError,
                    $"HTTP {code}, matched pattern /{re}/ -> \"{snippet}\"");
            }
        }

        return new ProbeResult(ProbeStatus.Healthy, $"HTTP {code}, {body.Length} bytes, no error pattern matched");
    }

    public void Dispose() => _http.Dispose();
}
