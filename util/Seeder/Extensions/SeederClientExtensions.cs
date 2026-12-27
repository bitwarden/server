using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.Extensions;

internal static class SeederClientExtensions
{
    /// <summary>
    /// Loads the keys of an organization. Throws when <paramref name="organizationKey"/> does not unwrap the
    /// organization's private key.
    /// </summary>
    internal static async Task LoadOrganizationKeysAsync(
        this SeederClient client, Organization organization, string organizationKey)
    {
        if (string.IsNullOrEmpty(organization.PrivateKey))
        {
            throw new InvalidOperationException($"Organization {organization.Id} has no private key.");
        }

        using var keyLoading = client.KeyLoading();
        // The SeederApi returns the message of the inner exception if there is one, so these have none.
        try
        {
            await keyLoading.LoadOrganizationKeys(
                organization.Id.ToString(),
                organizationKey,
                new OrganizationAccountKeys.V1(organization.PrivateKey));
        }
        catch (KeyLoadingException ex)
        {
            throw new InvalidOperationException(
                $"Could not load the keys of organization {organization.Id}. Check that the organization key is the " +
                $"one returned when the organization was seeded. {ex.Message}");
        }
    }

    /// <summary>
    /// Loads the keys of a user encryption V1 account. Throws when <paramref name="userKey"/> does not unwrap the
    /// user's private key.
    /// </summary>
    internal static Task LoadUserKeysAsync(this SeederClient client, User user, string userKey) =>
        client.LoadUserKeysAsync(user.Id, user.PrivateKey, userKey);

    /// <inheritdoc cref="LoadUserKeysAsync(SeederClient, User, string)"/>
    /// <param name="allowUnreadablePrivateKey">
    /// Loads the user key without the private key when the user key does not unwrap the private key.
    /// </param>
    internal static async Task LoadUserKeysAsync(
        this SeederClient client,
        Guid userId,
        string? wrappedPrivateKey,
        string userKey,
        bool allowUnreadablePrivateKey = false)
    {
        if (string.IsNullOrEmpty(wrappedPrivateKey))
        {
            throw new InvalidOperationException($"User {userId} has no private key.");
        }

        using var keyLoading = client.KeyLoading();
        try
        {
            await keyLoading.LoadUserKeys(
                userId.ToString(),
                userKey,
                new WrappedAccountCryptographicState.V1(wrappedPrivateKey),
                allowUnreadablePrivateKey);
        }
        catch (KeyLoadingException ex)
        {
            throw new InvalidOperationException(
                $"Could not load the keys of user {userId}. Check that the user key is the one returned when the " +
                $"user was seeded, and that the user was not seeded with a corrupted private key. {ex.Message}");
        }
    }
}
