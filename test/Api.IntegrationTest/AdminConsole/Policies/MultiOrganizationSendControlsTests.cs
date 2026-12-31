using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bit.Api.AdminConsole.Models.Request;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Api.Tools.Models;
using Bit.Api.Tools.Models.Request;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Pricing.NoPaymentProcessor;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Tools.Entities;
using Bit.Core.Tools.Enums;
using Bit.Core.Tools.Repositories;
using Bit.Core.Tools.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Bit.Api.IntegrationTest.AdminConsole.Policies;

/// <summary>
/// A user who belongs to several organizations is bound by all of their Send Controls policies at once, both when they
/// save a Send and when an organization's policy save sweeps its members' existing Sends. Runs on SQL Server so the
/// real stored procedures decide which policies apply to whom.
/// </summary>
public class MultiOrganizationSendControlsTests(SqlServerApiFixture fixture) : IClassFixture<SqlServerApiFixture>
{
    private const string _encString =
        "2.AAECAwQFBgcICQoLDA0ODw==|aGVsbG8=|AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

    private const string _domainsError = "Due to an Enterprise policy your Sends must be protected by email " +
                                         "verification and access granted only to the following domain(s): a.com, b.com";

    private const string _emailRequiredError =
        "Due to an Enterprise policy your Sends must be protected by email verification";

    private const string _passwordRequiredError =
        "Due to an Enterprise policy your Sends must be protected by password";

    // Serializes policy data the way the web client sends it, leaving out the settings that are not set.
    private static readonly JsonSerializerOptions _policyDataJsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private SqlServerApiApplicationFactory Factory => fixture.Factory;

    [SqlServerFact]
    public async Task AllowedDomains_AreTheUnionOfEveryOrganization_AndNeitherSweepReversesTheOther()
    {
        var orgA = await CreateOrganizationAsync();
        var orgB = await CreateOrganizationAsync();
        var member = await CreateMemberAsync((orgA, OrganizationUserType.User), (orgB, OrganizationUserType.User));

        var orgAPolicy = new SendControlsPolicyData
        {
            WhoCanAccess = SendWhoCanAccessType.SpecificPeople,
            AllowedDomains = "a.com",
        };
        var orgBPolicy = new SendControlsPolicyData
        {
            WhoCanAccess = SendWhoCanAccessType.SpecificPeople,
            AllowedDomains = "b.com",
        };
        await SaveSendControlsPolicyAsync(orgA, orgAPolicy);
        await SaveSendControlsPolicyAsync(orgB, orgBPolicy);

        var allowedSendId = await CreateSendAsync(member, EmailSend("x@b.com"));
        await AssertSendRefusedAsync(member, EmailSend("x@c.com"), _domainsError);

        // The API refuses this Send, so it stands in for one saved before the policies were turned on.
        var disallowedSend = await InsertSendAsync(member.UserId, AuthType.Email, emails: "x@c.com");

        await SaveSendControlsPolicyAsync(orgA, orgAPolicy);
        Assert.False(await IsDisabledAsync(allowedSendId));
        Assert.True(await IsDisabledAsync(disallowedSend.Id));

        await SaveSendControlsPolicyAsync(orgB, orgBPolicy);
        Assert.False(await IsDisabledAsync(allowedSendId));
        Assert.True(await IsDisabledAsync(disallowedSend.Id));
    }

    [SqlServerFact]
    public async Task WhoCanAccess_IsTheMostRestrictive_SoEmailWinsOverPassword()
    {
        var passwordOrg = await CreateOrganizationAsync();
        var emailOrg = await CreateOrganizationAsync();
        var member = await CreateMemberAsync(
            (passwordOrg, OrganizationUserType.User), (emailOrg, OrganizationUserType.User));

        var passwordPolicy = new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.PasswordProtected };
        var emailPolicy = new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.SpecificPeople };
        await SaveSendControlsPolicyAsync(passwordOrg, passwordPolicy);
        await SaveSendControlsPolicyAsync(emailOrg, emailPolicy);

        var emailSendId = await CreateSendAsync(member, EmailSend("x@example.com"));
        await AssertSendRefusedAsync(member, PasswordSend(), _emailRequiredError);

        var passwordSend = await InsertSendAsync(member.UserId, AuthType.Password);

        await SaveSendControlsPolicyAsync(passwordOrg, passwordPolicy);
        Assert.False(await IsDisabledAsync(emailSendId));
        Assert.True(await IsDisabledAsync(passwordSend.Id));

        await SaveSendControlsPolicyAsync(emailOrg, emailPolicy);
        Assert.False(await IsDisabledAsync(emailSendId));
        Assert.True(await IsDisabledAsync(passwordSend.Id));
    }

    [SqlServerFact]
    public async Task Requirement_CombinesEveryOrganizationsStoredPolicy()
    {
        var weekOrg = await CreateOrganizationAsync();
        var dayOrg = await CreateOrganizationAsync();
        var disableSendOrg = await CreateOrganizationAsync();
        var member = await CreateMemberAsync(
            (weekOrg, OrganizationUserType.User),
            (dayOrg, OrganizationUserType.User),
            (disableSendOrg, OrganizationUserType.User));

        await SaveSendControlsPolicyAsync(weekOrg, new SendControlsPolicyData
        {
            WhoCanAccess = SendWhoCanAccessType.SpecificPeople,
            AllowedDomains = " B.com, a.com",
            DeletionHours = 168,
            AllowedSendTypes = [SendType.Text, SendType.File],
        });
        await SaveSendControlsPolicyAsync(dayOrg, new SendControlsPolicyData
        {
            WhoCanAccess = SendWhoCanAccessType.PasswordProtected,
            DeletionHours = 24,
            AllowedSendTypes = [SendType.Text],
        });

        var requirement = await GetSendControlsRequirementAsync(member.UserId);
        Assert.Equal(24, requirement.DeletionHours);
        Assert.Equal(SendWhoCanAccessType.SpecificPeople, requirement.WhoCanAccess);
        Assert.Equal("a.com, b.com", requirement.AllowedDomains);
        Assert.Equal(new[] { SendType.Text }, requirement.AllowedSendTypes);
        Assert.False(requirement.DisableSend);

        await SaveSendControlsPolicyAsync(disableSendOrg, new SendControlsPolicyData { DisableSend = true });

        Assert.True((await GetSendControlsRequirementAsync(member.UserId)).DisableSend);
        await AssertSendRefusedAsync(member, EmailSend("x@a.com"),
            "Due to an Enterprise policy, you are only able to delete an existing Send.");
    }

    [SqlServerFact]
    public async Task AdminOfOneOrganization_IsExemptFromItsPolicy_ButBoundByTheOtherOrganizations()
    {
        var administeredOrg = await CreateOrganizationAsync();
        var memberOrg = await CreateOrganizationAsync();
        var admin = await CreateMemberAsync(
            (administeredOrg, OrganizationUserType.Admin), (memberOrg, OrganizationUserType.User));

        var administeredPolicy = new SendControlsPolicyData
        {
            WhoCanAccess = SendWhoCanAccessType.SpecificPeople,
            AllowedDomains = "a.com",
        };
        var memberPolicy = new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.PasswordProtected };
        await SaveSendControlsPolicyAsync(administeredOrg, administeredPolicy);
        await SaveSendControlsPolicyAsync(memberOrg, memberPolicy);

        var requirement = await GetSendControlsRequirementAsync(admin.UserId);
        Assert.Equal(SendWhoCanAccessType.PasswordProtected, requirement.WhoCanAccess);
        Assert.Null(requirement.AllowedDomains);

        var passwordSendId = await CreateSendAsync(admin, PasswordSend());
        await AssertSendRefusedAsync(admin, EmailSend("x@a.com"), _passwordRequiredError);

        // Complies with the administered org's policy only, which does not apply to the admin.
        var emailSend = await InsertSendAsync(admin.UserId, AuthType.Email, emails: "x@a.com");

        // Even the sweep of the org they administer judges the admin's Sends by the other org's policy.
        await SaveSendControlsPolicyAsync(administeredOrg, administeredPolicy);
        Assert.False(await IsDisabledAsync(passwordSendId));
        Assert.True(await IsDisabledAsync(emailSend.Id));

        await SaveSendControlsPolicyAsync(memberOrg, memberPolicy);
        Assert.False(await IsDisabledAsync(passwordSendId));
        Assert.True(await IsDisabledAsync(emailSend.Id));
    }

    [SqlServerFact]
    public async Task TurningOffOnePolicy_ReEnablesOnlySendsThatComplyWithTheRemainingPolicies()
    {
        var emailOrg = await CreateOrganizationAsync();
        var hideEmailOrg = await CreateOrganizationAsync();
        var member = await CreateMemberAsync(
            (emailOrg, OrganizationUserType.User), (hideEmailOrg, OrganizationUserType.User));

        var emailPolicy = new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.SpecificPeople };
        var hideEmailPolicy = new SendControlsPolicyData { DisableHideEmail = true };
        await SaveSendControlsPolicyAsync(emailOrg, emailPolicy);
        await SaveSendControlsPolicyAsync(hideEmailOrg, hideEmailPolicy);

        var breaksEmailPolicyOnly = await InsertSendAsync(member.UserId, AuthType.Password);
        var breaksBothPolicies = await InsertSendAsync(member.UserId, AuthType.Password, hideEmail: true);
        var compliesWithBoth = await InsertSendAsync(member.UserId, AuthType.Email, emails: "x@example.com");

        await SaveSendControlsPolicyAsync(hideEmailOrg, hideEmailPolicy);
        Assert.True(await IsDisabledAsync(breaksEmailPolicyOnly.Id));
        Assert.True(await IsDisabledAsync(breaksBothPolicies.Id));
        Assert.False(await IsDisabledAsync(compliesWithBoth.Id));

        await SaveSendControlsPolicyAsync(emailOrg, emailPolicy, enabled: false);
        Assert.False(await IsDisabledAsync(breaksEmailPolicyOnly.Id));
        Assert.True(await IsDisabledAsync(breaksBothPolicies.Id));
        Assert.False(await IsDisabledAsync(compliesWithBoth.Id));
    }

    private sealed record TestOrganization(Organization Organization, HttpClient OwnerClient);

    private sealed record TestMember(Guid UserId, HttpClient Client);

    private async Task<TestOrganization> CreateOrganizationAsync()
    {
        var ownerEmail = NewEmail();
        await Factory.LoginWithNewAccount(ownerEmail);
        var (organization, _) = await OrganizationTestHelpers.SignUpAsync(Factory,
            plan: PlanType.EnterpriseAnnually, ownerEmail: ownerEmail, passwordManagerSeats: 10,
            paymentMethod: PaymentMethodType.Card);
        Assert.True(organization.Enabled);
        Assert.True(organization.UsePolicies);

        // Log in after the sign up so the access token carries the owner's membership.
        var (token, _) = await Factory.LoginAsync(ownerEmail);
        return new TestOrganization(organization, Factory.CreateAuthedClient(token));
    }

    private async Task<TestMember> CreateMemberAsync(
        params (TestOrganization Organization, OrganizationUserType Type)[] memberships)
    {
        var email = NewEmail();
        await Factory.LoginWithNewAccount(email);
        foreach (var (organization, type) in memberships)
        {
            await OrganizationTestHelpers.CreateUserAsync(Factory, organization.Organization.Id, email, type);
        }

        var (token, _) = await Factory.LoginAsync(email);
        var user = await Factory.GetService<IUserRepository>().GetByEmailAsync(email);
        Assert.NotNull(user);
        return new TestMember(user.Id, Factory.CreateAuthedClient(token));
    }

    private static async Task SaveSendControlsPolicyAsync(
        TestOrganization organization, SendControlsPolicyData data, bool enabled = true)
    {
        var request = new SavePolicyRequest
        {
            Policy = new PolicyRequestModel
            {
                Enabled = enabled,
                Data = JsonSerializer.Deserialize<Dictionary<string, object>>(
                    JsonSerializer.Serialize(data, _policyDataJsonOptions)),
            },
        };

        var response = await organization.OwnerClient.PutAsJsonAsync(
            $"/organizations/{organization.Organization.Id}/policies/{PolicyType.SendControls}", request);
        Assert.True(response.IsSuccessStatusCode,
            $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static SendRequestModel EmailSend(string emails) => new()
    {
        Type = SendType.Text,
        AuthType = AuthType.Email,
        Emails = emails,
        Key = _encString,
        Name = _encString,
        Text = new SendTextModel { Text = _encString },
        DeletionDate = DateTime.UtcNow.AddHours(12),
        Disabled = false,
    };

    private static SendRequestModel PasswordSend() => new()
    {
        Type = SendType.Text,
        AuthType = AuthType.Password,
        Password = "send-password-hash",
        Key = _encString,
        Name = _encString,
        Text = new SendTextModel { Text = _encString },
        DeletionDate = DateTime.UtcNow.AddHours(12),
        Disabled = false,
    };

    private static async Task<Guid> CreateSendAsync(TestMember member, SendRequestModel send)
    {
        var response = await member.Client.PostAsJsonAsync("/sends", send);
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
        using var json = JsonDocument.Parse(content);
        return Guid.Parse(json.RootElement.GetProperty("id").GetString()!);
    }

    private static async Task AssertSendRefusedAsync(TestMember member, SendRequestModel send, string expectedError)
    {
        var response = await member.Client.PostAsJsonAsync("/sends", send);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(expectedError, content);
    }

    /// <summary>
    /// Stores a Send the API would refuse to save, as a Send saved before the policy was turned on would be. Writes
    /// straight to the database because no endpoint can create it.
    /// </summary>
    private async Task<Send> InsertSendAsync(Guid userId, AuthType authType, string? emails = null,
        bool hideEmail = false)
    {
        var send = new Send
        {
            UserId = userId,
            Type = SendType.Text,
            Data = JsonSerializer.Serialize(new { Name = _encString, Text = _encString, Hidden = false }),
            Key = _encString,
            DeletionDate = DateTime.UtcNow.AddHours(12),
            AuthType = authType,
            Emails = authType == AuthType.Email ? emails : null,
            Password = authType == AuthType.Password
                ? Factory.GetService<ISendAuthorizationService>().HashPassword("send-password-hash")
                : null,
            HideEmail = hideEmail,
            Disabled = false,
        };
        return await Factory.GetService<ISendRepository>().CreateAsync(send);
    }

    private async Task<bool> IsDisabledAsync(Guid sendId)
    {
        var send = await Factory.GetService<ISendRepository>().GetByIdAsync(sendId);
        Assert.NotNull(send);
        return send.Disabled;
    }

    private Task<SendControlsPolicyRequirement> GetSendControlsRequirementAsync(Guid userId) =>
        Factory.GetService<IPolicyRequirementQuery>().GetAsync<SendControlsPolicyRequirement>(userId);

    private static string NewEmail() => $"integration-test{Guid.NewGuid()}@bitwarden.com";
}

/// <summary>
/// One SQL Server API host, and its <c>vault_test</c> database, for a test class. It is only built when SQL Server
/// tests are enabled, because disposing the host drops the database.
/// </summary>
public sealed class SqlServerApiFixture : IAsyncLifetime
{
    private SqlServerApiApplicationFactory? _factory;

    public SqlServerApiApplicationFactory Factory =>
        _factory ?? throw new InvalidOperationException("SQL Server tests are not enabled.");

    public Task InitializeAsync()
    {
        if (SqlServerFactAttribute.IsEnabled)
        {
            _factory = new SqlServerApiApplicationFactory();

            // The Identity user secrets the SQL Server connection string comes from may set up a self-hosted
            // developer server. Run as cloud, like the other API integration tests, and serve the Enterprise plan
            // from the compiled-in catalog rather than calling the Pricing Service.
            _factory.UpdateConfiguration("globalSettings:selfHosted", "false");
            _factory.Identity.UpdateConfiguration("globalSettings:selfHosted", "false");
            _factory.ConfigureServices(services =>
            {
                services.RemoveAll<IPricingClient>();
                services.AddSingleton<IPricingClient, StaticPricingClient>();
            });
        }

        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_factory != null)
        {
            await _factory.DisposeAsync();
        }
    }
}
