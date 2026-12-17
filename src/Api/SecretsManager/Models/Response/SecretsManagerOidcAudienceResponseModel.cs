#nullable enable

using Bit.Core.Models.Api;

namespace Bit.Api.SecretsManager.Models.Response;

public class SecretsManagerOidcAudienceResponseModel : ResponseModel
{
    public SecretsManagerOidcAudienceResponseModel(string audience) : base("secretsManagerOidcAudience")
    {
        Audience = audience;
    }

    public string Audience { get; }
}
