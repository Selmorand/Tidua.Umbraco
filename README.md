# Tidua.Umbraco

Delivery-only ASP.NET Core middleware for [Tidua](https://tidua.report), the AI-discoverability auditor. Branded for Umbraco — works on **any ASP.NET Core 9 app** (Umbraco v14+, Sitecore on .NET, custom MVC, Blazor Server).

This package does one thing: it intercepts your app's HTML responses, calls the Tidua bridge API for approved fixes, and rewrites `<head>` with the injected JSON-LD and meta tags before the bytes leave the server. **Audits run in the Tidua dashboard, not in your CMS.**

## Installation

```bash
dotnet add package Tidua.Umbraco
```

## Setup

**1.** Add your project's API key to `appsettings.json`:

```json
{
  "Tidua": {
    "ApiKey": "rfk_your_project_key_here"
  }
}
```

Find your key in the Tidua dashboard under **Project Settings → Bridge API Key**.

**2.** Register the services and the middleware in `Program.cs`:

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.CreateUmbracoBuilder()
    .AddBackOffice()
    .AddWebsite()
    .AddDeliveryApi()
    .AddComposers()
    .Build();

// Add this:
builder.Services.AddTidua(builder.Configuration);

var app = builder.Build();
await app.BootUmbracoAsync();

// And this — BEFORE app.UseUmbraco() so it wraps the entire response pipeline:
app.UseTidua();

app.UseUmbraco()
    .WithMiddleware(u => {
        u.UseBackOffice();
        u.UseWebsite();
    })
    .WithEndpoints(u => {
        u.UseInstallerEndpoints();
        u.UseBackOfficeEndpoints();
        u.UseWebsiteEndpoints();
    });

await app.RunAsync();
```

That's it. Every front-end HTML response now gets approved Tidua fixes injected into `<head>`.

## How it works

On every request:

1. Middleware checks if the request is eligible — front-end GET/HEAD only; skips `/umbraco`, `/umbraco-api`, `/umbraco/management`.
2. Buffers the downstream response body into a `MemoryStream`.
3. After downstream completes, checks `Content-Type: text/html` and `200 OK` — anything else passes through unchanged.
4. Calls `GET /api/refactor?url=<request-url>&key=<key>` and `GET /api/refactor/profile?key=<key>` in parallel.
5. Builds the injection — JSON-LD blocks, meta description, og:title, Organization profile.
6. Rewrites `<head>` and writes the modified bytes to the original response stream.

All bridge responses are cached in-process via `IMemoryCache` (15 min TTL for success, 60s for errors).

## Failure mode

If the bridge is unreachable, returns an error, times out (3s default), or the response isn't HTML — **the response goes out unchanged**. The middleware never blocks, never errors the page, never breaks Umbraco. Worst case: a few minutes of slightly degraded scores until the bridge is back.

## Configuration

| Setting | Default | Description |
|---|---|---|
| `Tidua:ApiKey` | (required) | Per-project bridge API key |
| `Tidua:ApiBase` | `https://tidua.report` | Bridge API base URL |
| `Tidua:CacheTtl` | `00:15:00` | TTL for successful bridge responses |
| `Tidua:ErrorCacheTtl` | `00:01:00` | TTL for error responses (avoids hammering) |
| `Tidua:HttpTimeout` | `00:00:03` | Bridge HTTP request timeout |
| `Tidua:Debug` | `false` | Emit `<!-- Tidua ... -->` diagnostic comment in view-source |

## Debug comment

Set `Tidua:Debug` to `true` (or just use Development environment with your own logic) and every page gets:

```html
<!-- Tidua 0.1.0 | url=https://example.com/ | fixes=12 codes=10 jsonld=8 meta=1 og=1 profile=yes -->
```

When something's wrong, the same comment shows why:

```html
<!-- Tidua ... | bridge-error=http404 -->
<!-- Tidua ... | bridge-error=http403 -->
<!-- Tidua ... | bridge-error=timeout -->
```

The comment never reveals the API key — it stays in `appsettings.json` and is sent server-to-server only.

## Compatibility

| Host | Supported | Notes |
|---|---|---|
| Umbraco v14+ | ✓ | Primary target. `.NET 9`. |
| Sitecore on .NET | ✓ | Works as long as you can register middleware in the pipeline |
| Plain ASP.NET Core MVC / Razor Pages | ✓ | No CMS-specific code in the middleware |
| Blazor Server | ✓ | Buffers SSR responses |
| Blazor WebAssembly | ✗ | Pure-client app — no server response to modify. Inject from your hosting app instead. |
| Static site (no .NET server) | ✗ | Use the build-time injection script or the WordPress plugin instead. |

## License

MIT. See [LICENSE](LICENSE).
