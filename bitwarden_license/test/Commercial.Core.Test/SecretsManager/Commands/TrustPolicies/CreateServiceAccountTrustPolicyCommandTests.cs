using Bit.Commercial.Core.SecretsManager.Commands.TrustPolicies;
using Bit.Core.Exceptions;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.SecretsManager.TrustPolicies;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Commercial.Core.Test.SecretsManager.Commands.TrustPolicies;

[SutProviderCustomize]
public class CreateServiceAccountTrustPolicyCommandTests
{
    private const string Name = "2.AAAA|BBBB|CCCC";
    private const string Issuer = "https://issuer.example.com";

    [Theory, BitAutoData]
    public async Task CreateAsync_Valid_UsesServiceAccountIdsAndCompiledConditions(
        SutProvider<CreateServiceAccountTrustPolicyCommand> sutProvider, ServiceAccount serviceAccount)
    {
        var repo = sutProvider.GetDependency<IServiceAccountTrustPolicyRepository>();
        repo.CountByServiceAccountIdAsync(serviceAccount.Id).Returns(0);
        repo.CreateAsync(Arg.Any<ServiceAccountTrustPolicy>()).Returns(ci => ci.Arg<ServiceAccountTrustPolicy>());

        var result = await sutProvider.Sut.CreateAsync(serviceAccount, Name, Issuer, "kubernetes", "ns", "sa");

        Assert.Equal(serviceAccount.Id, result.ServiceAccountId);
        Assert.Equal(serviceAccount.OrganizationId, result.OrganizationId);
        var document = TrustPolicyDocumentSerializer.TryDeserialize(result.ConditionsJson);
        Assert.NotNull(document);
        Assert.True(KubernetesTrustPolicyTemplate.SatisfiesInvariants(document));
        Assert.Equal("system:serviceaccount:ns:sa", document.Conditions[0].Value);
    }

    [Theory, BitAutoData]
    public async Task CreateAsync_Existing19_Succeeds(
        SutProvider<CreateServiceAccountTrustPolicyCommand> sutProvider, ServiceAccount serviceAccount)
    {
        var repo = sutProvider.GetDependency<IServiceAccountTrustPolicyRepository>();
        repo.CountByServiceAccountIdAsync(serviceAccount.Id).Returns(19);
        repo.CreateAsync(Arg.Any<ServiceAccountTrustPolicy>()).Returns(ci => ci.Arg<ServiceAccountTrustPolicy>());

        await sutProvider.Sut.CreateAsync(serviceAccount, Name, Issuer, "kubernetes", "ns", "sa");

        await repo.Received(1).CreateAsync(Arg.Any<ServiceAccountTrustPolicy>());
    }

    [Theory, BitAutoData]
    public async Task CreateAsync_Existing20_RejectsTwentyFirst(
        SutProvider<CreateServiceAccountTrustPolicyCommand> sutProvider, ServiceAccount serviceAccount)
    {
        var repo = sutProvider.GetDependency<IServiceAccountTrustPolicyRepository>();
        repo.CountByServiceAccountIdAsync(serviceAccount.Id).Returns(20);

        await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.CreateAsync(serviceAccount, Name, Issuer, "kubernetes", "ns", "sa"));
        await repo.DidNotReceiveWithAnyArgs().CreateAsync(default!);
    }

    [Theory]
    [BitAutoData("http://issuer.example.com")] // not https
    [BitAutoData("https://10.0.0.1")] // IPv4 literal
    [BitAutoData("https://[::1]")] // IPv6 literal
    [BitAutoData("https://2130706433")] // numeric host Uri normalizes to an IPv4 literal
    [BitAutoData("https://user:pw@issuer.example.com")] // userinfo
    [BitAutoData("https://issuer.example.com?a=b")] // query
    [BitAutoData("https://issuer.example.com#frag")] // fragment
    [BitAutoData("https://issuer.example.com#")] // empty fragment
    [BitAutoData("https://issuer.example.com:8443")] // non-default port
    [BitAutoData("not a url")]
    [BitAutoData("")]
    public async Task CreateAsync_InvalidIssuer_Throws(string issuer,
        SutProvider<CreateServiceAccountTrustPolicyCommand> sutProvider, ServiceAccount serviceAccount)
    {
        await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.CreateAsync(serviceAccount, Name, issuer, "kubernetes", "ns", "sa"));
        await sutProvider.GetDependency<IServiceAccountTrustPolicyRepository>().DidNotReceiveWithAnyArgs()
            .CreateAsync(default!);
    }

    [Theory]
    [BitAutoData("https://issuer.example.com:443/path")] // explicit default port and path allowed
    [BitAutoData("https://issuer.example.com/")]
    public async Task CreateAsync_ValidIssuerVariants_Succeed(string issuer,
        SutProvider<CreateServiceAccountTrustPolicyCommand> sutProvider, ServiceAccount serviceAccount)
    {
        var repo = sutProvider.GetDependency<IServiceAccountTrustPolicyRepository>();
        repo.CreateAsync(Arg.Any<ServiceAccountTrustPolicy>()).Returns(ci => ci.Arg<ServiceAccountTrustPolicy>());

        await sutProvider.Sut.CreateAsync(serviceAccount, Name, issuer, "kubernetes", "ns", "sa");
    }

    [Theory]
    [BitAutoData("custom", "ns", "sa")] // unknown template
    [BitAutoData("kubernetes", "Bad_NS", "sa")] // invalid namespace
    [BitAutoData("kubernetes", "ns", "sa:extra")] // colon would inject an extra sub segment
    [BitAutoData("kubernetes", "", "sa")]
    public async Task CreateAsync_InvalidTemplateInput_Throws(string template, string ns, string sa,
        SutProvider<CreateServiceAccountTrustPolicyCommand> sutProvider, ServiceAccount serviceAccount)
    {
        await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.CreateAsync(serviceAccount, Name, Issuer, template, ns, sa));
    }
}
