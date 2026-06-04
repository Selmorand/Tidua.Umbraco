using System.Net.Http.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Tidua.Umbraco;

/// <summary>
/// Thin client for the Tidua bridge API with in-process memory cache.
/// Fail-soft: all failure modes return an object with the Error field set,
/// never throws to the calling middleware.
/// </summary>
public class TiduaBridgeClient
{
    private readonly HttpClient _http;
    private readonly IMemoryCache _cache;
    private readonly IOptionsMonitor<TiduaOptions> _options;
    private readonly ILogger<TiduaBridgeClient> _logger;

    private const string FixesCachePrefix = "tidua:fixes:";
    private const string ProfileCachePrefix = "tidua:profile:";

    public TiduaBridgeClient(
        HttpClient http,
        IMemoryCache cache,
        IOptionsMonitor<TiduaOptions> options,
        ILogger<TiduaBridgeClient> logger)
    {
        _http = http;
        _cache = cache;
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Fetch approved fixes for a given page URL. Domain-locked on the bridge side —
    /// the URL hostname must match (or be a subdomain of) the project's domain.
    /// </summary>
    public async Task<BridgeResponse> GetFixesAsync(string pageUrl, CancellationToken ct = default)
    {
        var opts = _options.CurrentValue;
        if (string.IsNullOrWhiteSpace(opts.ApiKey))
        {
            return new BridgeResponse { Error = "no-api-key" };
        }

        var cacheKey = FixesCachePrefix + pageUrl;
        if (_cache.TryGetValue(cacheKey, out BridgeResponse? cached) && cached is not null)
        {
            return cached;
        }

        var endpoint = $"{opts.ApiBase.TrimEnd('/')}/api/refactor"
                       + $"?url={Uri.EscapeDataString(pageUrl)}"
                       + $"&key={Uri.EscapeDataString(opts.ApiKey)}";

        var result = await FetchAsync<BridgeResponse>(endpoint, opts, ct);
        var ttl = result.Error is null ? opts.CacheTtl : opts.ErrorCacheTtl;
        _cache.Set(cacheKey, result, ttl);
        return result;
    }

    /// <summary>
    /// Fetch site-wide business profile. One per API key — same response across
    /// every page on the site, so it's cached separately.
    /// </summary>
    public async Task<ProfileResponse> GetProfileAsync(CancellationToken ct = default)
    {
        var opts = _options.CurrentValue;
        if (string.IsNullOrWhiteSpace(opts.ApiKey))
        {
            return new ProfileResponse { Error = "no-api-key" };
        }

        var cacheKey = ProfileCachePrefix + opts.ApiKey;
        if (_cache.TryGetValue(cacheKey, out ProfileResponse? cached) && cached is not null)
        {
            return cached;
        }

        var endpoint = $"{opts.ApiBase.TrimEnd('/')}/api/refactor/profile"
                       + $"?key={Uri.EscapeDataString(opts.ApiKey)}";

        var result = await FetchAsync<ProfileResponse>(endpoint, opts, ct);
        var ttl = result.Error is null ? opts.CacheTtl : opts.ErrorCacheTtl;
        _cache.Set(cacheKey, result, ttl);
        return result;
    }

    private async Task<T> FetchAsync<T>(string endpoint, TiduaOptions opts, CancellationToken ct)
        where T : class, new()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(opts.HttpTimeout);

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
            req.Headers.UserAgent.ParseAdd($"TiduaUmbraco/{typeof(TiduaBridgeClient).Assembly.GetName().Version}");

            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);

            if (!resp.IsSuccessStatusCode)
            {
                // Bridge returns JSON { error, message } on 4xx — try to surface it.
                var body = await SafeReadJson<T>(resp, cts.Token);
                if (body is null)
                {
                    return BuildError<T>($"http{(int)resp.StatusCode}");
                }
                // The DTOs have an Error property bound from "error".
                return body;
            }

            var data = await resp.Content.ReadFromJsonAsync<T>(cancellationToken: cts.Token);
            return data ?? BuildError<T>("invalid-json");
        }
        catch (OperationCanceledException)
        {
            return BuildError<T>("timeout");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogDebug(ex, "Tidua bridge transport error for {Endpoint}", endpoint);
            return BuildError<T>("transport: " + ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Tidua bridge unexpected error for {Endpoint}", endpoint);
            return BuildError<T>("unexpected: " + ex.Message);
        }
    }

    private static async Task<T?> SafeReadJson<T>(HttpResponseMessage resp, CancellationToken ct)
        where T : class
    {
        try
        {
            return await resp.Content.ReadFromJsonAsync<T>(cancellationToken: ct);
        }
        catch
        {
            return null;
        }
    }

    private static T BuildError<T>(string reason) where T : class, new()
    {
        var t = new T();
        switch (t)
        {
            case BridgeResponse b: b.Error = reason; break;
            case ProfileResponse p: p.Error = reason; break;
        }
        return t;
    }
}
