using System.Text.Json;
using Bit.Api.SecretsManager.Models.Request;
using Xunit;

namespace Bit.Api.Test.SecretsManager.Models.Request;

public class ServiceAccountTrustPolicyCreateRequestModelTests
{
    // MVC binds JSON bodies with System.Text.Json using web defaults.
    private static readonly JsonSerializerOptions _mvcOptions = new(JsonSerializerDefaults.Web);

    private const string ValidJson =
        """{"name":"2.AAAA|BBBB|CCCC","issuerUrl":"https://issuer.example.com","template":"kubernetes","namespace":"ns","serviceAccount":"sa"}""";

    [Fact]
    public void Deserialize_KnownProperties_Succeeds()
    {
        var model = JsonSerializer.Deserialize<ServiceAccountTrustPolicyCreateRequestModel>(ValidJson, _mvcOptions);

        Assert.NotNull(model);
        Assert.Equal("kubernetes", model.Template);
    }

    [Theory]
    [InlineData(""","conditions":[{"path":["sub"],"op":"equals","value":"x"}]""")]
    [InlineData(""","document":{"v":1}""")]
    [InlineData(",\"extra\":\"x\"")]
    public void Deserialize_UnknownProperty_Throws(string extra)
    {
        var json = ValidJson[..^1] + extra + "}";

        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize<ServiceAccountTrustPolicyCreateRequestModel>(json, _mvcOptions));
    }
}
