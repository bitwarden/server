#nullable enable

using System.Reflection;
using System.Text.Json;
using Bit.Core.Utilities;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bit.SharedWeb.Swagger;

/// <summary>
///  Set the format of any strings that are decorated with the <see cref="EncryptedStringAttribute"/> to "x-enc-string",
///  and with the <see cref="UnsignedSharedKeyAttribute"/> to "x-unsigned-shared-key".
///  This will allow the generated bindings to use a more appropriate type for encrypted strings.
/// </summary>
public class EncryptedStringSchemaFilter : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (context.Type == null || schema.Properties == null)
            return;

        foreach (var prop in context.Type.GetProperties())
        {
            // Only apply to string properties
            if (prop.PropertyType != typeof(string))
                continue;

            var format = Format(prop);
            if (format == null)
                continue;

            // Convert prop.Name to camelCase for JSON schema property lookup
            var jsonPropName = JsonNamingPolicy.CamelCase.ConvertName(prop.Name);

            if (schema.Properties.TryGetValue(jsonPropName, out var value) && value is OpenApiSchema innerSchema)
            {
                innerSchema.Format = format;
            }
        }
    }

    private static string? Format(PropertyInfo prop)
    {
        if (prop.IsDefined(typeof(EncryptedStringAttribute), true))
        {
            return "x-enc-string";
        }

        if (prop.IsDefined(typeof(UnsignedSharedKeyAttribute), true))
        {
            return "x-unsigned-shared-key";
        }

        return null;
    }
}
