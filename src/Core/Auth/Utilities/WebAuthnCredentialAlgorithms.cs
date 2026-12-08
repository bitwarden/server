using Bit.Core.Exceptions;
using Bit.Core.Settings;
using Fido2NetLib;

namespace Bit.Core.Auth.Utilities;

/// <summary>
/// The key algorithms that the server accepts when a user registers a WebAuthn credential.
/// </summary>
public static class WebAuthnCredentialAlgorithms
{
    /// <summary>
    /// The validation error key when the settings exclude every accepted algorithm. Clients look for this key to show
    /// their own message, so it must not change.
    /// </summary>
    public const string NoRegistrationAlgorithmErrorKey = "RegistrationAlgorithms";

    /// <summary>
    /// The accepted algorithms, from most to least preferred. An authenticator creates the credential with the first
    /// algorithm in the offered list that it supports, and the server rejects a credential whose algorithm it did not
    /// offer.
    /// </summary>
    public static IReadOnlyList<PubKeyCredParam> PreferenceOrder { get; } =
    [
        PubKeyCredParam.ES512,
        PubKeyCredParam.ES384,
        PubKeyCredParam.PS512,
        PubKeyCredParam.PS384,
        PubKeyCredParam.PS256,
        PubKeyCredParam.RS512,
        PubKeyCredParam.RS384,
        PubKeyCredParam.RS256,
        PubKeyCredParam.Ed25519,
        PubKeyCredParam.ES256,
    ];

    /// <summary>
    /// Returns the algorithms to offer for a new registration: <see cref="PreferenceOrder"/> without the
    /// algorithms in <see cref="GlobalSettings.WebAuthnSettings.ExcludedRegistrationCoseAlgorithms"/>.
    /// </summary>
    /// <exception cref="BadRequestException">The settings exclude every accepted algorithm.</exception>
    public static IReadOnlyList<PubKeyCredParam> GetRegistrationAlgorithms(GlobalSettings.WebAuthnSettings settings)
    {
        var algorithms = RemoveExcluded(PreferenceOrder, settings);

        // WebAuthn treats an empty list as a request for its default algorithms, so an empty list must not be sent.
        if (algorithms.Count == 0)
        {
            throw new BadRequestException(NoRegistrationAlgorithmErrorKey,
                "No key algorithm is available for a new WebAuthn credential.");
        }

        return algorithms;
    }

    /// <summary>
    /// Returns <paramref name="algorithms"/>, in the same order, without the algorithms in
    /// <see cref="GlobalSettings.WebAuthnSettings.ExcludedRegistrationCoseAlgorithms"/>. Apply it to the stored options
    /// when a registration completes, so that a settings change also applies to registrations already in progress.
    /// </summary>
    public static IReadOnlyList<PubKeyCredParam> RemoveExcluded(
        IEnumerable<PubKeyCredParam> algorithms, GlobalSettings.WebAuthnSettings settings)
    {
        return algorithms.Where(p => !settings.ExcludedRegistrationCoseAlgorithms.Contains(p.Alg)).ToList();
    }

    /// <summary>
    /// Returns whether <paramref name="offered"/> leaves out an algorithm of <see cref="PreferenceOrder"/>.
    /// </summary>
    public static bool HasExcludedAlgorithms(IEnumerable<PubKeyCredParam> offered)
    {
        var offeredAlgorithms = offered.Select(p => p.Alg).ToHashSet();
        return PreferenceOrder.Any(p => !offeredAlgorithms.Contains(p.Alg));
    }
}
