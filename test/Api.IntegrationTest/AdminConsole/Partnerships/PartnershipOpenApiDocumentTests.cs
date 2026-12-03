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
    public void PartnershipsDocument_IdempotentPostsDocumentIdempotencyHeaders()
    {
        var document = _swaggerProvider.GetSwagger("partnerships");

        var posts = PartnershipOperations(document)
            .Where(o => o.Name.StartsWith("POST ", StringComparison.Ordinal) && !o.Name.EndsWith("/activation-links"))
            .ToList();
        Assert.Equal(5, posts.Count);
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
    public void PartnershipsDocument_ActivationLinksIsNotIdempotent()
    {
        var document = _swaggerProvider.GetSwagger("partnerships");

        var operation = PartnershipOperations(document)
            .Single(o => o.Name == "POST /partnerships/v1/activation-links").Operation;
        Assert.DoesNotContain(operation.Parameters ?? [], p => p.Name == "Idempotency-Key");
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

    [Fact]
    public void PartnershipsDocument_ListsAllowedEnumValues()
    {
        var document = _swaggerProvider.GetSwagger("partnerships");
        var schemas = document.Components!.Schemas!;

        Assert.Equal(["premium"],
            EnumValues(Property(schemas["ProvisionEntitlementRequestModel"], "planType")));
        Assert.Equal(["billing_lapse", "customer_request", "subscription_ended", "fraud_hold", "plan_change",
                "administrative"],
            EnumValues(Property(schemas["TransitionEntitlementRequestModel"], "reason")));
        Assert.Equal(["provisioned", "active", "suspended", "canceled"],
            EnumValues(Property(schemas["PartnershipEntitlementResponseModel"], "state")));
        Assert.Equal(["pending", "running", "completed", "failed"],
            EnumValues(Property(schemas["PartnershipReconciliationExportResponseModel"], "status")));
    }

    [Fact]
    public void PartnershipsDocument_ListStateParameterListsAllowedValues()
    {
        var document = _swaggerProvider.GetSwagger("partnerships");

        var operation = PartnershipOperations(document)
            .Single(o => o.Name == "GET /partnerships/v1/entitlements").Operation;
        var state = Assert.Single(operation.Parameters!, p => p.Name == "state");
        Assert.Equal(["provisioned", "active", "suspended", "canceled"], EnumValues(state.Schema!));
    }

    private static IOpenApiSchema Property(IOpenApiSchema schema, string name) => schema.Properties![name];

    private static IEnumerable<string> EnumValues(IOpenApiSchema schema)
    {
        var resolved = schema is OpenApiSchemaReference reference ? reference.Target! : schema;
        var values = resolved.Enum ?? resolved.OneOf?.SelectMany(s => s.Enum ?? []).ToList() ?? [];
        return values.Select(v => v!.GetValue<string>());
    }

    private static IEnumerable<string> Operations(OpenApiDocument document) =>
        document.Paths.SelectMany(path => (path.Value.Operations ?? []).Keys
            .Select(method => $"{method.Method.ToUpperInvariant()} {path.Key}"));

    private static IEnumerable<(string Name, OpenApiOperation Operation)> PartnershipOperations(OpenApiDocument document) =>
        document.Paths.Where(path => path.Key.StartsWith("/partnerships/", StringComparison.Ordinal))
            .SelectMany(path => (path.Value.Operations ?? [])
                .Select(op => ($"{op.Key.Method.ToUpperInvariant()} {path.Key}", op.Value)));
}
