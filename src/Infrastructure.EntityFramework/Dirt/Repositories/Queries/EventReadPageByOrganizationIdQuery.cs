using Bit.Infrastructure.EntityFramework.Models;

namespace Bit.Infrastructure.EntityFramework.Repositories.Queries;

public class EventReadPageByOrganizationIdQuery : IQuery<Event>
{
    private readonly Guid _organizationId;
    private readonly DateTime _startDate;
    private readonly DateTime _endDate;
    private readonly DateTime? _beforeDate;

    public EventReadPageByOrganizationIdQuery(Guid organizationId, DateTime startDate,
            DateTime endDate, DateTime? beforeDate)
    {
        _organizationId = organizationId;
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
                e.OrganizationId == _organizationId
                select e;
        return q;
    }
}
