namespace Tidua.Umbraco;

/// <summary>
/// Configuration for the Tidua delivery middleware. Bound from the "Tidua" section
/// of appsettings.json (or any IConfiguration source).
/// </summary>
public class TiduaOptions
{
    /// <summary>
    /// Bridge API base URL. Defaults to production.
    /// </summary>
    public string ApiBase { get; set; } = "https://tidua.report";

    /// <summary>
    /// Per-project bridge API key. Found in the Tidua dashboard under
    /// Project Settings → Bridge API Key. Required — without it the middleware
    /// is a no-op pass-through.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// How long to cache successful bridge responses in process memory.
    /// Default 15 minutes — matches the Cloudflare Worker behaviour.
    /// </summary>
    public TimeSpan CacheTtl { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// HTTP timeout for bridge calls. On timeout the middleware emits no
    /// injection for that page and the response goes out unchanged.
    /// Default 3 seconds.
    /// </summary>
    public TimeSpan HttpTimeout { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Cache duration for error responses (non-200, timeouts). Short cache
    /// avoids hammering a flapping bridge but recovers quickly. Default 60 seconds.
    /// </summary>
    public TimeSpan ErrorCacheTtl { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// When true, emits an HTML comment in every front-end response showing
    /// what the middleware did. Off by default — turn on in development or
    /// when diagnosing a single-page injection issue.
    /// </summary>
    public bool Debug { get; set; }
}
