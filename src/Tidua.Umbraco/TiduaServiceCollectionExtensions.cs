using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Tidua.Umbraco;

public static class TiduaServiceCollectionExtensions
{
    /// <summary>
    /// Register the Tidua bridge client and required infrastructure (memory cache,
    /// HttpClient factory, options binding). Pair with <c>app.UseTidua()</c>.
    /// </summary>
    /// <param name="services">DI container.</param>
    /// <param name="configuration">App configuration. The middleware reads the "Tidua" section.</param>
    public static IServiceCollection AddTidua(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<TiduaOptions>()
                .Bind(configuration.GetSection("Tidua"))
                .ValidateOnStart();

        services.AddMemoryCache();

        services.AddHttpClient<TiduaBridgeClient>(client =>
        {
            // Total timeout is enforced per-request inside the client via CancellationTokenSource,
            // but set a generous outer ceiling here too.
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        return services;
    }

    /// <summary>
    /// Programmatic registration without IConfiguration — useful for tests
    /// or apps that build options directly.
    /// </summary>
    public static IServiceCollection AddTidua(this IServiceCollection services, Action<TiduaOptions> configure)
    {
        services.AddOptions<TiduaOptions>()
                .Configure(configure)
                .ValidateOnStart();

        services.AddMemoryCache();

        services.AddHttpClient<TiduaBridgeClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        return services;
    }
}
