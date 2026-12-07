namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

/// <summary>
/// The default SeederApi host with no basic-auth accounts.
/// </summary>
public class NoAccountSeederApiApplicationFactory : SeederApiApplicationFactory
{
    /// <summary>
    /// Builds the host and creates its database schema.
    /// </summary>
    public NoAccountSeederApiApplicationFactory()
        : base(DefaultOptions with { Accounts = [] })
    {
    }
}
