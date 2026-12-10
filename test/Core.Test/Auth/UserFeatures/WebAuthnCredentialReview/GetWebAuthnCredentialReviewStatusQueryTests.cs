using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.UserFeatures.WebAuthnCredentialReview.Implementations;
using Bit.Core.Entities;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Fakes;
using Fido2NetLib.Objects;
using NSubstitute;
using Xunit;
using GlobalSettings = Bit.Core.Settings.GlobalSettings;

namespace Bit.Core.Test.Auth.UserFeatures.WebAuthnCredentialReview;

[SutProviderCustomize]
public class GetWebAuthnCredentialReviewStatusQueryTests
{
    private static readonly string[] _algorithmsNeedingReview = ["RS256"];

    /// <summary>
    /// When no algorithm needs review, no passkey can need review, so the query returns without a database read.
    /// </summary>
    [Theory, BitAutoData]
    public async Task GetReviewStatusAsync_SettingEmpty_BothFalseWithoutDatabaseRead(
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, []);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        SetTwoFactorKeys(user, authenticator.GetCosePublicKey());

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.False(status.LoginCredentialsNeedReview);
        Assert.False(status.TwoFactorCredentialsNeedReview);
        await sutProvider.GetDependency<IWebAuthnCredentialRepository>()
            .DidNotReceiveWithAnyArgs()
            .GetManyByUserIdAsync(default);
        await sutProvider.GetDependency<IPolicyRequirementQuery>()
            .DidNotReceiveWithAnyArgs()
            .GetAsyncVNext<RequireSsoPolicyRequirement>(default);
    }

    [Theory]
    [BitAutoData(COSE.Algorithm.RS256, true)]
    [BitAutoData(COSE.Algorithm.ES384, false)]
    public async Task GetReviewStatusAsync_OneLoginPasskey_LoginCredentialsNeedReviewMatchesSetting(
        COSE.Algorithm algorithm, bool expected,
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, _algorithmsNeedingReview);
        user.TwoFactorProviders = null;
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        SetLoginPasskeys(sutProvider, user, CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey()));

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.Equal(expected, status.LoginCredentialsNeedReview);
        Assert.False(status.TwoFactorCredentialsNeedReview);
    }

    [Theory, BitAutoData]
    public async Task GetReviewStatusAsync_OneOfManyLoginPasskeysListed_LoginCredentialsNeedReviewTrue(
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, _algorithmsNeedingReview);
        using var notListed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.ES384);
        using var listed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        SetLoginPasskeys(sutProvider, user,
            CoreHelpers.Base64UrlEncode(notListed.GetCosePublicKey()),
            CoreHelpers.Base64UrlEncode(listed.GetCosePublicKey()));

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.True(status.LoginCredentialsNeedReview);
    }

    /// <summary>
    /// A stored login passkey whose public key cannot be read has no algorithm, so it does not need review.
    /// </summary>
    [Theory, BitAutoData]
    public async Task GetReviewStatusAsync_UnreadableLoginPasskey_LoginCredentialsNeedReviewFalse(
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, Enum.GetNames<COSE.Algorithm>());
        SetLoginPasskeys(sutProvider, user, "AAAA");

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.False(status.LoginCredentialsNeedReview);
    }

    [Theory]
    [BitAutoData(COSE.Algorithm.RS256, true)]
    [BitAutoData(COSE.Algorithm.ES384, false)]
    public async Task GetReviewStatusAsync_OneTwoFactorPasskey_TwoFactorCredentialsNeedReviewMatchesSetting(
        COSE.Algorithm algorithm, bool expected,
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, _algorithmsNeedingReview);
        SetLoginPasskeys(sutProvider, user);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        SetTwoFactorKeys(user, authenticator.GetCosePublicKey());

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.False(status.LoginCredentialsNeedReview);
        Assert.Equal(expected, status.TwoFactorCredentialsNeedReview);
    }

    [Theory, BitAutoData]
    public async Task GetReviewStatusAsync_OneOfManyTwoFactorPasskeysListed_TwoFactorCredentialsNeedReviewTrue(
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, _algorithmsNeedingReview);
        SetLoginPasskeys(sutProvider, user);
        using var notListed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.ES384);
        using var listed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        SetTwoFactorKeys(user, notListed.GetCosePublicKey(), listed.GetCosePublicKey());

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.True(status.TwoFactorCredentialsNeedReview);
    }

    /// <summary>
    /// A stored 2FA passkey that cannot be read does not need review, and the query still returns.
    /// </summary>
    [Theory, BitAutoData]
    public async Task GetReviewStatusAsync_UnreadableTwoFactorPasskey_TwoFactorCredentialsNeedReviewFalse(
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, Enum.GetNames<COSE.Algorithm>());
        SetLoginPasskeys(sutProvider, user);
        // The serializer cannot write this shape, so the test writes the stored JSON directly.
        user.TwoFactorProviders = """{"7":{"Enabled":true,"MetaData":{"Key1":"not a key"}}}""";

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.False(status.TwoFactorCredentialsNeedReview);
    }

    /// <summary>
    /// While the user registers a first 2FA passkey, the provider holds only the registration options, and no
    /// 2FA passkey needs review.
    /// </summary>
    [Theory, BitAutoData]
    public async Task GetReviewStatusAsync_TwoFactorRegistrationPending_TwoFactorCredentialsNeedReviewFalse(
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, Enum.GetNames<COSE.Algorithm>());
        SetLoginPasskeys(sutProvider, user);
        SetTwoFactorMetaData(user, ("pending", "{\"challenge\":\"AAAA\"}"));

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.False(status.TwoFactorCredentialsNeedReview);
    }

    [Theory, BitAutoData]
    public async Task GetReviewStatusAsync_PasskeysOfBothKindsListed_BothTrue(
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, _algorithmsNeedingReview);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        SetLoginPasskeys(sutProvider, user, CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey()));
        SetTwoFactorKeys(user, authenticator.GetCosePublicKey());

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.True(status.LoginCredentialsNeedReview);
        Assert.True(status.TwoFactorCredentialsNeedReview);
    }

    /// <summary>
    /// A user whom the Require SSO policy blocks from passkey login can neither use nor replace a login passkey, so
    /// no login passkey needs the user's review. The 2FA passkeys are not affected by the policy.
    /// </summary>
    [Theory, BitAutoData]
    public async Task GetReviewStatusAsync_ListedLoginPasskeyAndRequireSsoBlocksPasskeyLogin_LoginFalseTwoFactorTrue(
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, _algorithmsNeedingReview);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        SetLoginPasskeys(sutProvider, user, CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey()));
        SetCanUsePasskeyLogin(sutProvider, user, false);
        SetTwoFactorKeys(user, authenticator.GetCosePublicKey());

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.False(status.LoginCredentialsNeedReview);
        Assert.True(status.TwoFactorCredentialsNeedReview);
    }

    /// <summary>
    /// A user who is exempt from the Require SSO policy, or who has no such policy, can still use passkey login, so
    /// a login passkey of a listed algorithm needs review.
    /// </summary>
    [Theory, BitAutoData]
    public async Task GetReviewStatusAsync_ListedLoginPasskeyAndPasskeyLoginAllowed_LoginTrue(
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, _algorithmsNeedingReview);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        SetLoginPasskeys(sutProvider, user, CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey()));
        SetCanUsePasskeyLogin(sutProvider, user, true);

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.True(status.LoginCredentialsNeedReview);
        await sutProvider.GetDependency<IPolicyRequirementQuery>()
            .Received(1)
            .GetAsyncVNext<RequireSsoPolicyRequirement>(user.Id);
    }

    /// <summary>
    /// The policy decides only whether a login passkey that needs review is shown, so the query reads the policy
    /// only when a login passkey needs review.
    /// </summary>
    [Theory, BitAutoData]
    public async Task GetReviewStatusAsync_NoLoginPasskeyNeedsReview_DoesNotReadPolicy(
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, _algorithmsNeedingReview);
        using var notListed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.ES384);
        using var listed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        SetLoginPasskeys(sutProvider, user, CoreHelpers.Base64UrlEncode(notListed.GetCosePublicKey()));
        SetTwoFactorKeys(user, listed.GetCosePublicKey());

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.False(status.LoginCredentialsNeedReview);
        Assert.True(status.TwoFactorCredentialsNeedReview);
        await sutProvider.GetDependency<IPolicyRequirementQuery>()
            .DidNotReceiveWithAnyArgs()
            .GetAsyncVNext<RequireSsoPolicyRequirement>(default);
    }

    [Theory, BitAutoData]
    public async Task GetReviewStatusAsync_NoPasskeys_BothFalse(
        SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user)
    {
        SetAlgorithmsNeedingReview(sutProvider, _algorithmsNeedingReview);
        SetLoginPasskeys(sutProvider, user);
        user.TwoFactorProviders = null;

        var status = await sutProvider.Sut.GetReviewStatusAsync(user);

        Assert.False(status.LoginCredentialsNeedReview);
        Assert.False(status.TwoFactorCredentialsNeedReview);
    }

    private static void SetAlgorithmsNeedingReview(SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider,
        string[] algorithms)
    {
        sutProvider.GetDependency<IGlobalSettings>().WebAuthn
            .Returns(new GlobalSettings.WebAuthnSettings { AlgorithmsNeedingReview = algorithms });
    }

    private static void SetLoginPasskeys(SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider, User user,
        params string[] base64UrlCosePublicKeys)
    {
        sutProvider.GetDependency<IWebAuthnCredentialRepository>()
            .GetManyByUserIdAsync(user.Id)
            .Returns(base64UrlCosePublicKeys
                .Select(k => new WebAuthnCredential { UserId = user.Id, PublicKey = k })
                .ToList());
        SetCanUsePasskeyLogin(sutProvider, user, true);
    }

    private static void SetCanUsePasskeyLogin(SutProvider<GetWebAuthnCredentialReviewStatusQuery> sutProvider,
        User user, bool canUsePasskeyLogin)
    {
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsyncVNext<RequireSsoPolicyRequirement>(user.Id)
            .Returns(new RequireSsoPolicyRequirement { CanUsePasskeyLogin = canUsePasskeyLogin });
    }

    /// <summary>
    /// Stores the keys on the user as the server reads them from the database, after a round trip through the
    /// serializer that passkey registration uses.
    /// </summary>
    private static void SetTwoFactorKeys(User user, params byte[][] cosePublicKeys)
    {
        SetTwoFactorMetaData(user, cosePublicKeys
            .Select((k, i) => ($"Key{i + 1}", (object)new TwoFactorProvider.WebAuthnData
            {
                Name = $"Key {i + 1}",
                Descriptor = new PublicKeyCredentialDescriptor([0]),
                PublicKey = k,
                RegDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            }))
            .ToArray());
    }

    private static void SetTwoFactorMetaData(User user, params (string Id, object Value)[] metaData)
    {
        var writer = new User();
        writer.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.WebAuthn] = new()
            {
                Enabled = true,
                MetaData = metaData.ToDictionary(m => m.Id, m => m.Value),
            },
        });
        user.TwoFactorProviders = writer.TwoFactorProviders;
    }
}
