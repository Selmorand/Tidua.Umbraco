using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Tidua.Umbraco;

/// <summary>
/// ASP.NET Core middleware that buffers the downstream HTML response,
/// calls the Tidua bridge for approved fixes + site-wide profile, and rewrites
/// &lt;head&gt; with the injected JSON-LD and meta tags before sending.
///
/// Fails open: any bridge error, non-HTML response, or unexpected state results
/// in the original response being passed through unchanged.
/// </summary>
public class TiduaInjectionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly TiduaBridgeClient _bridge;
    private readonly IOptionsMonitor<TiduaOptions> _options;
    private readonly ILogger<TiduaInjectionMiddleware> _logger;

    public TiduaInjectionMiddleware(
        RequestDelegate next,
        TiduaBridgeClient bridge,
        IOptionsMonitor<TiduaOptions> options,
        ILogger<TiduaInjectionMiddleware> logger)
    {
        _next = next;
        _bridge = bridge;
        _options = options;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        // Cheap skip-cases before allocating buffers.
        if (ShouldSkip(context))
        {
            await _next(context);
            return;
        }

        var originalBody = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Response.Body = buffer;

        try
        {
            await _next(context);
        }
        catch
        {
            // Restore body and rethrow — never swallow downstream errors.
            context.Response.Body = originalBody;
            throw;
        }

        context.Response.Body = originalBody;

        // Only modify successful HTML responses.
        var isHtml = context.Response.ContentType?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true;
        var isSuccess = context.Response.StatusCode == StatusCodes.Status200OK;

        if (!isHtml || !isSuccess || buffer.Length == 0)
        {
            buffer.Position = 0;
            await buffer.CopyToAsync(originalBody, context.RequestAborted);
            return;
        }

        // Read the buffered HTML using the encoding declared in the response.
        var encoding = ResolveEncoding(context.Response.ContentType);
        buffer.Position = 0;
        using var reader = new StreamReader(buffer, encoding, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var html = await reader.ReadToEndAsync(context.RequestAborted);

        // Quick early-out — if the HTML has no </head>, we have nothing to do.
        if (!html.Contains("</head>", StringComparison.OrdinalIgnoreCase))
        {
            buffer.Position = 0;
            await buffer.CopyToAsync(originalBody, context.RequestAborted);
            return;
        }

        var opts = _options.CurrentValue;
        var pageUrl = BuildPageUrl(context);

        var fixesTask = _bridge.GetFixesAsync(pageUrl, context.RequestAborted);
        var profileTask = _bridge.GetProfileAsync(context.RequestAborted);
        await Task.WhenAll(fixesTask, profileTask);

        var modified = TiduaInjector.Inject(html, fixesTask.Result, profileTask.Result, out var result);

        if (opts.Debug)
        {
            modified = InsertDebugComment(modified, pageUrl, result);
        }

        // Content-Length is computed below — clear what downstream set (likely the
        // original byte count). Encoding mirrors the downstream response.
        var bytes = encoding.GetBytes(modified);
        context.Response.ContentLength = bytes.Length;
        await context.Response.Body.WriteAsync(bytes, context.RequestAborted);
    }

    private static bool ShouldSkip(HttpContext context)
    {
        var path = context.Request.Path;

        // Skip Umbraco back-office and API routes — these aren't customer-facing pages
        // and modifying them could break the admin UI.
        if (path.StartsWithSegments("/umbraco", StringComparison.OrdinalIgnoreCase)) return true;
        if (path.StartsWithSegments("/umbraco-api", StringComparison.OrdinalIgnoreCase)) return true;
        if (path.StartsWithSegments("/umbraco/management", StringComparison.OrdinalIgnoreCase)) return true;

        // Skip the bridge endpoints if the host is somehow the Tidua app itself — defensive.
        if (path.StartsWithSegments("/api/refactor", StringComparison.OrdinalIgnoreCase)) return true;

        // Skip non-GET / non-HEAD requests — no point modifying POST responses.
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            return true;
        }

        return false;
    }

    private static string BuildPageUrl(HttpContext context)
    {
        var req = context.Request;
        var sb = new StringBuilder();
        sb.Append(req.Scheme).Append("://").Append(req.Host.Value);
        sb.Append(req.PathBase.Value).Append(req.Path.Value);
        if (req.QueryString.HasValue)
        {
            sb.Append(req.QueryString.Value);
        }
        return sb.ToString();
    }

    private static Encoding ResolveEncoding(string? contentType)
    {
        if (string.IsNullOrEmpty(contentType)) return Encoding.UTF8;
        // Parse charset= out of "text/html; charset=utf-8" etc.
        var idx = contentType.IndexOf("charset=", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return Encoding.UTF8;
        var charset = contentType[(idx + "charset=".Length)..].Trim().Trim('"', ';');
        try { return Encoding.GetEncoding(charset); }
        catch { return Encoding.UTF8; }
    }

    private static string InsertDebugComment(string html, string pageUrl, InjectionResult r)
    {
        var version = typeof(TiduaInjectionMiddleware).Assembly.GetName().Version?.ToString(3) ?? "?";
        var error = r.FixesError is { Length: > 0 } ? " | bridge-error=" + r.FixesError : "";
        var comment = $"\n<!-- Tidua {version} | url={pageUrl} | fixes={r.FixCount} codes={r.CodeCount} jsonld={r.JsonLdCount} meta={r.MetaCount} og={r.OgCount} profile={(r.HasProfile ? "yes" : "no")}{error} -->\n";
        var idx = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return idx < 0 ? html : html.Insert(idx, comment);
    }
}
