using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Auth.Repositories;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Sso.IntegrationTest.Helpers;
using Bit.Sso.Utilities;
using Duende.IdentityModel;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc.Testing;
using NSubstitute;
using Xunit;
using AuthenticationSchemes = Bit.Core.Auth.IdentityServer.AuthenticationSchemes;

namespace Bit.Sso.IntegrationTest.ExternalCallback;

public class ExternalCallbackEntraSubjectFallbackTests
{
    private const string Tenant = "11111111-1111-4111-8111-111111111111";
    private const string ClientId = "22222222-2222-4222-8222-222222222222";
    private const string Oid = "33333333-3333-4333-8333-333333333333";
    private const string Subject = "case-Sensitive_pairwise-sub";
    private const string TenantAuthority = $"https://login.microsoftonline.com/{Tenant}";
    private const string Authority = $"{TenantAuthority}/v2.0";
    private const string MappedOid = "http://schemas.microsoft.com/identity/claims/objectidentifier";
    private const string OldEmail = "before@example.com";
    private const string NewEmail = "after@example.com";
    private const string Callback = "/Account/ExternalCallback";

    [Theory]
    [InlineData("oid", MappedOid, Authority, Authority, null, OrganizationUserStatusType.Confirmed)]
    [InlineData(MappedOid, "oid", TenantAuthority, $"https://sts.windows.net/{Tenant}/", $"{TenantAuthority}/.well-known/openid-configuration", OrganizationUserStatusType.Accepted)]
    public async Task ChangedEmail_SubMatchRelinksAndSignsInOriginalUser(
        string configuredId, string presentedId, string authority, string issuer, string? metadata, OrganizationUserStatusType status)
    {
        var data = await LegacyMember(configuredId, authority, metadata)
            .WithOrganizationUser(m => m.Status = status).BuildAsync();
        using var factory = data.Factory;
        using var client = await CallbackClientAsync(data, presentedId, Token(issuer));
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(Callback)).StatusCode);

        var links = factory.GetService<ISsoUserRepository>();
        var original = data.SsoUser!;
        Assert.Null(await links.GetByIdAsync(original.Id));
        var saved = await links.GetByUserIdOrganizationIdAsync(data.Organization!.Id, original.UserId);
        Assert.Equal(Oid, saved!.ExternalId);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(Callback)).StatusCode);
        Assert.Equal(saved.Id, (await links.GetByUserIdOrganizationIdAsync(data.Organization.Id, original.UserId))!.Id);
        var users = factory.GetService<IUserRepository>();
        var user = await users.GetByIdAsync(original.UserId);
        Assert.Equal(OldEmail, user!.Email);
        Assert.Equal(data.User!.Key, user.Key);
        Assert.Null(await users.GetByEmailAsync(NewEmail));
        await factory.GetService<IAuthenticationService>().Received(2).SignInAsync(
            Arg.Any<HttpContext>(), Arg.Any<string?>(),
            Arg.Is<ClaimsPrincipal>(p => p.HasClaim(JwtClaimTypes.Subject, user.Id.ToString())),
            Arg.Any<AuthenticationProperties?>());
    }

    [Theory]
    [InlineData("https://issuer.example.com", ClientId, Tenant)]
    [InlineData(Authority, Oid, Tenant)]
    [InlineData(Authority, ClientId, Oid)]
    public async Task WrongIssuerAudienceOrTenant_CannotUseLegacyLink(string issuer, string audience, string tid)
    {
        var data = await LegacyMember().BuildAsync();
        using var factory = data.Factory;
        using var client = await CallbackClientAsync(data, token: Token(issuer, audience, tid));
        Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync(Callback)).StatusCode);
        Assert.Equal(Subject, (await factory.GetService<ISsoUserRepository>().GetByIdAsync(data.SsoUser!.Id))!.ExternalId);
        Assert.Null(await factory.GetService<IUserRepository>().GetByEmailAsync(NewEmail));
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Revoked)]
    [InlineData(OrganizationUserStatusType.Invited)]
    public async Task IneligibleMember_CannotMigrate(OrganizationUserStatusType status)
    {
        var data = await LegacyMember().WithOrganizationUser(m => m.Status = status).BuildAsync();
        using var factory = data.Factory;
        using var client = await CallbackClientAsync(data);
        Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync(Callback)).StatusCode);
        var links = factory.GetService<ISsoUserRepository>();
        Assert.Equal(Subject, (await links.GetByIdAsync(data.SsoUser!.Id))!.ExternalId);
    }

    [Fact]
    public async Task OidMatch_SignsInOidAccountWithoutRelinkingSubjectAccount()
    {
        var data = await LegacyMember().BuildAsync();
        using var factory = data.Factory;
        var other = await factory.GetService<IUserRepository>().CreateAsync(new User
        {
            Email = NewEmail,
            ApiKey = Guid.NewGuid().ToString(),
            SecurityStamp = Guid.NewGuid().ToString()
        });
        var orgId = data.Organization!.Id;
        await factory.GetService<IOrganizationUserRepository>().CreateAsync(new OrganizationUser
        {
            OrganizationId = orgId, UserId = other.Id, Status = OrganizationUserStatusType.Confirmed
        });
        var links = factory.GetService<ISsoUserRepository>();
        var otherLink = await links.CreateAsync(new SsoUser { OrganizationId = orgId, UserId = other.Id, ExternalId = Oid });

        using var client = await CallbackClientAsync(data, email: OldEmail);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(Callback)).StatusCode);
        await factory.GetService<IAuthenticationService>().Received(1).SignInAsync(
            Arg.Any<HttpContext>(), Arg.Any<string?>(),
            Arg.Is<ClaimsPrincipal>(p => p.HasClaim(JwtClaimTypes.Subject, other.Id.ToString())),
            Arg.Any<AuthenticationProperties?>());
        Assert.Equal(Subject, (await links.GetByIdAsync(data.SsoUser!.Id))!.ExternalId);
        Assert.Equal(Oid, (await links.GetByIdAsync(otherLink.Id))!.ExternalId);
    }

    [Theory]
    [InlineData(OldEmail)]
    [InlineData(NewEmail)]
    public async Task NeitherIdentifierMatchesInThisOrg_UsesStockEmailLinkingOrProvisioning(string email)
    {
        var data = await LegacyMember().WithSsoUser(link => link.ExternalId = "unrelated-subject").BuildAsync();
        using var factory = data.Factory;
        var otherOrg = await factory.GetService<IOrganizationRepository>().CreateAsync(new Organization
        {
            Name = "Other organization", BillingEmail = "billing@example.com", Plan = "Enterprise"
        });
        var links = factory.GetService<ISsoUserRepository>();
        var otherLink = await links.CreateAsync(new SsoUser
        {
            OrganizationId = otherOrg.Id, UserId = data.User!.Id, ExternalId = Subject
        });
        using var client = await CallbackClientAsync(data, email: email);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(Callback)).StatusCode);
        Assert.Equal(Subject, (await links.GetByIdAsync(otherLink.Id))!.ExternalId);
        var linked = await factory.GetService<IUserRepository>().GetBySsoUserAsync(Oid, data.Organization!.Id);
        Assert.Equal(email, linked!.Email);
        if (email == OldEmail)
        {
            Assert.Equal(data.User.Id, linked.Id);
            Assert.Null(await links.GetByIdAsync(data.SsoUser!.Id));
        }
        else
        {
            Assert.NotEqual(data.User.Id, linked.Id);
            Assert.Equal("unrelated-subject", (await links.GetByIdAsync(data.SsoUser!.Id))!.ExternalId);
        }
    }

    [Fact]
    public async Task NoCustomIdentifier_UsesSubjectWithoutRelinking()
    {
        var data = await LegacyMember(identifier: "").BuildAsync();
        using var factory = data.Factory;
        using var client = await CallbackClientAsync(data);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(Callback)).StatusCode);
        Assert.Equal(Subject, (await factory.GetService<ISsoUserRepository>().GetByIdAsync(data.SsoUser!.Id))!.ExternalId);
        Assert.Null(await factory.GetService<IUserRepository>().GetBySsoUserAsync(Oid, data.Organization!.Id));
    }

    [Theory]
    [InlineData("oid", "https://login.microsoftonline.com/common/v2.0", null)]
    [InlineData("oid", Authority, "https://idp.example.com/discovery")]
    [InlineData("employee-id", Authority, null)]
    public async Task OtherSchemesOrIdentifiers_DoNotMigrate(string identifier, string authority, string? metadata)
    {
        var data = await LegacyMember(identifier, authority, metadata).BuildAsync();
        using var factory = data.Factory;
        using var client = await CallbackClientAsync(data);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync(Callback)).StatusCode);
        Assert.Equal(Subject, (await factory.GetService<ISsoUserRepository>().GetByIdAsync(data.SsoUser!.Id))!.ExternalId);
        Assert.Equal(NewEmail, (await factory.GetService<IUserRepository>().GetByEmailAsync(NewEmail))!.Email);
    }

    private static SsoTestDataBuilder LegacyMember(string identifier = "oid", string authority = Authority, string? metadata = null) =>
        new SsoTestDataBuilder()
            .WithSsoConfig(s => s.SetData(new SsoConfigurationData
            {
                ConfigType = SsoType.OpenIdConnect,
                Authority = authority,
                ClientId = ClientId,
                MetadataAddress = metadata,
                AdditionalUserIdClaimTypes = identifier
            }))
            .WithUser(u => { u.Email = OldEmail; u.Key = "original-wrapped-key"; })
            .WithOrganizationUser()
            .WithSsoUser(link => link.ExternalId = Subject);

    private static JwtSecurityToken Token(string issuer = Authority, string audience = ClientId, string tenant = Tenant) =>
        new(issuer, audience, [new("tid", tenant), new("oid", Oid), new(JwtClaimTypes.Subject, Subject)]);

    private static async Task<HttpClient> CallbackClientAsync(SsoTestData data, string oidClaim = "oid",
        JwtSecurityToken? token = null, string email = NewEmail)
    {
        var orgId = data.Organization!.Id;
        var result = MockSuccessfulAuthResult.Build(orgId, null, email);
        var identity = (ClaimsIdentity)result.Principal!.Identity!;
        identity.AddClaim(new Claim(oidClaim, Oid));
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, Subject));
        identity.AddClaim(new Claim("employee-id", "employee-123"));
        var scheme = Assert.IsType<DynamicAuthenticationScheme>(
            await data.Factory.GetService<IAuthenticationSchemeProvider>().GetSchemeAsync(orgId.ToString()));
        var options = Assert.IsType<OpenIdConnectOptions>(scheme.Options);
        await options.Events.TokenValidated(new TokenValidatedContext(
            new DefaultHttpContext(), scheme, options, result.Principal, result.Properties!)
        {
            SecurityToken = token ?? Token()
        });
        data.Factory.GetService<IAuthenticationService>().AuthenticateAsync(Arg.Any<HttpContext>(), AuthenticationSchemes.SsoExternalCookie)
            .Returns(result);
        return data.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }
}
