using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.UserFeatures.WebAuthnLogin.Implementations;
using Bit.Core.Auth.Utilities;
using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.Settings;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Fido2NetLib;
using Fido2NetLib.Objects;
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
        sutProvider.GetDependency<IGlobalSettings>().WebAuthn = new Core.Settings.GlobalSettings.WebAuthnSettings();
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
        sutProvider.GetDependency<IGlobalSettings>().WebAuthn = new Core.Settings.GlobalSettings.WebAuthnSettings();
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
    /// The registration options list the server's accepted key algorithms in preference order, so the authenticator
    /// creates the passkey with the first one it supports.
    /// </summary>
    [Theory, BitAutoData]
    internal async Task RequestsAlgorithmsInPreferenceOrder(SutProvider<GetWebAuthnLoginCredentialCreateOptionsCommand> sutProvider, User user)
    {
        // Arrange
        sutProvider.GetDependency<IGlobalSettings>().WebAuthn = new Core.Settings.GlobalSettings.WebAuthnSettings();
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

    [Theory, BitAutoData]
    internal async Task ExcludedAlgorithms_RequestsOtherAlgorithmsInPreferenceOrder(
        SutProvider<GetWebAuthnLoginCredentialCreateOptionsCommand> sutProvider, User user)
    {
        // Arrange
        sutProvider.GetDependency<IGlobalSettings>().WebAuthn = new Core.Settings.GlobalSettings.WebAuthnSettings
        {
            ExcludedRegistrationAlgorithms = [COSE.Algorithm.ES256, COSE.Algorithm.EdDSA],
        };
        sutProvider.GetDependency<IWebAuthnCredentialRepository>()
            .GetManyByUserIdAsync(user.Id)
            .Returns(new List<WebAuthnCredential>());
        var expected = WebAuthnCredentialAlgorithms.PreferenceOrder
            .Where(p => p.Alg is not (COSE.Algorithm.ES256 or COSE.Algorithm.EdDSA));

        // Act
        await sutProvider.Sut.GetWebAuthnLoginCredentialCreateOptionsAsync(user);

        // Assert
        sutProvider.GetDependency<IFido2>()
            .Received(1)
            .RequestNewCredential(Arg.Is<RequestNewCredentialParams>(p => p.PubKeyCredParams.SequenceEqual(expected)));
    }

    [Theory, BitAutoData]
    internal async Task EveryAlgorithmExcluded_ThrowsBadRequestException(
        SutProvider<GetWebAuthnLoginCredentialCreateOptionsCommand> sutProvider, User user)
    {
        // Arrange
        sutProvider.GetDependency<IGlobalSettings>().WebAuthn = new Core.Settings.GlobalSettings.WebAuthnSettings
        {
            ExcludedRegistrationAlgorithms = [.. WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg)],
        };
        sutProvider.GetDependency<IWebAuthnCredentialRepository>()
            .GetManyByUserIdAsync(user.Id)
            .Returns(new List<WebAuthnCredential>());

        // Act & Assert
        await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.GetWebAuthnLoginCredentialCreateOptionsAsync(user));
        sutProvider.GetDependency<IFido2>()
            .DidNotReceiveWithAnyArgs()
            .RequestNewCredential(default!);
    }
}
