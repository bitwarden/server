using System.Text.RegularExpressions;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Services;
using Bit.Seeder.Steps;
using Xunit;
using static Bit.SeederApi.IntegrationTest.Steps.SeederStepTestHelpers;

namespace Bit.SeederApi.IntegrationTest.Steps;

public class CreateRosterStepTests
{
    [Fact]
    public async Task NoOverride_OwnerRoleUserGetsPrefixAtDomain()
    {
        var reader = new StubSeedReader().Add("rosters.test", TwoUserRoster());
        var context = NewContext(new SeederSettings(), reader);
        PreloadOrganization(context);

        await new CreateRosterStep("test").ExecuteAsync(context);

        Assert.NotNull(context.Owner);
        Assert.Equal($"the.owner@{TestDomain}", context.Owner!.Email);
    }

    [Fact]
    public async Task EveryRosterUserIsRecordedInCredentials()
    {
        var reader = new StubSeedReader().Add("rosters.test", TwoUserRoster());
        var context = NewContext(new SeederSettings(), reader);
        PreloadOrganization(context);

        await new CreateRosterStep("test").ExecuteAsync(context);

        var credentials = context.Registry.UserCredentials.OrderBy(c => c.Email).ToList();
        var users = context.Users.OrderBy(u => u.Email).ToList();
        Assert.Equal(users.Select(u => u.Email), credentials.Select(c => c.Email));
        Assert.Equal(
            users.Select(u => context.Registry.UserDigests.Single(d => d.UserId == u.Id).SymmetricKey),
            credentials.Select(c => c.UserKeyB64));
    }

    [Fact]
    public async Task RosterUsersAreRecordedInRosterOrder()
    {
        var roster = new SeedRoster
        {
            Users = [.. Enumerable.Range(0, 40).Select(i => new SeedRosterUser { FirstName = $"User{i}", LastName = "Roster" })]
        };
        var reader = new StubSeedReader().Add("rosters.test", roster);
        var context = NewContext(new SeederSettings(), reader);
        PreloadOrganization(context);

        await new CreateRosterStep("test").ExecuteAsync(context);

        var rosterEmails = Enumerable.Range(0, 40).Select(i => $"user{i}.roster@{TestDomain}").ToList();
        Assert.Equal(rosterEmails, context.Users.Select(u => u.Email));
        Assert.Equal(context.Users.Select(u => (Guid?)u.Id), context.OrganizationUsers.Select(ou => ou.UserId));
        Assert.Equal(rosterEmails, context.Registry.UserCredentials.Select(c => c.Email));
    }

    [Fact]
    public async Task RosterUsersGetFirstAndLastNameAsDisplayName()
    {
        var reader = new StubSeedReader().Add("rosters.test", TwoUserRoster());
        var context = NewContext(new SeederSettings(), reader);
        PreloadOrganization(context);

        await new CreateRosterStep("test").ExecuteAsync(context);

        var names = context.Users.Select(u => u.Name).OrderBy(n => n).ToList();
        Assert.Equal(["Member One", "The Owner"], names);
    }

    [Fact]
    public async Task WithOwnerEmailOverride_FirstOwnerRoleUserGetsOverride()
    {
        var reader = new StubSeedReader().Add("rosters.test", TwoUserRoster());
        var context = NewContext(new SeederSettings(OwnerEmailOverride: "owner-override@bw.example"), reader);
        PreloadOrganization(context);

        await new CreateRosterStep("test").ExecuteAsync(context);

        Assert.Equal("owner-override@bw.example", context.Owner!.Email);
    }

    [Fact]
    public async Task WithOwnerEmailOverride_NonOwnerUsersKeepPrefixAtDomain()
    {
        var reader = new StubSeedReader().Add("rosters.test", TwoUserRoster());
        var context = NewContext(new SeederSettings(OwnerEmailOverride: "owner-override@bw.example"), reader);
        PreloadOrganization(context);

        await new CreateRosterStep("test").ExecuteAsync(context);

        var nonOwner = context.Users.Single(u => u.Email != "owner-override@bw.example");
        Assert.Equal($"member.one@{TestDomain}", nonOwner.Email);
    }

    [Fact]
    public async Task WithOwnerEmailOverride_GroupMembershipResolvedByPrefix()
    {
        // Group "Everyone" references both users by FirstName.LastName prefix, NOT by email.
        // Override changes the stored email but not the lookup key, so membership must remain intact.
        var reader = new StubSeedReader().Add("rosters.test", RosterWithGroup());
        var context = NewContext(new SeederSettings(OwnerEmailOverride: "owner-override@bw.example"), reader);
        PreloadOrganization(context);

        await new CreateRosterStep("test").ExecuteAsync(context);

        Assert.Single(context.Groups);
        Assert.Equal(2, context.GroupUsers.Count);
        var orgUserIds = context.OrganizationUsers.Select(ou => ou.Id).ToHashSet();
        Assert.All(context.GroupUsers, gu => Assert.Contains(gu.OrganizationUserId, orgUserIds));
    }

    [Fact]
    public async Task WithOwnerEmailOverride_AndManglingEnabled_OverrideIsMangled()
    {
        var mangler = new ManglerService();
        var reader = new StubSeedReader().Add("rosters.test", TwoUserRoster());
        var context = NewContextWithMangler(
            new SeederSettings(OwnerEmailOverride: "jared@bw.example"),
            mangler,
            reader);
        PreloadOrganization(context);

        await new CreateRosterStep("test").ExecuteAsync(context);

        Assert.NotEqual("jared@bw.example", context.Owner!.Email);
        Assert.Matches(new Regex(@"^jared\+[a-f0-9]{8}@bw\.example$"), context.Owner.Email);

        // Non-owner roster users still get the mangled {prefix}@{domain} form, not the override.
        var nonOwner = context.Users.Single(u => u.Id != context.Owner.Id);
        Assert.Matches(new Regex($@"^member\.one\+[a-f0-9]{{8}}@{Regex.Escape(TestDomain)}$"), nonOwner.Email);
    }

    [Fact]
    public async Task WithOwnerEmailOverride_OnlyFirstOwnerRoleUserGetsOverride()
    {
        // If a roster declares two owner-role users, only the first one receives the override.
        // Second owner falls back to firstname.lastname@domain.
        var roster = new SeedRoster
        {
            Users =
            [
                new SeedRosterUser { FirstName = "First", LastName = "Owner", Role = "owner" },
                new SeedRosterUser { FirstName = "Second", LastName = "Owner", Role = "owner" }
            ]
        };
        var reader = new StubSeedReader().Add("rosters.test", roster);
        var context = NewContext(new SeederSettings(OwnerEmailOverride: "override@bw.example"), reader);
        PreloadOrganization(context);

        await new CreateRosterStep("test").ExecuteAsync(context);

        var emails = context.Users.Select(u => u.Email).OrderBy(e => e).ToList();
        Assert.Contains("override@bw.example", emails);
        Assert.Contains($"second.owner@{TestDomain}", emails);
        Assert.Equal(2, emails.Count);
    }

    [Fact]
    public async Task RosterEmailOverride_StoresOverride_AndResolvesReferencesByPrefix()
    {
        // Group "Everyone" references both users by FirstName.LastName prefix; the override only
        // changes the stored email, so membership must remain intact.
        var roster = new SeedRoster
        {
            Users =
            [
                new SeedRosterUser { FirstName = "Owen", LastName = "Owner", Role = "owner", Email = "owner@bw.example" },
                new SeedRosterUser { FirstName = "Uma", LastName = "User", Role = "user", Email = "user@bw.example" }
            ],
            Groups =
            [
                new SeedRosterGroup { Name = "Everyone", Members = ["owen.owner", "uma.user"] }
            ]
        };
        var reader = new StubSeedReader().Add("rosters.test", roster);
        var context = NewContext(new SeederSettings(), reader);
        PreloadOrganization(context);

        await new CreateRosterStep("test").ExecuteAsync(context);

        var emails = context.Users.Select(u => u.Email).OrderBy(e => e).ToList();
        Assert.Equal(["owner@bw.example", "user@bw.example"], emails);
        Assert.Equal(2, context.GroupUsers.Count);
    }

    [Fact]
    public async Task RosterEmailOverride_CliOwnerEmailOverrideStillWins()
    {
        var roster = new SeedRoster
        {
            Users = [new SeedRosterUser { FirstName = "Owen", LastName = "Owner", Role = "owner", Email = "owner@bw.example" }]
        };
        var reader = new StubSeedReader().Add("rosters.test", roster);
        var context = NewContext(new SeederSettings(OwnerEmailOverride: "cli-owner@bw.example"), reader);
        PreloadOrganization(context);

        await new CreateRosterStep("test").ExecuteAsync(context);

        Assert.Equal("cli-owner@bw.example", context.Owner!.Email);
    }

    [Fact]
    public async Task RosterEmailOverride_DuplicateEmails_Throw()
    {
        var roster = new SeedRoster
        {
            Users =
            [
                new SeedRosterUser { FirstName = "Owen", LastName = "Owner", Role = "owner", Email = "same@bw.example" },
                new SeedRosterUser { FirstName = "Uma", LastName = "User", Role = "user", Email = "same@bw.example" }
            ]
        };
        var reader = new StubSeedReader().Add("rosters.test", roster);
        var context = NewContext(new SeederSettings(), reader);
        PreloadOrganization(context);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new CreateRosterStep("test").ExecuteAsync(context));
        Assert.Contains("Duplicate email 'same@bw.example'", ex.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RosterEmailOverride_BlankOverride_FallsBackToDerivedEmail(string blankOverride)
    {
        var roster = new SeedRoster
        {
            Users = [new SeedRosterUser { FirstName = "Owen", LastName = "Owner", Role = "owner", Email = blankOverride }]
        };
        var reader = new StubSeedReader().Add("rosters.test", roster);
        var context = NewContext(new SeederSettings(), reader);
        PreloadOrganization(context);

        await new CreateRosterStep("test").ExecuteAsync(context);

        Assert.Equal($"owen.owner@{TestDomain}", context.Owner!.Email);
    }

    [Fact]
    public async Task RosterWithoutOwner_SharesOneOrganizationKeyWithTheOwnerAddedLater()
    {
        var roster = new SeedRoster
        {
            Users = [new SeedRosterUser { FirstName = "Uma", LastName = "User", Role = "user" }]
        };
        var context = NewContext(new SeederSettings(), new StubSeedReader().Add("rosters.test", roster));
        CreateOrganizationStep.FromParams(TestOrgName, TestDomain).Execute(context);

        await new CreateRosterStep("test").ExecuteAsync(context);
        var organizationKey = context.OrgKey;
        await new CreateOwnerStep().ExecuteAsync(context);

        Assert.NotNull(organizationKey);
        Assert.Equal(organizationKey, context.OrgKey);
        Assert.Equal(2, context.OrganizationUsers.Count);
        Assert.All(context.OrganizationUsers, member => Assert.NotNull(member.Key));
    }

    private static SeedRoster TwoUserRoster() => new()
    {
        Users =
        [
            new SeedRosterUser { FirstName = "The", LastName = "Owner", Role = "owner" },
            new SeedRosterUser { FirstName = "Member", LastName = "One", Role = "user" }
        ]
    };

    private static SeedRoster RosterWithGroup() => new()
    {
        Users =
        [
            new SeedRosterUser { FirstName = "The", LastName = "Owner", Role = "owner" },
            new SeedRosterUser { FirstName = "Member", LastName = "One", Role = "user" }
        ],
        Groups =
        [
            new SeedRosterGroup { Name = "Everyone", Members = ["the.owner", "member.one"] }
        ]
    };
}
