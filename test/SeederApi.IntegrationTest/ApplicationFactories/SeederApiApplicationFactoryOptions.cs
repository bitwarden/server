namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

/// <summary>
/// The host settings that set one <see cref="SeederApiApplicationFactory"/> variant apart from another.
/// </summary>
internal sealed record SeederApiApplicationFactoryOptions
{
    /// <summary>
    /// Whether the host records the entities each play creates, so DELETE /seed/{playId} can remove them. When
    /// false, the host uses <see cref="Core.Services.NeverPlayIdServices"/>.
    /// </summary>
    internal bool PlayIdTracking { get; init; }

    /// <summary>
    /// Whether the host runs self-hosted, with a fixed installation id and its data protection keys in a new
    /// temporary directory.
    /// </summary>
    /// <remarks>
    /// Self-hosted startup fails without an installation id, and the default key directory, /etc/bitwarden, is not
    /// writable on CI.
    /// </remarks>
    internal bool SelfHosted { get; init; }

    /// <summary>
    /// The basic-auth accounts, in order. <see cref="SeederApiApplicationFactory.CreateAuthenticatedClient"/> uses
    /// the first.
    /// </summary>
    internal IReadOnlyList<(string Username, string Password)> Accounts { get; init; } = [];

    /// <summary>
    /// Whether the host sets the license certificate path and password to null.
    /// </summary>
    /// <remarks>
    /// The host loads a developer's user secrets, which can hold a license certificate and change how license
    /// signing behaves.
    /// </remarks>
    internal bool NullLicenseCertificate { get; init; }

    /// <summary>
    /// Whether the host replaces <see cref="Core.Billing.Services.IStripePaymentService"/> and
    /// <see cref="Core.Billing.Organizations.Services.IOrganizationBillingService"/> with substitutes.
    /// </summary>
    internal bool SubstituteStripeServices { get; init; } = true;

    /// <summary>
    /// The variant's own service registrations. They run after the factory's replacements, so they override them.
    /// </summary>
    internal Action<IServiceCollection>? ConfigureServices { get; init; }
}
