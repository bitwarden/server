using Bit.Core.Auth.Utilities;
using Fido2NetLib.Objects;
using Xunit;
using static Fido2NetLib.Objects.COSE.Algorithm;

namespace Bit.Test.Common.Helpers;

/// <summary>
/// Theory data built from <see cref="WebAuthnCredentialAlgorithms.PreferenceOrder"/>, so that a test covers each
/// key algorithm that the server accepts when a user registers a WebAuthn credential.
/// </summary>
public static class WebAuthnCredentialAlgorithmTestCases
{
    private static IEnumerable<COSE.Algorithm> PreferenceOrder =>
        WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg);

    /// <summary>
    /// Each key algorithm that the server accepts, except EdDSA, in preference order. This is the likely
    /// <c>globalSettings:fido2:allowedAlgorithms</c> configuration for a deployment that does not allow EdDSA.
    /// </summary>
    public static IReadOnlyList<COSE.Algorithm> AllAlgorithmsExceptEdDsa { get; } =
        PreferenceOrder.Where(algorithm => algorithm != EdDSA).ToArray();

    /// <summary>
    /// Each key algorithm that the server accepts.
    /// </summary>
    public static TheoryData<COSE.Algorithm> AcceptedAlgorithms() => new(PreferenceOrder);

    /// <summary>
    /// Each algorithm in <see cref="AllAlgorithmsExceptEdDsa"/>.
    /// </summary>
    public static TheoryData<COSE.Algorithm> AcceptedAlgorithmsExceptEdDsa() => new(AllAlgorithmsExceptEdDsa);

    /// <summary>
    /// Cases of (algorithms the authenticator supports, algorithm it must select). An authenticator selects the first
    /// algorithm in the server's preference order that it supports.
    /// </summary>
    public static TheoryData<COSE.Algorithm[], COSE.Algorithm> AlgorithmSelectionCases()
    {
        var cases = new TheoryData<COSE.Algorithm[], COSE.Algorithm>();

        // An authenticator that supports only one accepted algorithm selects it. One case for each accepted algorithm
        // shows that each one can register.
        foreach (var algorithm in PreferenceOrder)
        {
            cases.Add([algorithm], algorithm);
        }

        // An authenticator that supports more than one accepted algorithm selects the one that the server prefers.
        // Each case lists its algorithms from least to most preferred. An authenticator that used the first algorithm
        // in its own list would select the wrong one, and the test would fail.

        // A larger elliptic curve comes before a smaller one.
        cases.Add([ES256, ES384], ES384);
        cases.Add([ES256, ES384, ES512], ES512);

        // RSA comes before ES256.
        cases.Add([ES256, RS256], RS256);

        // Ed25519 (EdDSA) comes before ES256.
        cases.Add([ES256, EdDSA], EdDSA);

        // RSA with PSS padding comes before RSA with PKCS#1 v1.5 padding.
        cases.Add([RS256, PS256], PS256);

        // ES384 comes before all RSA algorithms, also those with a larger hash.
        cases.Add([PS512, ES384], ES384);

        // An authenticator that supports every accepted algorithm selects the server's first choice.
        cases.Add([.. PreferenceOrder.Reverse()], ES512);

        return cases;
    }
}
