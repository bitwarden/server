using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Xunit;

namespace Bit.Core.Test.Dirt.Models.Data;

public class EventTableEntityTests
{
    private const string Details = """{"from":10,"to":20}""";

    [Fact]
    public void IndexEvent_WithDetails_KeepsDetailsOnEveryIndexedRow()
    {
        var message = new EventMessage
        {
            Type = EventType.ProviderOrganization_SeatsChanged,
            ProviderId = Guid.NewGuid(),
            ProviderOrganizationId = Guid.NewGuid(),
            ActingUserId = Guid.NewGuid(),
            Date = DateTime.UtcNow,
            Details = Details,
        };

        var entities = EventTableEntity.IndexEvent(message);

        Assert.True(entities.Count > 1);
        Assert.All(entities, entity => Assert.Equal(Details, entity.Details));
    }

    [Fact]
    public void ToAzureEvent_RoundTrip_PreservesDetails()
    {
        var entity = EventTableEntity.IndexEvent(new EventMessage
        {
            Type = EventType.ProviderOrganization_SeatsChanged,
            ProviderId = Guid.NewGuid(),
            Date = DateTime.UtcNow,
            Details = Details,
        })[0];

        var roundTripped = entity.ToAzureEvent().ToEventTableEntity();

        Assert.Equal(Details, roundTripped.Details);
    }
}
