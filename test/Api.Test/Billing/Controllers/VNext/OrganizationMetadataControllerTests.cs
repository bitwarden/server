using Bit.Api.Billing.Controllers.VNext;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Billing.Organizations.Queries;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.AspNetCore.Http.HttpResults;
using NSubstitute;
using Xunit;

namespace Bit.Api.Test.Billing.Controllers.VNext;

public class OrganizationMetadataControllerTests
{
    private readonly IGetOrganizationMetadataQuery _getOrganizationMetadataQuery;
    private readonly OrganizationMetadataController _sut;

    public OrganizationMetadataControllerTests()
    {
        _getOrganizationMetadataQuery = Substitute.For<IGetOrganizationMetadataQuery>();
        _sut = new OrganizationMetadataController(_getOrganizationMetadataQuery);
    }

    [Theory, BitAutoData]
    public async Task GetMetadataAsync_MetadataFound_ReturnsOk(Organization organization)
    {
        var metadata = new OrganizationMetadata(false, 3, false);
        _getOrganizationMetadataQuery.Run(organization).Returns(metadata);

        var result = await _sut.GetMetadataAsync(organization);

        var okResult = Assert.IsType<Ok<OrganizationMetadata>>(result);
        Assert.Equal(metadata, okResult.Value);
    }

    [Theory, BitAutoData]
    public async Task GetMetadataAsync_MetadataNull_ReturnsNotFound(Organization organization)
    {
        _getOrganizationMetadataQuery.Run(organization).Returns((OrganizationMetadata?)null);

        var result = await _sut.GetMetadataAsync(organization);

        Assert.IsType<NotFound>(result);
    }
}
