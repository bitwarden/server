using System.Text.Json;
using Bit.Core.SecretsManager.TrustPolicies;
using Xunit;

namespace Bit.Core.Test.SecretsManager.TrustPolicies;

public class TrustPolicyDocumentSerializerTests
{
    [Fact]
    public void K8sTemplate_RoundTrips_AndStillMatches()
    {
        Assert.True(KubernetesTrustPolicyTemplate.TryCompile("prod", "eso", out var document));

        var json = TrustPolicyDocumentSerializer.Serialize(document!);
        var read = TrustPolicyDocumentSerializer.TryDeserialize(json);

        Assert.NotNull(read);
        var policy = new TrustPolicy(Guid.NewGuid(), TrustPolicyConstants.TemplateKubernetes, read);
        var payload = JsonDocument.Parse("""{"sub":"system:serviceaccount:prod:eso"}""").RootElement.Clone();
        Assert.Equal(policy.Id, new TrustPolicyEvaluator().FindMatchingPolicy([policy], payload));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{not json")]
    public void TryDeserialize_Unreadable_ReturnsNull(string? json) =>
        Assert.Null(TrustPolicyDocumentSerializer.TryDeserialize(json));
}
