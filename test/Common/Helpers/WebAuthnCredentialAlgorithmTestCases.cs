using Bit.Core.Auth.Utilities;
using Fido2NetLib.Objects;
using Xunit;

namespace Bit.Test.Common.Helpers;

/// <summary>
/// Theory data built from <see cref="WebAuthnCredentialAlgorithms.PreferenceOrder"/>, so that a test covers each
/// key algorithm that the server accepts when a user registers a WebAuthn credential.
/// </summary>
public static class WebAuthnCredentialAlgorithmTestCases
{
    /// <summary>
    /// Each key algorithm that the server accepts.
    /// </summary>
    public static TheoryData<COSE.Algorithm> AcceptedAlgorithms()
    {
        var data = new TheoryData<COSE.Algorithm>();
        foreach (var parameter in WebAuthnCredentialAlgorithms.PreferenceOrder)
        {
            data.Add(parameter.Alg);
        }

        return data;
    }

    /// <summary>
    /// The key algorithms that an authenticator supports, with the algorithm of the key it registers. The cases are
    /// each accepted algorithm on its own, and sets of algorithms in which the server's preference order decides.
    /// </summary>
    public static TheoryData<COSE.Algorithm[], COSE.Algorithm> RegistrationCases()
    {
        var data = new TheoryData<COSE.Algorithm[], COSE.Algorithm>();
        foreach (var parameter in WebAuthnCredentialAlgorithms.PreferenceOrder)
        {
            data.Add([parameter.Alg], parameter.Alg);
        }

        data.Add([COSE.Algorithm.ES256, COSE.Algorithm.ES384], COSE.Algorithm.ES384);
        data.Add([COSE.Algorithm.ES256, COSE.Algorithm.ES384, COSE.Algorithm.ES512], COSE.Algorithm.ES512);
        data.Add([COSE.Algorithm.ES256, COSE.Algorithm.RS256], COSE.Algorithm.RS256);
        data.Add([COSE.Algorithm.ES256, COSE.Algorithm.EdDSA], COSE.Algorithm.EdDSA);
        data.Add([COSE.Algorithm.RS256, COSE.Algorithm.PS256], COSE.Algorithm.PS256);
        data.Add([COSE.Algorithm.ES384, COSE.Algorithm.PS512], COSE.Algorithm.ES384);
        data.Add(
            [.. WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg).Reverse()],
            COSE.Algorithm.ES512);
        return data;
    }
}
