using System.Security.Cryptography;
using Bit.Seeder.Models;

namespace Bit.Seeder.Data.Generators;

/// <summary>
/// Generates structurally-valid but intentionally unusable SSH keys for test vault data.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Security by Design:</strong> These keys are deliberately marked with "FAKE" in the
/// PEM headers (e.g., "-----BEGIN FAKE RSA PRIVATE KEY-----") to ensure they cannot be
/// mistaken for or used as real credentials. The keys are cryptographically valid in structure
/// but are explicitly labeled to prevent any accidental production use.
/// </para>
/// <para>
/// <strong>Why realistic structure?</strong> Clients validate SSH key format for
/// display purposes (fingerprint rendering, key type detection, copy-to-clipboard formatting).
/// Using placeholder strings like "FAKE_KEY_HERE" would fail client-side validation and not
/// exercise the full code path during integration testing.
/// </para>
/// <para>
/// <strong>Context:</strong> This generator is part of the Seeder, which creates test data for
/// local development and integration testing only. All generated keys are encrypted with
/// organization keys before database storage, maintaining zero-knowledge architecture even
/// for test data.
/// </para>
/// <para>
/// <strong>Note:</strong> Keys are NOT deterministically seeded - RSA.Create() uses system RNG.
/// The pool provides variety but not cross-run reproducibility.
/// </para>
/// </remarks>
internal static class SshKeyDataGenerator
{
    private const int _poolSize = 500;

    /// <summary>
    /// One slot per pool key. Each slot generates its key the first time a caller asks for it, so a caller waits for
    /// at most one key, and parallel callers can fill different slots at the same time.
    /// </summary>
    private static readonly Lazy<SshKeyViewDto>[] _keyPool = CreateKeyPool();

    /// <summary>
    /// Returns the SSH key in the pool slot for <paramref name="index"/>. The same index returns the same key for
    /// the life of the process.
    /// </summary>
    internal static SshKeyViewDto GenerateByIndex(int index)
    {
        var slot = index % _poolSize;
        if (slot < 0)
        {
            slot += _poolSize;
        }

        return _keyPool[slot].Value;
    }

    /// <summary>
    /// Generates the key of every empty pool slot in parallel and returns the pool size.
    /// </summary>
    internal static int FillPool(CancellationToken cancellationToken)
    {
        var options = new ParallelOptions
        {
            // Key generation on every core starves the thread pool for seconds, so one core stays free for other work.
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1),
            CancellationToken = cancellationToken
        };

        Parallel.ForEach(_keyPool, options, slot => _ = slot.Value);

        return _keyPool.Length;
    }

    private static Lazy<SshKeyViewDto>[] CreateKeyPool()
    {
        var pool = new Lazy<SshKeyViewDto>[_poolSize];
        for (var i = 0; i < pool.Length; i++)
        {
            pool[i] = new Lazy<SshKeyViewDto>(GenerateKey);
        }

        return pool;
    }

    private static SshKeyViewDto GenerateKey()
    {
        using var rsa = RSA.Create(2048);
        return new SshKeyViewDto
        {
            PrivateKey = ExportPrivateKey(rsa),
            PublicKey = ExportPublicKey(rsa),
            Fingerprint = ComputeFingerprint(rsa),
        };
    }

    private static string ExportPrivateKey(RSA rsa)
    {
        var privateKeyBytes = rsa.ExportRSAPrivateKey();
        var base64 = Convert.ToBase64String(privateKeyBytes);
        var lines = new List<string> { "-----BEGIN FAKE RSA PRIVATE KEY-----" };
        for (var i = 0; i < base64.Length; i += 64)
        {
            lines.Add(base64.Substring(i, Math.Min(64, base64.Length - i)));
        }
        lines.Add("-----END FAKE RSA PRIVATE KEY-----");

        return string.Join("\n", lines);
    }

    private static string ExportPublicKey(RSA rsa)
    {
        var parameters = rsa.ExportParameters(false);

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        WriteString(writer, "ssh-rsa");
        WriteBigInteger(writer, parameters.Exponent!);
        WriteBigInteger(writer, parameters.Modulus!);

        var keyBlob = Convert.ToBase64String(ms.ToArray());
        return $"ssh-rsa {keyBlob} test@seeder";
    }

    private static string ComputeFingerprint(RSA rsa)
    {
        var parameters = rsa.ExportParameters(false);

        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        WriteString(writer, "ssh-rsa");
        WriteBigInteger(writer, parameters.Exponent!);
        WriteBigInteger(writer, parameters.Modulus!);

        var hash = SHA256.HashData(ms.ToArray());
        return $"SHA256:{Convert.ToBase64String(hash).TrimEnd('=')}";
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(value);
        WriteBytes(writer, bytes);
    }

    private static void WriteBigInteger(BinaryWriter writer, byte[] value)
    {
        if (value.Length > 0 && (value[0] & 0x80) != 0)
        {
            var padded = new byte[value.Length + 1];
            padded[0] = 0;
            Array.Copy(value, 0, padded, 1, value.Length);
            WriteBytes(writer, padded);
        }
        else
        {
            WriteBytes(writer, value);
        }
    }

    private static void WriteBytes(BinaryWriter writer, byte[] bytes)
    {
        var length = BitConverter.GetBytes(bytes.Length);
        if (BitConverter.IsLittleEndian)
        {
            Array.Reverse(length);
        }
        writer.Write(length);
        writer.Write(bytes);
    }
}
