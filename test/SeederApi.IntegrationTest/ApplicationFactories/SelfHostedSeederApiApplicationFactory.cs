namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

/// <summary>
/// A self-hosted SeederApi host that records plays, has no license certificate, and has one basic-auth account.
/// </summary>
public class SelfHostedSeederApiApplicationFactory : SeederApiApplicationFactory
{
    /// <summary>
    /// Builds the host and creates its database schema.
    /// </summary>
    public SelfHostedSeederApiApplicationFactory()
        : base(InPlayOptions with { SelfHosted = true, NullLicenseCertificate = true })
    {
    }
}
