using Bit.Core.Auth.Utilities;
using Fido2NetLib.Objects;
using Xunit;

namespace Bit.Core.Test.Auth.Utilities;

public class WebAuthnCredentialAlgorithmsTests
{
    /// <summary>
    /// An authenticator uses the first algorithm in the list that it supports, so the list decides the key type for
    /// every authenticator that supports more than one. The order is:
    /// <list type="number">
    /// <item>ES512 and ES384, the elliptic-curve algorithms with a security level above 128 bits.</item>
    /// <item>RSA, with PS (RSA-PSS padding) ahead of RS (PKCS#1 v1.5 padding), because PSS is the more robust
    /// padding scheme.</item>
    /// <item>Ed25519 and ES256 last, the elliptic-curve algorithms with a 128-bit security level.</item>
    /// </list>
    /// Inside each group, a larger size comes first.
    /// </summary>
    [Fact]
    public void PreferenceOrder_IsExpectedOrder()
    {
        COSE.Algorithm[] expected =
        [
            COSE.Algorithm.ES512,
            COSE.Algorithm.ES384,
            COSE.Algorithm.PS512,
            COSE.Algorithm.PS384,
            COSE.Algorithm.PS256,
            COSE.Algorithm.RS512,
            COSE.Algorithm.RS384,
            COSE.Algorithm.RS256,
            COSE.Algorithm.EdDSA,
            COSE.Algorithm.ES256,
        ];

        Assert.Equal(expected, WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg));
    }

    /// <summary>
    /// The list keeps every algorithm the server accepted before, so no authenticator that could register before is
    /// now rejected. ES256 is the only algorithm that many authenticators support.
    /// </summary>
    [Theory]
    [InlineData(COSE.Algorithm.EdDSA)]
    [InlineData(COSE.Algorithm.ES256)]
    [InlineData(COSE.Algorithm.RS256)]
    [InlineData(COSE.Algorithm.PS256)]
    [InlineData(COSE.Algorithm.ES384)]
    [InlineData(COSE.Algorithm.RS384)]
    [InlineData(COSE.Algorithm.PS384)]
    [InlineData(COSE.Algorithm.ES512)]
    [InlineData(COSE.Algorithm.RS512)]
    [InlineData(COSE.Algorithm.PS512)]
    public void PreferenceOrder_IncludesAlgorithm(COSE.Algorithm algorithm)
    {
        Assert.Contains(WebAuthnCredentialAlgorithms.PreferenceOrder, p => p.Alg == algorithm);
    }

    [Fact]
    public void PreferenceOrder_HasNoDuplicates()
    {
        var algorithms = WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg).ToList();

        Assert.Equal(algorithms.Count, algorithms.Distinct().Count());
    }
}
