#nullable enable

namespace Bit.Core.Repositories;

public interface IBaseRepository
{
    /// <summary>
    /// Runs the actions in order in one transaction, and commits when all of them succeed. The actions can come from
    /// any repository.
    /// </summary>
    Task ExecuteInTransactionAsync(IEnumerable<DatabaseTransactionAction> actions);
}
