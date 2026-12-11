using Bit.Core.Settings;
using Bitwarden.Server.Sdk.Environment.Setup;
using Microsoft.Extensions.Options;

namespace Bit.SharedWeb.Utilities;

/// <summary>
/// Sets <see cref="SelfHostDetails"/>, and so <c>IBitwardenEnvironment</c>, from the bound
/// <see cref="GlobalSettings"/> instance.
/// </summary>
/// <remarks>
/// Reads the bound instance instead of configuration because <see cref="GlobalSettings"/> also applies
/// the development self-host override when a service hasn't registered <c>ConfigureDevSelfHostOverride()</c>.
/// Reading configuration would report cloud for those services when running locally as self-hosted.
/// </remarks>
internal sealed class ConfigureSelfHostDetailsFromGlobalSettings : IConfigureOptions<SelfHostDetails>
{
    private readonly GlobalSettings _globalSettings;

    public ConfigureSelfHostDetailsFromGlobalSettings(GlobalSettings globalSettings)
    {
        _globalSettings = globalSettings;
    }

    public void Configure(SelfHostDetails options)
    {
#pragma warning disable BWP0002 // The one place GlobalSettings.SelfHosted is mapped onto IBitwardenEnvironment.
        var selfHosted = _globalSettings.SelfHosted;
#pragma warning restore BWP0002

        if (!selfHosted)
        {
            options.MakeCloud();
            return;
        }

        options.MakeSelfHost(_globalSettings.LiteDeployment ? "lite" : "unknown");
    }
}
