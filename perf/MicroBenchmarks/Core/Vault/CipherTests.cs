using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using BenchmarkDotNet.Attributes;
using Bit.Core.Utilities;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Models.Data;

namespace Bit.MicroBenchmarks.Core.Vault;

/// <summary>
/// <see cref="Cipher.IsDataBlobEncrypted"/> runs once per cipher whenever a sync or cipher list response is
/// built, so this measures it over a whole vault.
/// </summary>
[MemoryDiagnoser]
public class CipherTests
{
    private const int _vaultSize = 1_000;

    private static readonly JsonSerializerOptions _unescaped = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private Cipher[] _ciphers = null!;

    public enum CipherDataShape
    {
        /// <summary>Field-level data as the API stores it today: base64 '+' is written as <c>\u002B</c>.</summary>
        Escaped,

        /// <summary>Field-level data with base64 stored verbatim.</summary>
        Unescaped,

        /// <summary>Blob-encrypted data, the only shape the probe answers <c>true</c> for.</summary>
        Blob,
    }

    [Params(CipherDataShape.Escaped, CipherDataShape.Unescaped, CipherDataShape.Blob)]
    public CipherDataShape Shape { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(42);
        _ciphers = Enumerable.Range(0, _vaultSize)
            .Select(_ => new Cipher { Type = CipherType.Login, Data = CreateData(random) })
            .ToArray();
    }

    [Benchmark]
    public int IsDataBlobEncrypted()
    {
        var count = 0;
        foreach (var cipher in _ciphers)
        {
            if (cipher.IsDataBlobEncrypted())
            {
                count++;
            }
        }
        return count;
    }

    private string CreateData(Random random)
    {
        if (Shape == CipherDataShape.Blob)
        {
            return $"{{\"format_version\":1,\"wrapped_cek\":\"{EncString(random, 64)}\"," +
                $"\"envelope\":\"{EncString(random, 700)}\"}}";
        }

        var data = new CipherLoginData
        {
            Name = EncString(random, 20),
            Notes = random.Next(4) == 0 ? EncString(random, random.Next(40, 400)) : null,
            Username = EncString(random, 24),
            Password = EncString(random, 24),
            Totp = random.Next(5) == 0 ? EncString(random, 48) : null,
            Uris = Enumerable.Range(0, random.Next(1, 3))
                .Select(_ => new CipherLoginData.CipherLoginUriData
                {
                    Uri = EncString(random, 40),
                    UriChecksum = EncString(random, 44),
                })
                .ToList(),
            Fields = random.Next(5) == 0
                ? Enumerable.Range(0, random.Next(1, 4))
                    .Select(_ => new CipherFieldData
                    {
                        Type = FieldType.Text,
                        Name = EncString(random, 12),
                        Value = EncString(random, 24),
                    })
                    .ToList()
                : null,
            PasswordHistory = random.Next(4) == 0
                ? Enumerable.Range(0, random.Next(1, 6))
                    .Select(_ => new CipherPasswordHistoryData
                    {
                        Password = EncString(random, 24),
                        LastUsedDate = DateTime.UnixEpoch,
                    })
                    .ToList()
                : null,
        };

        // JsonHelpers.IgnoreWritingNull is what the API uses when it persists a cipher.
        return JsonSerializer.Serialize(data,
            Shape == CipherDataShape.Escaped ? JsonHelpers.IgnoreWritingNull : _unescaped);
    }

    // Shaped like an AES-CBC-HMAC EncString: 2.<iv>|<ciphertext>|<mac>
    private static string EncString(Random random, int plaintextLength)
    {
        var iv = new byte[16];
        var ciphertext = new byte[(plaintextLength / 16 + 1) * 16];
        var mac = new byte[32];
        random.NextBytes(iv);
        random.NextBytes(ciphertext);
        random.NextBytes(mac);
        return $"2.{Convert.ToBase64String(iv)}|{Convert.ToBase64String(ciphertext)}|{Convert.ToBase64String(mac)}";
    }
}
