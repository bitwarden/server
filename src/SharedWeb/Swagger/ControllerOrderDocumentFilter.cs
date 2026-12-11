using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bit.SharedWeb.Swagger;

/// <summary>
/// Orders a document's tags, and its paths grouped by tag, by controller. Tags of the listed controllers come first,
/// in the given order, and all other tags follow alphabetically.
/// </summary>
/// <param name="documentName">The only document this filter applies to.</param>
/// <param name="controllerOrder">The controllers whose tags lead the document, in order.</param>
public class ControllerOrderDocumentFilter(string documentName, Type[] controllerOrder) : IDocumentFilter
{
    public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
    {
        if (context.DocumentName != documentName)
        {
            return;
        }

        // BuildOperationId gives each operation a unique "{controller}_{action}" ID, which leads back to its controller.
        var rankByOperationId = context.ApiDescriptions
            .Where(d => d.ActionDescriptor is ControllerActionDescriptor)
            .DistinctBy(SwaggerGenOptionsExt.BuildOperationId)
            .ToDictionary(SwaggerGenOptionsExt.BuildOperationId, d => Rank(((ControllerActionDescriptor)d.ActionDescriptor).ControllerTypeInfo));

        // A tag takes the best rank among its operations' controllers.
        var rankByTag = swaggerDoc.Paths.Values
            .SelectMany(p => p.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
            .SelectMany(o => o.Tags ?? Enumerable.Empty<OpenApiTagReference>(),
                (o, tag) => (tag.Name, Rank: rankByOperationId.GetValueOrDefault(o.OperationId ?? "", controllerOrder.Length)))
            .GroupBy(t => t.Name ?? "", t => t.Rank)
            .ToDictionary(g => g.Key, g => g.Min());

        int TagRank(string? tag) => rankByTag.GetValueOrDefault(tag ?? "", controllerOrder.Length);

        if (swaggerDoc.Tags is not null)
        {
            swaggerDoc.Tags = new HashSet<OpenApiTag>(swaggerDoc.Tags
                .OrderBy(t => TagRank(t.Name))
                .ThenBy(t => t.Name, StringComparer.Ordinal));
        }

        var orderedPaths = new OpenApiPaths();
        foreach (var (path, pathItem) in swaggerDoc.Paths
                     .OrderBy(p => TagRank(FirstTag(p.Value)))
                     .ThenBy(p => FirstTag(p.Value), StringComparer.Ordinal))
        {
            orderedPaths.Add(path, pathItem);
        }
        swaggerDoc.Paths = orderedPaths;
    }

    /// <summary>The controller's position in the list, or after every listed controller when it isn't listed.</summary>
    private int Rank(Type controller) => Array.IndexOf(controllerOrder, controller) is var i and >= 0 ? i : controllerOrder.Length;

    private static string? FirstTag(IOpenApiPathItem pathItem) =>
        pathItem.Operations?.Values.FirstOrDefault()?.Tags?.FirstOrDefault()?.Name;
}
