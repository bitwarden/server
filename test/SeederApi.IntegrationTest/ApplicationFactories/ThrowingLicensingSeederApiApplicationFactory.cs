using Bit.Core.Billing.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

/// <summary>
/// The default SeederApi host, except that constructing <see cref="ILicensingService"/> throws, as it does when no
/// licensing certificate is configured.
/// </summary>
public class ThrowingLicensingSeederApiApplicationFactory : SeederApiApplicationFactory
{
    /// <summary>
    /// Builds the host and creates its database schema.
    /// </summary>
    public ThrowingLicensingSeederApiApplicationFactory()
        : base(DefaultOptions with
        {
            ConfigureServices = services =>
            {
                services.RemoveAll<ILicensingService>();
                services.AddSingleton<ILicensingService>(_ => throw new Exception("Invalid licensing certificate."));
            }
        })
    {
    }
}
