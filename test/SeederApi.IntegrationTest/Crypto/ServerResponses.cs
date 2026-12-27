using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bit.Core.Entities;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;

namespace Bit.SeederApi.IntegrationTest.Crypto;

/// <summary>
/// Builds the JSON that the server sends to a client for a stored entity, for the decryption functions of the SDK.
/// </summary>
internal static class ServerResponses
{
    internal static string ForCipher(Cipher cipher)
    {
        var data = CamelCaseKeys(JsonNode.Parse(cipher.Data)!).AsObject();
        var response = new JsonObject
        {
            ["id"] = cipher.Id,
            ["organizationId"] = cipher.OrganizationId,
            ["type"] = (int)cipher.Type,
            ["key"] = cipher.Key,
            ["reprompt"] = (int)(cipher.Reprompt ?? CipherRepromptType.None),
            ["creationDate"] = cipher.CreationDate,
            ["revisionDate"] = cipher.RevisionDate,
            ["attachments"] = JsonSerializer.SerializeToNode(cipher.GetAttachments()?.Select(attachment => new
            {
                id = attachment.Key,
                fileName = attachment.Value.FileName,
                key = attachment.Value.Key,
                size = attachment.Value.Size.ToString(CultureInfo.InvariantCulture)
            }))
        };

        foreach (var name in new[] { "name", "notes", "fields", "passwordHistory" })
        {
            response[name] = data[name]?.DeepClone();
        }

        response[TypeProperty(cipher.Type)] = data;
        return response.ToJsonString();
    }

    internal static string ForCollection(Collection collection) => JsonSerializer.Serialize(new
    {
        id = collection.Id,
        organizationId = collection.OrganizationId,
        name = collection.Name,
        type = (int)collection.Type
    });

    internal static string ForFolder(Folder folder) => JsonSerializer.Serialize(new
    {
        id = folder.Id,
        name = folder.Name,
        revisionDate = folder.RevisionDate
    });

    internal static string ForProject(Project project) => JsonSerializer.Serialize(new
    {
        id = project.Id,
        organizationId = project.OrganizationId,
        name = project.Name,
        creationDate = project.CreationDate,
        revisionDate = project.RevisionDate
    });

    internal static string ForSecret(Secret secret) => JsonSerializer.Serialize(new
    {
        id = secret.Id,
        organizationId = secret.OrganizationId,
        key = secret.Key,
        value = secret.Value,
        note = secret.Note,
        creationDate = secret.CreationDate,
        revisionDate = secret.RevisionDate
    });

    internal static string ForServiceAccount(ServiceAccount serviceAccount) => JsonSerializer.Serialize(new
    {
        id = serviceAccount.Id,
        organizationId = serviceAccount.OrganizationId,
        name = serviceAccount.Name,
        creationDate = serviceAccount.CreationDate,
        revisionDate = serviceAccount.RevisionDate
    });

    internal static string TypeProperty(CipherType type) => type switch
    {
        CipherType.SSHKey => "sshKey",
        _ => JsonNamingPolicy.CamelCase.ConvertName(type.ToString())
    };

    private static JsonNode CamelCaseKeys(JsonNode node) => node switch
    {
        JsonObject source => new JsonObject(source.Select(property => KeyValuePair.Create(
            JsonNamingPolicy.CamelCase.ConvertName(property.Key),
            property.Value is null ? null : (JsonNode?)CamelCaseKeys(property.Value)))),
        JsonArray source => new JsonArray(source.Select(item => item is null ? null : CamelCaseKeys(item)).ToArray()),
        _ => node.DeepClone()
    };
}
