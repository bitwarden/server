using System.Text.Json;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Enums;
using Bit.Identity.IntegrationTest.Helpers;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Helpers;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.OrganizationTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;
using static Bit.Identity.IntegrationTest.Helpers.UserTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.LoginResponse;

/// <summary>
/// Integration tests for the account data in the response of a successful user login. Each test runs once for each
/// user login grant type, because each grant type can stop returning this data on its own.
/// </summary>
public class LoginResponseTests
{
    /// <summary>
    /// A login tells the client when the user must change the master password.
    /// </summary>
    [Theory]
    [InlineData("password")]
    [InlineData("authorization_code")]
    [InlineData("webauthn")]
    public async Task Login_ForcePasswordReset_IsReturned(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        using var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);
        Assert.False(user.ForcePasswordReset);
        await UpdateUserAsync(factory, user.Id, u => u.ForcePasswordReset = true);

        var context = await grant.PostLoginAsync(factory, user);

        using var body = await AssertDefaultTokenBodyAsync(context);
        AssertHelper.AssertJsonProperty(body.RootElement, "ForcePasswordReset", JsonValueKind.True);
    }

    /// <summary>
    /// A login returns the KDF settings of the user, so the client can derive the master key.
    /// </summary>
    [Theory]
    [InlineData("password")]
    [InlineData("authorization_code")]
    [InlineData("webauthn")]
    public async Task Login_ReturnsUserKdfSettings(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        using var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);
        Assert.Equal(KdfType.PBKDF2_SHA256, user.Kdf);
        await UpdateUserAsync(factory, user.Id, u =>
        {
            u.Kdf = KdfType.Argon2id;
            u.KdfIterations = 3;
            u.KdfMemory = 64;
            u.KdfParallelism = 4;
        });

        var context = await grant.PostLoginAsync(factory, user);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var root = body.RootElement;
        Assert.Equal((int)KdfType.Argon2id,
            AssertHelper.AssertJsonProperty(root, "Kdf", JsonValueKind.Number).GetInt32());
        Assert.Equal(3, AssertHelper.AssertJsonProperty(root, "KdfIterations", JsonValueKind.Number).GetInt32());
        Assert.Equal(64, AssertHelper.AssertJsonProperty(root, "KdfMemory", JsonValueKind.Number).GetInt32());
        Assert.Equal(4, AssertHelper.AssertJsonProperty(root, "KdfParallelism", JsonValueKind.Number).GetInt32());
    }

    /// <summary>
    /// A login returns the master password policy of the organizations of the user, so the client can require a
    /// master password change at login.
    /// </summary>
    [Theory]
    [InlineData("password")]
    [InlineData("authorization_code")]
    [InlineData("webauthn")]
    public async Task Login_ReturnsOrganizationMasterPasswordPolicy(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        using var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);
        var membership = await CreateOrganizationWithConfirmedMemberAsync(factory, user.Id, OrganizationUserType.User);
        var policy = new Policy
        {
            OrganizationId = membership.OrganizationId,
            Type = PolicyType.MasterPassword,
            Enabled = true,
        };
        policy.SetDataModel(new MasterPasswordPolicyData { MinLength = 20, EnforceOnLogin = true });
        await factory.Services.GetRequiredService<IPolicyRepository>().CreateAsync(policy);

        var context = await grant.PostLoginAsync(factory, user);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var masterPasswordPolicy =
            AssertHelper.AssertJsonProperty(body.RootElement, "MasterPasswordPolicy", JsonValueKind.Object);
        Assert.Equal(20,
            AssertHelper.AssertJsonProperty(masterPasswordPolicy, "MinLength", JsonValueKind.Number).GetInt32());
        AssertHelper.AssertJsonProperty(masterPasswordPolicy, "EnforceOnLogin", JsonValueKind.True);
    }

    /// <summary>
    /// A login of a user that no master password policy applies to returns a master password policy with no
    /// requirements, so the client does not require a master password change at login. The response leaves out
    /// requirements that have no value.
    /// </summary>
    [Theory]
    [InlineData("password")]
    [InlineData("authorization_code")]
    [InlineData("webauthn")]
    public async Task Login_NoMasterPasswordPolicy_ReturnsPolicyWithoutRequirements(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        using var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);

        var context = await grant.PostLoginAsync(factory, user);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var masterPasswordPolicy =
            AssertHelper.AssertJsonProperty(body.RootElement, "MasterPasswordPolicy", JsonValueKind.Object);
        Assert.Equal("masterPasswordPolicy",
            AssertHelper.AssertJsonProperty(masterPasswordPolicy, "Object", JsonValueKind.String).GetString());
        Assert.Equal(["Object"], masterPasswordPolicy.EnumerateObject().Select(p => p.Name));
    }
}
