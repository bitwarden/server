using Bit.Api.IntegrationTest.Factories;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace Bit.Api.IntegrationTest.AdminConsole.Partnerships;

public class PartnershipOpenApiDocumentTests : IClassFixture<ApiApplicationFactory>
{
    private static readonly string[] _partnershipOperations =
    [
        "GET /partnerships/v1/entitlements",
        "GET /partnerships/v1/entitlements/{externalId}",
        "GET /partnerships/v1/partnership",
        "GET /partnerships/v1/reconciliation-exports/{id}",
        "POST /partnerships/v1/activation-links",
        "POST /partnerships/v1/entitlements",
        "POST /partnerships/v1/entitlements/{externalId}/cancel",
        "POST /partnerships/v1/entitlements/{externalId}/resume",
        "POST /partnerships/v1/entitlements/{externalId}/suspend",
        "POST /partnerships/v1/reconciliation-exports",
    ];

    private readonly ISwaggerProvider _swaggerProvider;

    public PartnershipOpenApiDocumentTests(ApiApplicationFactory factory)
    {
        _swaggerProvider = factory.GetService<ISwaggerProvider>();
    }

    [Fact]
    public void PartnershipsDocument_ListsEveryPartnershipOperation()
    {
        var document = _swaggerProvider.GetSwagger("partnerships");

        Assert.Equal(_partnershipOperations,
            Operations(document).Where(o => o.Contains(" /partnerships/", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("internal")]
    [InlineData("public")]
    public void OtherDocuments_ContainNoPartnershipPaths(string documentName)
    {
        var document = _swaggerProvider.GetSwagger(documentName);

        Assert.DoesNotContain(document.Paths.Keys, path => path.StartsWith("/partnerships/", StringComparison.Ordinal));
    }

    [Fact]
    public void PartnershipsDocument_SchemasCarryNoUserId()
    {
        var document = _swaggerProvider.GetSwagger("partnerships");

        var propertyNames = document.Components!.Schemas!.Values
            .SelectMany(schema => schema.Properties?.Keys ?? []);
        Assert.DoesNotContain(propertyNames, name => name.Equals("userId", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PartnershipsDocument_EveryResponseDocumentsRequestId()
    {
        var document = _swaggerProvider.GetSwagger("partnerships");

        var responses = PartnershipOperations(document).SelectMany(o => o.Operation.Responses!.Values);
        Assert.All(responses, response => Assert.Contains("X-Request-Id", response.Headers!.Keys));
    }

    [Fact]
    public void PartnershipsDocument_PostOperationsDocumentIdempotencyHeaders()
    {
        var document = _swaggerProvider.GetSwagger("partnerships");

        var posts = PartnershipOperations(document).Where(o => o.Name.StartsWith("POST ", StringComparison.Ordinal)).ToList();
        Assert.Equal(6, posts.Count);
        Assert.All(posts, post =>
        {
            var parameter = Assert.Single(post.Operation.Parameters!, p => p.Name == "Idempotency-Key");
            Assert.Equal(ParameterLocation.Header, parameter.In);
            Assert.False(parameter.Required);
            Assert.All(post.Operation.Responses!.Values,
                response => Assert.Contains("Idempotent-Replayed", response.Headers!.Keys));
        });
    }

    [Fact]
    public void PartnershipsDocument_GetOperationsDoNotDocumentIdempotency()
    {
        var document = _swaggerProvider.GetSwagger("partnerships");

        var gets = PartnershipOperations(document).Where(o => o.Name.StartsWith("GET ", StringComparison.Ordinal));
        Assert.All(gets, get =>
            Assert.DoesNotContain(get.Operation.Parameters ?? [], p => p.Name == "Idempotency-Key"));
    }

    [Fact]
    public void PartnershipsDocument_RateLimitedResponsesDocumentRetryAfter()
    {
        var document = _swaggerProvider.GetSwagger("partnerships");

        Assert.All(PartnershipOperations(document),
            o => Assert.Contains("Retry-After", o.Operation.Responses!["429"].Headers!.Keys));
    }

    [Fact]
    public void PartnershipsDocument_GetEntitlementDocumentsInvalidExternalId()
    {
        var document = _swaggerProvider.GetSwagger("partnerships");

        var operation = PartnershipOperations(document)
            .Single(o => o.Name == "GET /partnerships/v1/entitlements/{externalId}").Operation;
        Assert.Contains("400", operation.Responses!.Keys);
    }

    private static IEnumerable<string> Operations(OpenApiDocument document) =>
        document.Paths.SelectMany(path => (path.Value.Operations ?? []).Keys
            .Select(method => $"{method.Method.ToUpperInvariant()} {path.Key}"));

    private static IEnumerable<(string Name, OpenApiOperation Operation)> PartnershipOperations(OpenApiDocument document) =>
        document.Paths.Where(path => path.Key.StartsWith("/partnerships/", StringComparison.Ordinal))
            .SelectMany(path => (path.Value.Operations ?? [])
                .Select(op => ($"{op.Key.Method.ToUpperInvariant()} {path.Key}", op.Value)));
}
