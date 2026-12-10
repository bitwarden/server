using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Bit.Api.Auth.Models.Request;
using Bit.Api.Auth.Models.Request.Accounts;
using Bit.Api.Auth.Models.Request.WebAuthn;
using Bit.Api.Auth.Models.Response.WebAuthn;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.Services;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.Test.Common.Fakes;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Xunit;
using static Bit.Api.IntegrationTest.Auth.Helpers.TwoFactorTestHelpers;

namespace Bit.Api.IntegrationTest.Auth.WebAuthn;

/// <summary>
/// Lists login passkeys and 2FA passkeys and reads their review status. Most tests list RS256 in the server
/// configuration as an algorithm whose credentials need review. Each test builds its own factory, because the
/// algorithms are read from configuration when the factory starts.
/// </summary>
public class WebAuthnNeedsReviewTests
{
    private const string _rpId = "localhost";
    private const string _origin = "https://localhost:8080";
    private const string _algorithmsNeedingReviewKey = "globalSettings:webAuthn:algorithmsNeedingReview";

    private static readonly string[] _algorithmsNeedingReview = ["RS256"];

    /// <summary>
    /// A login passkey needs review when the server configuration lists its algorithm, and a passkey of another
    /// algorithm does not. Both the add response and the list carry the status, so that clients can show which
    /// passkeys need review.
    /// </summary>
    [Fact]
    public async Task LoginPasskeys_AlgorithmListed_NeedsReview()
    {
        await using var factory = CreateFactory(_algorithmsNeedingReview);
        var (client, _) = await LoginWithNewAccountAsync(factory);

        var listedResponse = await RegisterLoginPasskeyAsync(client, COSE.Algorithm.RS256);
        var notListedResponse = await RegisterLoginPasskeyAsync(client, COSE.Algorithm.ES384);

        AssertCredential(listedResponse, COSE.Algorithm.RS256, needsReview: true);
        AssertCredential(notListedResponse, COSE.Algorithm.ES384, needsReview: false);

        var listResponse = await client.GetAsync("/webauthn");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var listed = (await ReadJsonRootAsync(listResponse)).GetProperty("data").EnumerateArray().ToList();
        Assert.Equal(2, listed.Count);
        AssertCredential(Assert.Single(listed, c => c.GetProperty("id").GetString() == Id(listedResponse)),
            COSE.Algorithm.RS256, needsReview: true);
        AssertCredential(Assert.Single(listed, c => c.GetProperty("id").GetString() == Id(notListedResponse)),
            COSE.Algorithm.ES384, needsReview: false);
    }

    /// <summary>
    /// A 2FA passkey needs review when the server configuration lists its algorithm, and a passkey of
    /// another algorithm does not. The add and read responses carry each passkey's status, and the provider list
    /// carries one flag for all passkeys, so that clients can show which passkeys need review.
    /// </summary>
    [Fact]
    public async Task TwoFactorPasskeys_AlgorithmListed_NeedsReview()
    {
        await using var factory = CreateFactory(_algorithmsNeedingReview);
        var (client, _) = await LoginWithNewAccountAsync(factory);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);

        await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 1, COSE.Algorithm.ES384);
        var updateResponse =
            await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 2, COSE.Algorithm.RS256);

        AssertTwoFactorKeys(updateResponse);

        var getResponse = await client.PostAsJsonAsync("/two-factor/get-webauthn",
            new SecretVerificationRequestModel { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        AssertTwoFactorKeys(await ReadJsonRootAsync(getResponse));

        Assert.True(await GetWebAuthnKeysNeedReviewAsync(client));
    }

    /// <summary>
    /// The provider list reports that no passkey needs review when no stored passkey uses a listed algorithm, and it
    /// reports no value for providers that have no passkeys, so that clients can tell "nothing to review" apart from
    /// "does not apply".
    /// </summary>
    [Fact]
    public async Task TwoFactorProviders_NoPasskeyOfListedAlgorithm_WebAuthnFalseAndOtherProvidersNull()
    {
        await using var factory = CreateFactory(_algorithmsNeedingReview);
        var (client, email) = await LoginWithNewAccountAsync(factory);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);
        await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 1, COSE.Algorithm.ES384);
        await EnableEmailProviderAsync(factory, email);

        var response = await client.GetAsync("/two-factor");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var providers = (await ReadJsonRootAsync(response)).GetProperty("data").EnumerateArray().ToList();
        var webAuthn = Assert.Single(providers,
            p => p.GetProperty("type").GetInt32() == (int)TwoFactorProviderType.WebAuthn);
        Assert.False(webAuthn.GetProperty("webAuthnKeysNeedReview").GetBoolean());
        var emailProvider = Assert.Single(providers,
            p => p.GetProperty("type").GetInt32() == (int)TwoFactorProviderType.Email);
        Assert.Equal(JsonValueKind.Null, emailProvider.GetProperty("webAuthnKeysNeedReview").ValueKind);
    }

    /// <summary>
    /// After the user deletes one 2FA passkey, the response lists the remaining passkeys with their review
    /// status, so that clients can update which passkeys need review without another request.
    /// </summary>
    [Fact]
    public async Task TwoFactorPasskeys_DeleteOnePasskey_RemainingPasskeysNeedReview()
    {
        await using var factory = CreateFactory(_algorithmsNeedingReview);
        var (client, _) = await LoginWithNewAccountAsync(factory);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);
        await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 1, COSE.Algorithm.ES384);
        await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 2, COSE.Algorithm.RS256);
        await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 3, COSE.Algorithm.ES384);

        var response = await SendJsonAsync(client, HttpMethod.Delete, "/two-factor/webauthn",
            new TwoFactorWebAuthnDeleteRequestModel { Id = 3, UserVerificationToken = userVerificationToken });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertTwoFactorKeys(await ReadJsonRootAsync(response));
    }

    /// <summary>
    /// Stored passkeys whose public key cannot be read have no algorithm and do not need review, and every response
    /// still loads. One stored record that the server cannot read must not fail the responses that list the user's
    /// passkeys.
    /// </summary>
    [Fact]
    public async Task UnreadablePublicKeys_AlgorithmNullAndNoReview()
    {
        await using var factory = CreateFactory(_algorithmsNeedingReview);
        var (client, email) = await LoginWithNewAccountAsync(factory);
        var user = (await factory.GetService<IUserRepository>().GetByEmailAsync(email))!;
        await factory.GetService<IWebAuthnCredentialRepository>().CreateAsync(new WebAuthnCredential
        {
            UserId = user.Id,
            Name = "Unreadable passkey",
            CredentialId = CoreHelpers.Base64UrlEncode(Guid.NewGuid().ToByteArray()),
            PublicKey = "AAAA",
            Counter = 0,
            Type = "public-key",
            AaGuid = Guid.Empty,
            SupportsPrf = false,
        });
        user.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.WebAuthn] = new()
            {
                Enabled = true,
                MetaData = new Dictionary<string, object>
                {
                    ["Key1"] = new TwoFactorProvider.WebAuthnData
                    {
                        Name = "Unreadable passkey",
                        Descriptor = new PublicKeyCredentialDescriptor([0]),
                        // Three zero bytes are not a COSE_Key.
                        PublicKey = [0, 0, 0],
                        RegDate = DateTime.UtcNow,
                    },
                },
            },
        });
        await factory.GetService<IUserRepository>().ReplaceAsync(user);

        var listResponse = await client.GetAsync("/webauthn");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var credential = Assert.Single((await ReadJsonRootAsync(listResponse)).GetProperty("data").EnumerateArray());
        AssertNoAlgorithm(credential);

        var getResponse = await client.PostAsJsonAsync("/two-factor/get-webauthn",
            new SecretVerificationRequestModel { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        AssertNoAlgorithm(Assert.Single(
            (await ReadJsonRootAsync(getResponse)).GetProperty("webAuthn").GetProperty("keys").EnumerateArray()));

        Assert.False(await GetWebAuthnKeysNeedReviewAsync(client));
        Assert.Equal((false, false), await GetReviewStatusAsync(client));
    }

    /// <summary>
    /// A 2FA passkey that was migrated from U2F returns its algorithm, both in the record that the migration
    /// wrote and after a 2FA login saved the passkey again. The migration stored these keys in an older record
    /// format, and the review status must also apply to them.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoFactorPasskeys_MigratedFromU2f_ReturnsAlgorithm(bool savedAgain)
    {
        await using var factory = CreateFactory(_algorithmsNeedingReview);
        var (client, email) = await LoginWithNewAccountAsync(factory);
        using var authenticator = new FakeWebAuthnAuthenticator(FakeWebAuthnAuthenticator.GetLegacyU2fKeyHandle());
        var user = (await factory.GetService<IUserRepository>().GetByEmailAsync(email))!;
        await SetTwoFactorProvidersAsync(factory, user, savedAgain
            ? authenticator.GetResavedMigratedU2fTwoFactorProvidersJson("Migrated passkey", 1)
            : authenticator.GetMigratedU2fTwoFactorProvidersJson("Migrated passkey", 1));

        var getResponse = await client.PostAsJsonAsync("/two-factor/get-webauthn",
            new SecretVerificationRequestModel { MasterPasswordHash = MasterPasswordHash });

        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var key = Assert.Single(
            (await ReadJsonRootAsync(getResponse)).GetProperty("webAuthn").GetProperty("keys").EnumerateArray());
        Assert.True(key.GetProperty("migrated").GetBoolean());
        AssertCredential(key, COSE.Algorithm.ES256, needsReview: false);
        Assert.False(await GetWebAuthnKeysNeedReviewAsync(client));
        Assert.False((await GetReviewStatusAsync(client)).TwoFactorCredentialsNeedReview);
    }

    /// <summary>
    /// The review status reports each kind of passkey separately, and each value agrees with the passkey lists, so
    /// that clients can tell the user which passkeys to review without loading the lists.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task ReviewStatus_PasskeysOfEachKind_AgreesWithPasskeyLists(bool loginPasskeyListed,
        bool twoFactorPasskeyListed)
    {
        await using var factory = CreateFactory(_algorithmsNeedingReview);
        var (client, _) = await LoginWithNewAccountAsync(factory);
        await RegisterLoginPasskeyAsync(client, loginPasskeyListed ? COSE.Algorithm.RS256 : COSE.Algorithm.ES384);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);
        await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 1,
            twoFactorPasskeyListed ? COSE.Algorithm.RS256 : COSE.Algorithm.ES384);

        var (loginCredentialsNeedReview, twoFactorCredentialsNeedReview) = await GetReviewStatusAsync(client);

        Assert.Equal(loginPasskeyListed, loginCredentialsNeedReview);
        Assert.Equal(twoFactorPasskeyListed, twoFactorCredentialsNeedReview);
        Assert.Equal(await AnyLoginPasskeyNeedsReviewAsync(client), loginCredentialsNeedReview);
        Assert.Equal(await GetWebAuthnKeysNeedReviewAsync(client), twoFactorCredentialsNeedReview);
    }

    /// <summary>
    /// When the server configuration lists no algorithm, no passkey needs review, and the review status and the
    /// passkey lists agree.
    /// </summary>
    [Fact]
    public async Task ReviewStatus_SettingEmpty_BothFalse()
    {
        await using var factory = CreateFactory([]);
        var (client, _) = await LoginWithNewAccountAsync(factory, expectedAlgorithmsNeedingReview: []);
        await RegisterLoginPasskeyAsync(client, COSE.Algorithm.RS256);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);
        await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 1, COSE.Algorithm.RS256);

        var (loginCredentialsNeedReview, twoFactorCredentialsNeedReview) = await GetReviewStatusAsync(client);

        Assert.False(loginCredentialsNeedReview);
        Assert.False(twoFactorCredentialsNeedReview);
        Assert.False(await AnyLoginPasskeyNeedsReviewAsync(client));
        Assert.False(await GetWebAuthnKeysNeedReviewAsync(client));
    }

    [Fact]
    public async Task ReviewStatus_NoPasskeys_BothFalse()
    {
        await using var factory = CreateFactory(_algorithmsNeedingReview);
        var (client, _) = await LoginWithNewAccountAsync(factory);

        Assert.Equal((false, false), await GetReviewStatusAsync(client));
    }

    /// <summary>
    /// The server reads the passkeys for each request, so the status changes as soon as the user deletes the
    /// passkeys that need review.
    /// </summary>
    [Fact]
    public async Task ReviewStatus_PasskeysNeedingReviewDeleted_BothFalse()
    {
        await using var factory = CreateFactory(_algorithmsNeedingReview);
        var (client, _) = await LoginWithNewAccountAsync(factory);
        var loginPasskey = await RegisterLoginPasskeyAsync(client, COSE.Algorithm.RS256);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);
        await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 1, COSE.Algorithm.ES384);
        await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 2, COSE.Algorithm.RS256);
        Assert.Equal((true, true), await GetReviewStatusAsync(client));

        var deleteLoginResponse = await client.PostAsJsonAsync($"/webauthn/{Id(loginPasskey)}/delete",
            new SecretVerificationRequestModel { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, deleteLoginResponse.StatusCode);
        var deleteTwoFactorResponse = await SendJsonAsync(client, HttpMethod.Delete, "/two-factor/webauthn",
            new TwoFactorWebAuthnDeleteRequestModel { Id = 2, UserVerificationToken = userVerificationToken });
        Assert.Equal(HttpStatusCode.OK, deleteTwoFactorResponse.StatusCode);

        Assert.Equal((false, false), await GetReviewStatusAsync(client));
    }

    /// <summary>
    /// A member whom the Require SSO policy blocks from passkey login can neither use nor replace a login passkey, so
    /// the review status reports no login passkey to review. An owner is exempt from the policy and still can, so the
    /// login passkey needs review. The 2FA passkeys and the login passkey list do not depend on the policy.
    /// </summary>
    [Theory]
    [InlineData(OrganizationUserType.User, false)]
    [InlineData(OrganizationUserType.Owner, true)]
    public async Task ReviewStatus_RequireSsoPolicy_LoginValueFollowsPasskeyLoginAccess(
        OrganizationUserType memberType, bool expectedLoginCredentialsNeedReview)
    {
        await using var factory = CreateFactory(_algorithmsNeedingReview);
        var (client, email) = await LoginWithNewAccountAsync(factory);
        // The passkeys exist before the policy applies, because the policy blocks new login passkeys.
        await RegisterLoginPasskeyAsync(client, COSE.Algorithm.RS256);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);
        await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 1, COSE.Algorithm.RS256);
        await AddToOrganizationWithRequireSsoPolicyAsync(factory, email, memberType);

        var (loginCredentialsNeedReview, twoFactorCredentialsNeedReview) = await GetReviewStatusAsync(client);

        Assert.Equal(expectedLoginCredentialsNeedReview, loginCredentialsNeedReview);
        Assert.True(twoFactorCredentialsNeedReview);
        Assert.True(await AnyLoginPasskeyNeedsReviewAsync(client));
    }

    [Fact]
    public async Task ReviewStatus_NoAccessToken_Unauthorized()
    {
        await using var factory = CreateFactory(_algorithmsNeedingReview);
        var client = factory.CreateClient();

        var response = await client.GetAsync("/webauthn/review-status");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// Clients other than the web vault can read the review status, so that every client can tell the user which
    /// passkeys to review.
    /// </summary>
    [Theory]
    [InlineData("browser", DeviceType.ChromeExtension)]
    [InlineData("desktop", DeviceType.MacOsDesktop)]
    [InlineData("mobile", DeviceType.Android)]
    [InlineData("cli", DeviceType.MacOsCLI)]
    public async Task ReviewStatus_NonWebClient_ReturnsStatus(string clientId, DeviceType deviceType)
    {
        await using var factory = CreateFactory(_algorithmsNeedingReview);
        var (webClient, email) = await LoginWithNewAccountAsync(factory);
        // The client logs in before the 2FA passkey exists, so that the login needs no second factor.
        var (accessToken, _) = await factory.Identity.TokenFromPasswordAsync(email, MasterPasswordHash,
            deviceIdentifier: Guid.NewGuid().ToString(), clientId: clientId, deviceType: deviceType,
            deviceName: clientId);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        await RegisterLoginPasskeyAsync(webClient, COSE.Algorithm.RS256);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(webClient);
        await RegisterTwoFactorPasskeyAsync(webClient, userVerificationToken, 1, COSE.Algorithm.RS256);

        var (loginCredentialsNeedReview, twoFactorCredentialsNeedReview) = await GetReviewStatusAsync(client);

        Assert.True(loginCredentialsNeedReview);
        Assert.True(twoFactorCredentialsNeedReview);
    }

    /// <summary>
    /// An entry that is not an algorithm name stops the server when it starts. A wrong entry that the server ignored
    /// would leave the passkeys of that algorithm unmarked, and no operator would see the mistake.
    /// </summary>
    [Fact]
    public async Task Startup_EntryNotAnAlgorithmName_Fails()
    {
        await using var factory = CreateFactory(["RS256", "RS265"]);

        var exception = Record.Exception(() => factory.CreateClient());

        var argumentException = Assert.IsType<ArgumentException>(exception?.GetBaseException());
        Assert.Contains("'RS265'", argumentException.Message);
    }

    private static ApiApplicationFactory CreateFactory(IReadOnlyList<string> algorithmsNeedingReview)
    {
        var factory = new ApiApplicationFactory();
        factory.SubstituteService<IPushNotificationService>(_ => { });
        factory.SubstituteService<ITwoFactorEmailService>(_ => { });
        for (var i = 0; i < algorithmsNeedingReview.Count; i++)
        {
            factory.UpdateConfiguration($"{_algorithmsNeedingReviewKey}:{i}", algorithmsNeedingReview[i]);
        }

        return factory;
    }

    private static async Task<(HttpClient Client, string Email)> LoginWithNewAccountAsync(
        ApiApplicationFactory factory, IReadOnlyList<COSE.Algorithm>? expectedAlgorithmsNeedingReview = null)
    {
        var email = $"webauthn-review-{Guid.NewGuid()}@bitwarden.com";
        await factory.LoginWithNewAccount(email, MasterPasswordHash);
        var client = factory.CreateClient();
        await new LoginHelper(factory, client).LoginAsync(email);

        // The factory must have read the setting, or the tests that expect no review would pass for the wrong reason.
        Assert.Equal(expectedAlgorithmsNeedingReview ?? [COSE.Algorithm.RS256],
            factory.GetService<GlobalSettings>().WebAuthn.CoseAlgorithmsNeedingReview);
        return (client, email);
    }

    private static async Task<JsonElement> RegisterLoginPasskeyAsync(HttpClient client, COSE.Algorithm algorithm)
    {
        var optionsResponse = await client.PostAsJsonAsync("/webauthn/attestation-options",
            new SecretVerificationRequestModel { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, optionsResponse.StatusCode);
        var options =
            (await optionsResponse.Content.ReadFromJsonAsync<WebAuthnCredentialCreateOptionsResponseModel>())!;
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        var attestation = authenticator.MakeAttestation(options.Options.Challenge, _rpId, _origin);

        var response = await client.PostAsJsonAsync("/webauthn", new WebAuthnLoginCredentialCreateRequestModel
        {
            DeviceResponse = attestation,
            Name = $"{algorithm} passkey",
            Token = options.Token,
            SupportsPrf = false,
        });

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await ReadJsonRootAsync(response);
    }

    private static async Task<string> GetTwoFactorUserVerificationTokenAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/two-factor/get-webauthn",
            new SecretVerificationRequestModel { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var (_, userVerificationToken) = await ReadEnabledAndUserVerificationTokenAsync(response, "webAuthn");
        Assert.False(string.IsNullOrEmpty(userVerificationToken));
        return userVerificationToken;
    }

    private static async Task<JsonElement> RegisterTwoFactorPasskeyAsync(HttpClient client,
        string userVerificationToken, int id, COSE.Algorithm algorithm)
    {
        var challengeResponse = await client.PostAsJsonAsync("/two-factor/get-webauthn-challenge",
            new TwoFactorWebAuthnChallengeRequestModel { UserVerificationToken = userVerificationToken });
        Assert.Equal(HttpStatusCode.OK, challengeResponse.StatusCode);
        var options = CredentialCreateOptions.FromJson(
            (await ReadJsonRootAsync(challengeResponse)).GetProperty("options").GetRawText());
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        var attestation = authenticator.MakeAttestation(options.Challenge, _rpId, _origin);

        var response = await client.PutAsJsonAsync("/two-factor/webauthn", new TwoFactorWebAuthnUpdateRequestModel
        {
            Id = id,
            Name = $"{algorithm} passkey",
            DeviceResponse = attestation,
            UserVerificationToken = userVerificationToken,
        });

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await ReadJsonRootAsync(response);
    }

    /// <summary>
    /// Adds an enabled email provider next to the user's 2FA passkeys.
    /// </summary>
    private static async Task EnableEmailProviderAsync(ApiApplicationFactory factory, string email)
    {
        var user = (await factory.GetService<IUserRepository>().GetByEmailAsync(email))!;
        var providers = user.GetTwoFactorProviders()!;
        providers[TwoFactorProviderType.Email] = new TwoFactorProvider
        {
            Enabled = true,
            MetaData = new Dictionary<string, object> { ["Email"] = user.Email },
        };
        user.SetTwoFactorProviders(providers);
        await factory.GetService<IUserRepository>().ReplaceAsync(user);
    }

    /// <summary>
    /// Adds the user as a confirmed member of a new organization that has the Require SSO policy turned on.
    /// </summary>
    private static async Task AddToOrganizationWithRequireSsoPolicyAsync(ApiApplicationFactory factory, string email,
        OrganizationUserType memberType)
    {
        var ownerEmail = $"webauthn-review-owner-{Guid.NewGuid()}@bitwarden.com";
        await factory.LoginWithNewAccount(ownerEmail, MasterPasswordHash);
        var (organization, _) = await OrganizationTestHelpers.SignUpAsync(factory, plan: PlanType.EnterpriseAnnually,
            ownerEmail: ownerEmail, passwordManagerSeats: 5, paymentMethod: PaymentMethodType.Card);
        await OrganizationTestHelpers.CreateUserAsync(factory, organization.Id, email, memberType);
        await factory.GetService<IPolicyRepository>().CreateAsync(new Policy
        {
            OrganizationId = organization.Id,
            Type = PolicyType.RequireSso,
            Enabled = true,
        });
    }

    private static async Task SetTwoFactorProvidersAsync(ApiApplicationFactory factory, User user,
        string twoFactorProvidersJson)
    {
        user.TwoFactorProviders = twoFactorProvidersJson;
        await factory.GetService<IUserRepository>().ReplaceAsync(user);
    }

    private static async Task<bool> GetWebAuthnKeysNeedReviewAsync(HttpClient client)
    {
        var response = await client.GetAsync("/two-factor");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var webAuthn = Assert.Single((await ReadJsonRootAsync(response)).GetProperty("data").EnumerateArray(),
            p => p.GetProperty("type").GetInt32() == (int)TwoFactorProviderType.WebAuthn);
        return webAuthn.GetProperty("webAuthnKeysNeedReview").GetBoolean();
    }

    private static async Task<(bool LoginCredentialsNeedReview, bool TwoFactorCredentialsNeedReview)>
        GetReviewStatusAsync(HttpClient client)
    {
        var response = await client.GetAsync("/webauthn/review-status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var root = await ReadJsonRootAsync(response);
        return (root.GetProperty("loginCredentialsNeedReview").GetBoolean(),
            root.GetProperty("twoFactorCredentialsNeedReview").GetBoolean());
    }

    private static async Task<bool> AnyLoginPasskeyNeedsReviewAsync(HttpClient client)
    {
        var response = await client.GetAsync("/webauthn");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadJsonRootAsync(response)).GetProperty("data").EnumerateArray()
            .Any(c => c.GetProperty("needsReview").GetBoolean());
    }

    private static void AssertTwoFactorKeys(JsonElement root)
    {
        var keys = root.GetProperty("webAuthn").GetProperty("keys").EnumerateArray().ToList();
        Assert.Equal(2, keys.Count);
        AssertCredential(Assert.Single(keys, k => k.GetProperty("id").GetInt32() == 1),
            COSE.Algorithm.ES384, needsReview: false);
        AssertCredential(Assert.Single(keys, k => k.GetProperty("id").GetInt32() == 2),
            COSE.Algorithm.RS256, needsReview: true);
    }

    private static void AssertCredential(JsonElement credential, COSE.Algorithm algorithm, bool needsReview)
    {
        Assert.Equal((int)algorithm, credential.GetProperty("algorithm").GetInt32());
        Assert.Equal(needsReview, credential.GetProperty("needsReview").GetBoolean());
    }

    private static void AssertNoAlgorithm(JsonElement credential)
    {
        Assert.Equal(JsonValueKind.Null, credential.GetProperty("algorithm").ValueKind);
        Assert.False(credential.GetProperty("needsReview").GetBoolean());
    }

    private static string? Id(JsonElement credential) => credential.GetProperty("id").GetString();
}
