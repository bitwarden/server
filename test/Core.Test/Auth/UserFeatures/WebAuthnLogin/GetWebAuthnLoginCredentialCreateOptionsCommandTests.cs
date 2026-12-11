using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.Services;
using Bit.Core.Auth.UserFeatures.WebAuthnLogin.Implementations;
using Bit.Core.Auth.Utilities;
using Bit.Core.Entities;
using Bit.Core.Test.Auth.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Fido2NetLib;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Auth.UserFeatures.WebAuthnLogin;

[SutProviderCustomize]
public class GetWebAuthnLoginCredentialCreateOptionsTests
{
    [Theory, BitAutoData]
    internal async Task NoExistingCredentials_ReturnsOptionsWithoutExcludedCredentials(SutProvider<GetWebAuthnLoginCredentialCreateOptionsCommand> sutProvider, User user)
    {
        // Arrange
        sutProvider.GetDependency<IWebAuthnCredentialRepository>()
            .GetManyByUserIdAsync(user.Id)
            .Returns(new List<WebAuthnCredential>());

        // Act
        var result = await sutProvider.Sut.GetWebAuthnLoginCredentialCreateOptionsAsync(user);

        // Assert
        sutProvider.GetDependency<IFido2>()
            .Received()
            .RequestNewCredential(Arg.Is<RequestNewCredentialParams>(p => p.ExcludeCredentials.Count == 0));
    }

    [Theory, BitAutoData]
    internal async Task HasExistingCredential_ReturnsOptionsWithExcludedCredential(SutProvider<GetWebAuthnLoginCredentialCreateOptionsCommand> sutProvider, User user, WebAuthnCredential credential)
    {
        // Arrange
        sutProvider.GetDependency<IWebAuthnCredentialRepository>()
            .GetManyByUserIdAsync(user.Id)
            .Returns(new List<WebAuthnCredential> { credential });

        // Act
        var result = await sutProvider.Sut.GetWebAuthnLoginCredentialCreateOptionsAsync(user);

        // Assert
        sutProvider.GetDependency<IFido2>()
            .Received()
            .RequestNewCredential(Arg.Is<RequestNewCredentialParams>(p => p.ExcludeCredentials.Count == 1));
    }

    /// <summary>
    /// With an allowlist that leaves out EdDSA, the registration options keep the preference order and leave out every other
    /// algorithm, so the authenticator cannot select EdDSA.
    /// </summary>
    [Theory, BitAutoData]
    internal async Task AlgorithmAllowlist_AdvertisesOnlyAllowedAlgorithms(
        SutProvider<GetWebAuthnLoginCredentialCreateOptionsCommand> sutProvider, User user)
    {
        // Arrange
        sutProvider.SetDependency<IWebAuthnAlgorithmPolicy>(
                WebAuthnAlgorithmPolicyTestHelpers.Create(WebAuthnAlgorithmPolicyTestHelpers.RestrictedAllowlist),
                WebAuthnAlgorithmPolicyTestHelpers.ParameterName)
            .Create();
        sutProvider.GetDependency<IWebAuthnCredentialRepository>()
            .GetManyByUserIdAsync(user.Id)
            .Returns(new List<WebAuthnCredential>());

        // Act
        await sutProvider.Sut.GetWebAuthnLoginCredentialCreateOptionsAsync(user);

        // Assert
        sutProvider.GetDependency<IFido2>()
            .Received(1)
            .RequestNewCredential(Arg.Is<RequestNewCredentialParams>(p =>
                p.PubKeyCredParams.Select(c => c.Alg).SequenceEqual(WebAuthnAlgorithmPolicyTestHelpers.RestrictedPreferenceOrder())));
    }

    /// <summary>
    /// The registration options list the server's accepted key algorithms in preference order, so the authenticator
    /// creates the passkey with the first one it supports.
    /// </summary>
    [Theory, BitAutoData]
    internal async Task RequestsAlgorithmsInPreferenceOrder(SutProvider<GetWebAuthnLoginCredentialCreateOptionsCommand> sutProvider, User user)
    {
        // Arrange - without an allowlist, the policy offers the whole preference order.
        sutProvider.SetDependency<IWebAuthnAlgorithmPolicy>(WebAuthnAlgorithmPolicyTestHelpers.Create(null),
            WebAuthnAlgorithmPolicyTestHelpers.ParameterName).Create();
        sutProvider.GetDependency<IWebAuthnCredentialRepository>()
            .GetManyByUserIdAsync(user.Id)
            .Returns(new List<WebAuthnCredential>());

        // Act
        await sutProvider.Sut.GetWebAuthnLoginCredentialCreateOptionsAsync(user);

        // Assert
        sutProvider.GetDependency<IFido2>()
            .Received(1)
            .RequestNewCredential(Arg.Is<RequestNewCredentialParams>(p =>
                p.PubKeyCredParams.SequenceEqual(WebAuthnCredentialAlgorithms.PreferenceOrder)));
    }
}
