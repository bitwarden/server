using Bit.Infrastructure.EntityFramework.Models;

namespace Bit.Infrastructure.EntityFramework.Repositories.Queries;

public class EventReadPageBySendIdQuery : IQuery<Event>
{
    private readonly Guid _organizationId;
    private readonly Guid _sendId;
    private readonly DateTime _startDate;
    private readonly DateTime _endDate;
    private readonly DateTime? _beforeDate;

    public EventReadPageBySendIdQuery(Guid organizationId, Guid sendId, DateTime startDate,
            DateTime endDate, DateTime? beforeDate)
    {
        _organizationId = organizationId;
        _sendId = sendId;
        _startDate = startDate;
        _endDate = endDate;
        _beforeDate = beforeDate;
    }

    public IQueryable<Event> Run(DatabaseContext dbContext)
    {
        var q = from e in dbContext.Events
                where e.Date >= _startDate &&
                (_beforeDate != null || e.Date <= _endDate) &&
                (_beforeDate == null || e.Date < _beforeDate.Value) &&
                e.OrganizationId == _organizationId &&
                e.SendId == _sendId
                select e;
        return q;
    }
}
