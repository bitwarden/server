using System.Text;
using System.Text.Json;

namespace Bit.AgentAccessRelay;

/// <summary>
/// A frame of the agent access relay protocol (v0). Every frame is a JSON text message in the shape that Rust's
/// serde gives the <c>Messages</c> enum in <c>ap-relay-protocol</c>: externally tagged, with bytes as arrays of
/// numbers.
/// </summary>
internal abstract record RelayMessage;

internal sealed record AuthChallenge(byte[] Challenge) : RelayMessage;

internal sealed record AuthResponse(byte[] CoseKey, byte[] CoseSign1) : RelayMessage;

internal sealed record GetRendezvous : RelayMessage;

internal sealed record RendezvousInfo(string Code) : RelayMessage;

internal sealed record GetIdentity(string Code) : RelayMessage;

internal sealed record IdentityInfo(byte[] Fingerprint, byte[] CoseKey) : RelayMessage;

/// <summary>
/// A payload routed between clients. Clients leave <see cref="Source"/> out; the relay sets it to the sender's
/// authenticated fingerprint.
/// </summary>
internal sealed record Send(byte[]? Source, byte[] Destination, byte[] Payload) : RelayMessage;

internal static class RelayMessageCodec
{
    /// <summary>
    /// Parses one frame, or returns <see langword="null"/> when the text is not a known message.
    /// </summary>
    public static RelayMessage? Parse(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.String)
            {
                return root.GetString() == "GetRendezvous" ? new GetRendezvous() : null;
            }

            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            using var properties = root.EnumerateObject();
            if (!properties.MoveNext())
            {
                return null;
            }

            var variant = properties.Current;
            return variant.Name switch
            {
                "AuthChallenge" => new AuthChallenge(ReadBytes(variant.Value)),
                "AuthResponse" => new AuthResponse(
                    ReadBytes(variant.Value[0].GetProperty("cose_key_bytes")),
                    ReadBytes(variant.Value[1].GetProperty("cose_sign1_bytes"))),
                "GetRendezvous" => new GetRendezvous(),
                "RendezvousInfo" => new RendezvousInfo(ReadCode(variant.Value)),
                "GetIdentity" => new GetIdentity(ReadCode(variant.Value)),
                "IdentityInfo" => new IdentityInfo(
                    ReadBytes(variant.Value.GetProperty("fingerprint")),
                    ReadBytes(variant.Value.GetProperty("identity").GetProperty("cose_key_bytes"))),
                "Send" => new Send(
                    variant.Value.TryGetProperty("source", out var source) && source.ValueKind != JsonValueKind.Null
                        ? ReadBytes(source)
                        : null,
                    ReadBytes(variant.Value.GetProperty("destination")),
                    ReadBytes(variant.Value.GetProperty("payload"))),
                _ => null,
            };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException
                                      or IndexOutOfRangeException or FormatException)
        {
            return null;
        }
    }

    public static string Serialize(RelayMessage message)
    {
        if (message is GetRendezvous)
        {
            return "\"GetRendezvous\"";
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            switch (message)
            {
                case AuthChallenge m:
                    writer.WritePropertyName("AuthChallenge");
                    WriteBytes(writer, m.Challenge);
                    break;
                case AuthResponse m:
                    writer.WriteStartArray("AuthResponse");
                    writer.WriteStartObject();
                    writer.WritePropertyName("cose_key_bytes");
                    WriteBytes(writer, m.CoseKey);
                    writer.WriteEndObject();
                    writer.WriteStartObject();
                    writer.WritePropertyName("cose_sign1_bytes");
                    WriteBytes(writer, m.CoseSign1);
                    writer.WriteEndObject();
                    writer.WriteEndArray();
                    break;
                case RendezvousInfo m:
                    WriteCode(writer, "RendezvousInfo", m.Code);
                    break;
                case GetIdentity m:
                    WriteCode(writer, "GetIdentity", m.Code);
                    break;
                case IdentityInfo m:
                    writer.WriteStartObject("IdentityInfo");
                    writer.WritePropertyName("fingerprint");
                    WriteBytes(writer, m.Fingerprint);
                    writer.WriteStartObject("identity");
                    writer.WritePropertyName("cose_key_bytes");
                    WriteBytes(writer, m.CoseKey);
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                    break;
                case Send m:
                    writer.WriteStartObject("Send");
                    if (m.Source is not null)
                    {
                        writer.WritePropertyName("source");
                        WriteBytes(writer, m.Source);
                    }
                    writer.WritePropertyName("destination");
                    WriteBytes(writer, m.Destination);
                    writer.WritePropertyName("payload");
                    WriteBytes(writer, m.Payload);
                    writer.WriteEndObject();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(message), message.GetType().Name, null);
            }
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static byte[] ReadBytes(JsonElement element)
    {
        var bytes = new byte[element.GetArrayLength()];
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            bytes[index++] = item.GetByte();
        }

        return bytes;
    }

    private static string ReadCode(JsonElement element) =>
        element.GetProperty("code").GetString() ?? throw new FormatException("Rendezvous code is null.");

    private static void WriteBytes(Utf8JsonWriter writer, byte[] bytes)
    {
        writer.WriteStartArray();
        foreach (var b in bytes)
        {
            writer.WriteNumberValue(b);
        }
        writer.WriteEndArray();
    }

    private static void WriteCode(Utf8JsonWriter writer, string variant, string code)
    {
        writer.WriteStartObject(variant);
        writer.WriteString("code", code);
        writer.WriteEndObject();
    }
}
