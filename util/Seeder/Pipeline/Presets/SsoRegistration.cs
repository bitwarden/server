using Bit.Core.AdminConsole.Enums;
using Bit.Core.Auth.Enums;
using Bit.Seeder.Models;

namespace Bit.Seeder.Pipeline.Presets;

internal sealed class SsoRegistration : IPresetRegistration
{
    IEnumerable<string> IPresetRegistration.OrganizationOnlyFields(SeedPreset preset)
    {
        if (preset.Sso is not null)
        {
            yield return "sso";
        }
    }

    void IPresetRegistration.Validate(OrganizationPreset preset)
    {
        var sso = preset.Blocks.Sso;
        if (sso is null)
        {
            return;
        }

        var isKeyConnector = string.Equals(sso.EncryptionType, "keyConnector", StringComparison.OrdinalIgnoreCase);
        if (!isKeyConnector)
        {
            if (sso.KeyConnectorUrl is not null)
            {
                throw preset.Rejected(
                    "has 'sso.keyConnectorUrl' but 'sso.encryptionType' is not 'keyConnector'. " +
                    "Remove the URL, or set 'encryptionType' to 'keyConnector'.");
            }

            return;
        }

        if (!Uri.TryCreate(sso.KeyConnectorUrl, UriKind.Absolute, out var url) ||
            (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            throw preset.Rejected(
                "has 'sso.encryptionType' 'keyConnector' without a valid 'sso.keyConnectorUrl'. " +
                "Set it to the absolute http(s) URL of the Key Connector service.");
        }

        if (!string.Equals(sso.Provider ?? "saml", "saml", StringComparison.OrdinalIgnoreCase))
        {
            throw preset.Rejected(
                $"has a Key Connector SSO config with provider '{sso.Provider}'. " +
                "The Seeder writes SSO configs only for 'saml'; set 'sso.provider' to 'saml'.");
        }

        if (!preset.IsEnterprise)
        {
            throw preset.Rejected(
                $"has a Key Connector SSO config on plan '{preset.Organization.PlanType}', which can't use Key Connector. " +
                "Use an enterprise plan.");
        }

        var missing = new[] { PolicyType.SingleOrg, PolicyType.RequireSso }.Except(preset.EnabledPolicies).ToList();
        if (missing.Count > 0)
        {
            throw preset.Rejected(
                $"has a Key Connector SSO config without {string.Join(", ", missing)}. " +
                "The server requires the singleOrg and requireSso policies for Key Connector; add them to 'policies.enable'.");
        }
    }

    void IPresetRegistration.Register(OrganizationPreset preset, RecipeBuilder builder)
    {
        var sso = preset.Blocks.Sso;
        if (sso is null)
        {
            return;
        }

        builder.WithSso(
            sso.Identifier ?? throw preset.Rejected("has an 'sso' block without an 'identifier'."),
            sso.Provider,
            ParseMemberDecryptionType(sso.EncryptionType),
            sso.KeyConnectorUrl);
    }

    private static MemberDecryptionType ParseMemberDecryptionType(string? encryptionType) =>
        encryptionType?.ToLowerInvariant() switch
        {
            null or "" or "masterpassword" => MemberDecryptionType.MasterPassword,
            "trusteddevices" or "trusteddeviceencryption" => MemberDecryptionType.TrustedDeviceEncryption,
            "keyconnector" => MemberDecryptionType.KeyConnector,
            _ => throw new InvalidOperationException(
                $"Unknown SSO encryptionType '{encryptionType}'. Valid values: masterPassword, trustedDevices, keyConnector.")
        };
}
