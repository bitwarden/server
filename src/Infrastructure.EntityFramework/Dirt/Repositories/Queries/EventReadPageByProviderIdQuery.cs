using Bit.Infrastructure.EntityFramework.Models;

namespace Bit.Infrastructure.EntityFramework.Repositories.Queries;

public class EventReadPageByProviderIdQuery : IQuery<Event>
{
    private readonly Guid _providerId;
    private readonly DateTime _startDate;
    private readonly DateTime _endDate;
    private readonly DateTime? _beforeDate;

    public EventReadPageByProviderIdQuery(Guid providerId, DateTime startDate,
            DateTime endDate, DateTime? beforeDate)
    {
        _providerId = providerId;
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
                e.ProviderId == _providerId && e.OrganizationId == null
                select e;
        return q;
    }
}
