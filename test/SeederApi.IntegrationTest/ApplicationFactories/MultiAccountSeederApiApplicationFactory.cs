namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

/// <summary>
/// The default SeederApi host with five basic-auth accounts, including a blank password, a blank username and a
/// duplicate username.
/// </summary>
public class MultiAccountSeederApiApplicationFactory : SeederApiApplicationFactory
{
    internal const string User1 = "user1";
    internal const string Pass1 = "pass1";
    internal const string User2 = "user2";
    internal const string Pass2 = "pass2";
    internal const string BlankPwUser = "blank-pw-user";
    internal const string OrphanPassword = "orphan-password";
    internal const string DupePass = "different-pass";

    /// <summary>
    /// Builds the host and creates its database schema.
    /// </summary>
    public MultiAccountSeederApiApplicationFactory()
        : base(DefaultOptions with
        {
            Accounts =
            [
                (User1, Pass1),
                (User2, Pass2),
                (BlankPwUser, ""),
                ("", OrphanPassword),
                (User1, DupePass)
            ]
        })
    {
    }
}
