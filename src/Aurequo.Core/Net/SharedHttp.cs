using System.Net;

namespace Aurequo.Core.Net;

/// <summary>
/// Provides a shared, lightweight HttpClient with optimized connection pooling,
/// short connect timeouts (5s), and overall request timeouts (10s) to prevent
/// hanging background requests or socket exhaustion.
/// </summary>
public static class SharedHttp
{
    private static readonly Lazy<HttpClient> LazyClient = new(() =>
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(5),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            MaxConnectionsPerServer = 4
        };

        return new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
    });

    public static HttpClient Client => LazyClient.Value;
}
