using System.Text.RegularExpressions;
using Bit.Core.Enums;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Services;
using Bit.Seeder.Steps;
using Xunit;
using static Bit.SeederApi.IntegrationTest.Steps.SeederStepTestHelpers;

namespace Bit.SeederApi.IntegrationTest.Steps;

public class CreateOwnerStepTests
{
    [Fact]
    public async Task NoOverride_OwnerEmailIsOwnerAtDomain()
    {
        var context = NewContext(new SeederSettings());
        PreloadOrganization(context);

        await new CreateOwnerStep().ExecuteAsync(context);

        Assert.NotNull(context.Owner);
        Assert.Equal($"owner@{TestDomain}", context.Owner!.Email);
    }

    [Fact]
    public async Task WithOwnerEmailOverride_OwnerEmailIsOverride()
    {
        var context = NewContext(new SeederSettings(OwnerEmailOverride: "jared@bw.example"));
        PreloadOrganization(context);

        await new CreateOwnerStep().ExecuteAsync(context);

        Assert.Equal("jared@bw.example", context.Owner!.Email);
    }

    [Fact]
    public async Task WithOwnerEmailOverride_AndManglingEnabled_OverrideIsMangledNotLiteral()
    {
        var mangler = new ManglerService();
        var context = NewContextWithMangler(
            new SeederSettings(OwnerEmailOverride: "jared@bw.example"),
            mangler);
        PreloadOrganization(context);

        await new CreateOwnerStep().ExecuteAsync(context);

        Assert.NotEqual("jared@bw.example", context.Owner!.Email);
        Assert.Matches(new Regex(@"^jared\+[a-f0-9]{8}@bw\.example$"), context.Owner.Email);
    }

    [Fact]
    public async Task NoOverride_AndManglingEnabled_DefaultOwnerEmailIsMangled()
    {
        // Sanity baseline: without an override, the default owner@<domain> still gets mangled
        // when mangling is enabled. Asserts our mangle interaction logic isn't override-specific.
        var mangler = new ManglerService();
        var context = NewContextWithMangler(new SeederSettings(), mangler);
        PreloadOrganization(context);

        await new CreateOwnerStep().ExecuteAsync(context);

        Assert.Matches(new Regex($@"^owner\+[a-f0-9]{{8}}@{Regex.Escape(TestDomain)}$"), context.Owner!.Email);
    }

    [Fact]
    public async Task LinksOwnerOrgUserToOrganizationAsConfirmedOwner()
    {
        var context = NewContext(new SeederSettings(OwnerEmailOverride: "jared@bw.example"));
        PreloadOrganization(context);

        await new CreateOwnerStep().ExecuteAsync(context);

        Assert.NotNull(context.OwnerOrgUser);
        Assert.Equal(context.Organization!.Id, context.OwnerOrgUser!.OrganizationId);
        Assert.Equal(OrganizationUserType.Owner, context.OwnerOrgUser.Type);
        Assert.Equal(OrganizationUserStatusType.Confirmed, context.OwnerOrgUser.Status);
    }
}
