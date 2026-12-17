using System.Text.Json;

namespace AgentAccessRelay.Test;

/// <summary>
/// Frames and a signed challenge response produced by the Rust <c>ap-relay-protocol</c> crate (agent-access 0.12.0),
/// so the tests check interop with the real clients. One file per identity algorithm.
/// </summary>
internal sealed class RustFixtures
{
    public static readonly RustFixtures Ed25519 = new("rust-wire-fixtures.json");
    public static readonly RustFixtures MlDsa65 = new("rust-wire-fixtures-mldsa.json");

    private readonly JsonElement _root;

    private RustFixtures(string fileName)
    {
        _root = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName))).RootElement;
    }

    public string Message(string name) => _root.GetProperty("messages").GetProperty(name).GetString()!;

    public string FingerprintHex => _root.GetProperty("fingerprintHex").GetString()!;

    public byte[] Challenge => Bytes("challengeJson");

    public byte[] OtherChallenge => Bytes("otherChallengeJson");

    private byte[] Bytes(string name) =>
        JsonSerializer.Deserialize<int[]>(_root.GetProperty(name).GetString()!)!.Select(b => (byte)b).ToArray();
}
