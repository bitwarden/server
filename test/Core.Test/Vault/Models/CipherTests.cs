using System.Text;
using System.Text.Json;
using Bit.Core.Test.AutoFixture.CipherFixtures;
using Bit.Core.Vault.Entities;
using Bit.Test.Common.AutoFixture.Attributes;
using Xunit;

namespace Bit.Core.Test.Models;

public class CipherTests
{
    [Theory]
    [UserCipherCustomize]
    [BitAutoData]
    public void Clone_UserCipher_CreatesExactCopy(Cipher cipher)
    {
        Assert.Equal(JsonSerializer.Serialize(cipher), JsonSerializer.Serialize(cipher.Clone()));
    }

    [Theory]
    [OrganizationCipherCustomize]
    [BitAutoData]
    public void Clone_OrganizationCipher_CreatesExactCopy(Cipher cipher)
    {
        Assert.Equal(JsonSerializer.Serialize(cipher), JsonSerializer.Serialize(cipher.Clone()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{\"Name\":\"x\"}")]
    [InlineData("   { \"Name\": \"x\" }")]
    [InlineData("2.iv|ct|mac")]
    [InlineData("plain string")]
    [InlineData("   2.iv|ct|mac")]
    [InlineData("{\"other_key\":1}")]
    [InlineData("\"format_version\"")]
    [InlineData("{\"Name\":\"format_version\"}")]
    [InlineData("{\"Fields\":[{\"format_version\":1}]}")]
    [InlineData("{\"Login\":{\"format_version\":1}}")]
    [InlineData("[{\"format_version\":1}]")]
    [InlineData("{\"Format_Version\":1}")]
    [InlineData("{\"format_version2\":1}")]
    [InlineData("{\"Name\":\"2.a\\u002Bb|c|d\",\"format\\u005Fversio\":1}")]
    [InlineData("{\"format\\u005Gversion\":1}")]
    [InlineData("{\"format\\U005Fversion\":1}")]
    [InlineData("{\"Name\":tru,\"format_version\":1}")]
    [InlineData("{\"format_version\"")]
    public void IsDataBlobEncrypted_LegacyEmptyOrInvalid_ReturnsFalse(string? data)
    {
        var cipher = new Cipher { Data = data! };
        Assert.False(cipher.IsDataBlobEncrypted());
    }

    [Theory]
    [InlineData("{\"format_version\":1,\"wrapped_cek\":\"abc\",\"envelope\":\"def\"}")]
    [InlineData("   { \"format_version\": 1, \"wrapped_cek\": \"abc\", \"envelope\": \"def\" }")]
    [InlineData("{\"wrapped_cek\":\"a\\u002Bb\",\"envelope\":{\"format_version\":0},\"format_version\":1}")]
    [InlineData("{\"format\\u005Fversion\":1}")]
    [InlineData("{\"format\\u005fversion\":1}")]
    [InlineData("{\"\\u0066ormat_version\":1}")]
    [InlineData("{\"format_versio\\u006E\":1}")]
    [InlineData("{\"forma\\u0074_\\u0076ersion\":1}")]
    [InlineData("{\"\\u0066\\u006F\\u0072\\u006d\\u0061\\u0074\\u005f\\u0076\\u0065\\u0072\\u0073\\u0069\\u006f\\u006E\":1}")]
    [InlineData("{\"format_version\":1,\"wrapped_cek\":")]
    public void IsDataBlobEncrypted_BlobData_ReturnsTrue(string data)
    {
        var cipher = new Cipher { Data = data };
        Assert.True(cipher.IsDataBlobEncrypted());
    }

    /// <summary>
    /// <see cref="Cipher.IsDataBlobEncrypted"/> rules most data out with a text search before it tokenizes
    /// anything. That shortcut must never change the answer, including for client-supplied data built to
    /// confuse it, so compare it with a plain tokenizing probe over generated documents.
    /// </summary>
    [Fact]
    public void IsDataBlobEncrypted_GeneratedData_MatchesTokenizingProbe()
    {
        var random = new Random(20261225);
        var blobCount = 0;
        var escapedBlobCount = 0;

        for (var i = 0; i < 20_000; i++)
        {
            var data = GenerateData(random);

            var expected = HasTopLevelFormatVersion(data);
            var actual = new Cipher { Data = data }.IsDataBlobEncrypted();

            Assert.True(expected == actual, $"Expected {expected} for data: {data}");
            if (expected)
            {
                blobCount++;
                if (!data.Contains("format_version"))
                {
                    escapedBlobCount++;
                }
            }
        }

        // Guard against a generator that stops producing the interesting cases.
        Assert.InRange(blobCount, 2_000, 18_000);
        Assert.InRange(escapedBlobCount, 500, blobCount);
    }

    /// <summary>The probe as it was before the text search was added in front of it.</summary>
    private static bool HasTopLevelFormatVersion(string data)
    {
        if (string.IsNullOrWhiteSpace(data))
        {
            return false;
        }

        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(data));

            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (reader.ValueTextEquals("format_version"))
                {
                    return true;
                }

                reader.Skip();
            }

            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static readonly string[] _keys =
    [
        "format_version", "format_version", "format_version", "format_versio", "format_version2", "Format_Version",
        "format", "_version", "Name", "Notes", "Fields", "wrapped_cek", "envelope", "", "format version"
    ];

    private static readonly string[] _noise =
    [
        "{", "}", "[", "]", "\"", ":", ",", "\\", "\\\\", "\\\"", "\\u", "\\u00", "\\u005", "\\u005F", "\\u0066",
        "\\u002B", "\\U005F", "format_version", "\"format_version\":1", " ", "\n", "\uFEFF", "\uD800", "é", "1", "null"
    ];

    private static string GenerateData(Random random)
    {
        var builder = new StringBuilder();
        if (random.Next(8) == 0)
        {
            builder.Append(' ', random.Next(1, 4));
        }

        AppendObject(builder, random, depth: 0);
        var data = builder.ToString();

        // Most documents stay well formed; the rest are cut short or have fragments spliced in.
        switch (random.Next(10))
        {
            case 0:
                return data[..random.Next(data.Length + 1)];
            case 1:
            case 2:
                for (var i = random.Next(1, 4); i > 0; i--)
                {
                    data = data.Insert(random.Next(data.Length + 1), _noise[random.Next(_noise.Length)]);
                }
                return data;
            case 3:
                return _noise[random.Next(_noise.Length)] + data;
            default:
                return data;
        }
    }

    private static void AppendObject(StringBuilder builder, Random random, int depth)
    {
        builder.Append('{');
        var propertyCount = random.Next(0, 5);
        for (var i = 0; i < propertyCount; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            AppendString(builder, random, _keys[random.Next(_keys.Length)], escapeChance: random.Next(3) == 0 ? 4 : 0);
            builder.Append(random.Next(6) == 0 ? " : " : ":");
            AppendValue(builder, random, depth);
        }
        builder.Append('}');
    }

    private static void AppendValue(StringBuilder builder, Random random, int depth)
    {
        switch (random.Next(depth < 3 ? 8 : 5))
        {
            case 0:
                builder.Append(random.Next(100));
                break;
            case 1:
                builder.Append(random.Next(2) == 0 ? "true" : "null");
                break;
            case 2:
            case 3:
            case 4:
                // Encrypted strings are base64, and System.Text.Json writes their '+' as an escape.
                AppendString(builder, random, random.Next(3) == 0 ? "format_version" : "2.a+b/c==|d+e|f=",
                    escapeChance: random.Next(2) == 0 ? 6 : 0);
                break;
            case 5:
                builder.Append('[');
                AppendObject(builder, random, depth + 1);
                builder.Append(']');
                break;
            default:
                AppendObject(builder, random, depth + 1);
                break;
        }
    }

    /// <summary>Writes a JSON string, spelling roughly one character in <paramref name="escapeChance"/> as an escape.</summary>
    private static void AppendString(StringBuilder builder, Random random, string value, int escapeChance)
    {
        builder.Append('"');
        foreach (var character in value)
        {
            if (character == '+' || (escapeChance > 0 && random.Next(escapeChance) == 0))
            {
                builder.Append("\\u").Append(((int)character).ToString(random.Next(2) == 0 ? "X4" : "x4"));
            }
            else
            {
                builder.Append(character);
            }
        }
        builder.Append('"');
    }
}
