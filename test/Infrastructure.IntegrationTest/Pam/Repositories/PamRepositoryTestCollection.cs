using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Pam.Repositories;

/// <summary>
/// Runs the PAM repository test classes one at a time. These classes write the same tables in serializable
/// transactions, and some of them run sweeps that act on every due row. When the classes run in parallel, the
/// database aborts transactions that conflict, and a sweep from one class can act on rows that a test in another
/// class is still using.
/// </summary>
[CollectionDefinition(Name)]
public class PamRepositoryTestCollection
{
    public const string Name = "PAM repositories";
}
