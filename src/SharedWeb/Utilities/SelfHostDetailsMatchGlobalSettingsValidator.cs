using Bit.Core.Settings;
using Bitwarden.Server.Sdk.Environment.Setup;
using Microsoft.Extensions.Options;

namespace Bit.SharedWeb.Utilities;

/// <summary>
/// Fails when <see cref="SelfHostDetails"/> and <see cref="GlobalSettings"/> disagree on whether the
/// service is self-hosted.
/// </summary>
/// <remarks>
/// While call sites move from <c>GlobalSettings.SelfHosted</c> to <c>IBitwardenEnvironment.SelfHosted</c>,
/// both must give the same answer. A mismatch means another configuration of <see cref="SelfHostDetails"/>
/// overrode <see cref="ConfigureSelfHostDetailsFromGlobalSettings"/>, so fail at startup instead of letting
/// part of the service take the cloud path on a self-hosted install.
/// </remarks>
internal sealed class SelfHostDetailsMatchGlobalSettingsValidator : IValidateOptions<SelfHostDetails>
{
    private readonly GlobalSettings _globalSettings;

    public SelfHostDetailsMatchGlobalSettingsValidator(GlobalSettings globalSettings)
    {
        _globalSettings = globalSettings;
    }

    public ValidateOptionsResult Validate(string? name, SelfHostDetails options)
    {
#pragma warning disable BWP0002 // Comparing against the deprecated value is the purpose of this validator.
        var globalSettingsSelfHosted = _globalSettings.SelfHosted;
#pragma warning restore BWP0002

        if (options.SelfHosted == globalSettingsSelfHosted)
        {
            return ValidateOptionsResult.Success;
        }

        return ValidateOptionsResult.Fail(
            $"IBitwardenEnvironment.SelfHosted is {options.SelfHosted} but GlobalSettings.SelfHosted is " +
            $"{globalSettingsSelfHosted}. Something configured SelfHostDetails differently from globalSettings:selfHosted.");
    }
}
