using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bit.Api.AdminConsole.Partnerships;

/// <summary>
/// Marks a string property whose value is a snake_case name of <paramref name="enumType"/>, so the partner OpenAPI
/// document lists the allowed values.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class PartnershipEnumValuesAttribute(Type enumType) : Attribute
{
    public IReadOnlyList<string> Values { get; } = Enum.GetNames(enumType)
        .Select(JsonNamingPolicy.SnakeCaseLower.ConvertName)
        .ToList();

    public static List<JsonNode> ToNodes(IEnumerable<string> values) =>
        values.Select(value => (JsonNode)JsonValue.Create(value)).ToList();
}

/// <summary>
/// Applies <see cref="PartnershipEnumValuesAttribute"/> to body and response properties.
/// </summary>
public sealed class PartnershipEnumValuesSchemaFilter : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (schema is OpenApiSchema concrete &&
            context.MemberInfo?.GetCustomAttribute<PartnershipEnumValuesAttribute>() is { } attribute)
        {
            concrete.Enum = PartnershipEnumValuesAttribute.ToNodes(attribute.Values);
        }
    }
}

/// <summary>
/// Applies <see cref="PartnershipEnumValuesAttribute"/> to query parameters bound from a model property.
/// </summary>
public sealed class PartnershipEnumValuesParameterFilter : IParameterFilter
{
    public void Apply(IOpenApiParameter parameter, ParameterFilterContext context)
    {
        if (parameter.Schema is OpenApiSchema schema &&
            context.PropertyInfo?.GetCustomAttribute<PartnershipEnumValuesAttribute>() is { } attribute)
        {
            schema.Enum = PartnershipEnumValuesAttribute.ToNodes(attribute.Values);
        }
    }
}
