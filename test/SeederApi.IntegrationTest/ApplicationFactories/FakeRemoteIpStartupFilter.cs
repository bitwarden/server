using System.Net;

namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

/// <summary>
/// Sets the remote IP address of every request that has none to <see cref="WhitelistedIp"/>.
/// </summary>
internal sealed class FakeRemoteIpStartupFilter : IStartupFilter
{
    internal const string WhitelistedIp = "1.1.1.1";

    private static readonly IPAddress _whitelistedAddress = IPAddress.Parse(WhitelistedIp);

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            // The test server sends no remote address, and the rate limiter needs one.
            app.Use(async (context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress ??= _whitelistedAddress;
                await nextMiddleware();
            });
            next(app);
        };
    }
}
