using Microsoft.AspNetCore.Builder;

namespace Tidua.Umbraco;

public static class TiduaApplicationBuilderExtensions
{
    /// <summary>
    /// Register the Tidua HTML response interceptor.
    ///
    /// Order matters: call this BEFORE <c>app.UseUmbraco()</c> (or any other
    /// middleware that generates the HTML you want to modify). The middleware
    /// wraps downstream output via response-buffering and rewrites &lt;head&gt;
    /// before the bytes leave the server.
    /// </summary>
    public static IApplicationBuilder UseTidua(this IApplicationBuilder app)
    {
        return app.UseMiddleware<TiduaInjectionMiddleware>();
    }
}
