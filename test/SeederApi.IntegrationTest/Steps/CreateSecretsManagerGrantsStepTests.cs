using Bit.Core.SecretsManager.Entities;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Steps;
using Xunit;
using static Bit.SeederApi.IntegrationTest.Steps.SeederStepTestHelpers;

namespace Bit.SeederApi.IntegrationTest.Steps;

public class CreateSecretsManagerGrantsStepTests
{
    private static readonly Guid _organizationUserId = Guid.NewGuid();

    private static readonly Guid _groupId = Guid.NewGuid();

    private static readonly Guid _projectId = Guid.NewGuid();

    private static readonly Guid _machineAccountId = Guid.NewGuid();

    [Fact]
    public void Execute_UserOnProject_LinksOrganizationUserAndProject()
    {
        var policy = Assert.IsType<UserProjectAccessPolicy>(Assert.Single(
            Execute(new SeedSecretsManagerGrant { User = "julian.marsh", Project = "ci-runners" })));

        Assert.Equal(
            (_organizationUserId, _projectId, true, false),
            (policy.OrganizationUserId, policy.GrantedProjectId, policy.Read, policy.Write));
    }

    [Fact]
    public void Execute_UserOnMachineAccount_LinksOrganizationUserAndServiceAccount()
    {
        var policy = Assert.IsType<UserServiceAccountAccessPolicy>(Assert.Single(
            Execute(new SeedSecretsManagerGrant { User = "julian.marsh", MachineAccount = "ci-deploy", Write = true })));

        Assert.Equal(
            (_organizationUserId, _machineAccountId, true, true),
            (policy.OrganizationUserId, policy.GrantedServiceAccountId, policy.Read, policy.Write));
    }

    [Fact]
    public void Execute_GroupOnProject_LinksGroupAndProject()
    {
        var policy = Assert.IsType<GroupProjectAccessPolicy>(Assert.Single(
            Execute(new SeedSecretsManagerGrant { Group = "Finance", Project = "ci-runners" })));

        Assert.Equal((_groupId, _projectId), (policy.GroupId, policy.GrantedProjectId));
    }

    [Fact]
    public void Execute_GroupOnMachineAccount_LinksGroupAndServiceAccount()
    {
        var policy = Assert.IsType<GroupServiceAccountAccessPolicy>(Assert.Single(
            Execute(new SeedSecretsManagerGrant { Group = "Finance", MachineAccount = "ci-deploy" })));

        Assert.Equal((_groupId, _machineAccountId), (policy.GroupId, policy.GrantedServiceAccountId));
    }

    [Fact]
    public void Execute_RepeatedGrantInAnotherCase_CreatesOnePolicy()
    {
        Assert.Single(Execute(
            new SeedSecretsManagerGrant { User = "julian.marsh", Project = "ci-runners" },
            new SeedSecretsManagerGrant { User = "Julian.Marsh", Project = "ci-runners" }));
    }

    private static List<BaseAccessPolicy> Execute(params SeedSecretsManagerGrant[] grants)
    {
        var context = NewContext(new SeederSettings());
        var userId = Guid.NewGuid();
        context.Registry.UserEmailPrefixToUserId["julian.marsh"] = userId;
        context.Registry.UserDigests.Add(new EntityRegistry.UserDigest(userId, _organizationUserId, "user-key"));
        context.Registry.FixtureGroupNameToId["Finance"] = _groupId;
        context.Registry.ProjectNameToId["ci-runners"] = _projectId;
        context.Registry.MachineAccountNameToId["ci-deploy"] = _machineAccountId;

        new CreateSecretsManagerGrantsStep([.. grants]).Execute(context);

        return context.AccessPolicies;
    }
}
