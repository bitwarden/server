namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

/// <summary>
/// A SeederApi host that records the entities each play creates, so DELETE /seed/{playId} removes them. It has
/// one basic-auth account.
/// </summary>
public class InPlaySeederApiApplicationFactory : SeederApiApplicationFactory
{
    /// <summary>
    /// Builds the host and creates its database schema.
    /// </summary>
    public InPlaySeederApiApplicationFactory()
        : base(InPlayOptions)
    {
    }
}
