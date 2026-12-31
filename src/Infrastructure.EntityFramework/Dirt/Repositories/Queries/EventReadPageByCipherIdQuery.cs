using Bit.Core.Vault.Entities;
using Event = Bit.Infrastructure.EntityFramework.Models.Event;

namespace Bit.Infrastructure.EntityFramework.Repositories.Queries;

public class EventReadPageByCipherIdQuery : IQuery<Event>
{
    private readonly Cipher _cipher;
    private readonly DateTime _startDate;
    private readonly DateTime _endDate;
    private readonly DateTime? _beforeDate;

    public EventReadPageByCipherIdQuery(Cipher cipher, DateTime startDate, DateTime endDate, DateTime? beforeDate)
    {
        _cipher = cipher;
        _startDate = startDate;
        _endDate = endDate;
        _beforeDate = beforeDate;
    }

    public IQueryable<Event> Run(DatabaseContext dbContext)
    {
        var q = from e in dbContext.Events
                where e.Date >= _startDate &&
                (_beforeDate == null || e.Date < _beforeDate.Value) &&
                // An organization item's events are scoped by the organization alone. Some of them carry a
                // UserId (for example, PAM events record the requester), and they still belong to the item.
                ((_cipher.OrganizationId.HasValue && _cipher.OrganizationId == e.OrganizationId) ||
                (!_cipher.OrganizationId.HasValue && !e.OrganizationId.HasValue &&
                    ((!_cipher.UserId.HasValue && !e.UserId.HasValue) ||
                        (_cipher.UserId.HasValue && _cipher.UserId == e.UserId)))) &&
                _cipher.Id == e.CipherId
                select e;
        return q;
    }
}
