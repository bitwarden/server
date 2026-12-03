namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

/// <summary>
/// The host settings that set one <see cref="SeederApiApplicationFactory"/> variant apart from another.
/// </summary>
internal sealed record SeederApiApplicationFactoryOptions
{
    /// <summary>
    /// Records the entities a play creates so that DELETE /seed/{playId} can remove them. When off, the host
    /// registers <see cref="Core.Services.NeverPlayIdServices"/>.
    /// </summary>
    internal bool PlayIdTracking { get; init; }

    internal bool SelfHosted { get; init; }

    /// <summary>
    /// The basic-auth accounts, in order. The first one signs <see cref="SeederApiApplicationFactory.CreateAuthenticatedClient"/>.
    /// </summary>
    internal IReadOnlyList<(string Username, string Password)> Accounts { get; init; } = [];

    /// <summary>
    /// Sets the license certificate path and password to null.
    /// </summary>
    internal bool NullLicenseCertificate { get; init; }

    internal bool SubstituteStripeServices { get; init; } = true;

    /// <summary>
    /// The variant's own service registrations. They run after the factory's own swaps, so they win.
    /// </summary>
    internal Action<IServiceCollection>? ConfigureServices { get; init; }
}
