using System.Reflection;
using AutoFixture;
using Bit.Api.Dirt.Controllers;
using Bit.Api.Dirt.Models;
using Bit.Core;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.Context;
using Bit.Core.Dirt.Reports.Models.Data;
using Bit.Core.Dirt.Reports.ReportFeatures.Interfaces;
using Bit.Core.Dirt.Reports.ReportFeatures.OrganizationReportMembers.Interfaces;
using Bit.Core.Dirt.Reports.ReportFeatures.Requests;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data.Organizations;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bitwarden.Server.Sdk.Features;
using NSubstitute;
using Xunit;

namespace Bit.Api.Test.Dirt;


[ControllerCustomize(typeof(ReportsController))]
[SutProviderCustomize]
public class ReportsControllerTests
{
    // GetMemberCipherDetails

    [Theory, BitAutoData]
    public async Task GetMemberCipherDetails_withAccess_success(
        SutProvider<ReportsController> sutProvider,
        Guid orgId)
    {
        // Arrange
        SetupAuthorization(sutProvider);

        var details = new List<RiskInsightsReportDetail>
        {
            new()
            {
                UserGuid = Guid.NewGuid(),
                UserName = "Test User",
                Email = "user@example.com",
                UsesKeyConnector = false,
                CipherIds = ["cipher-1", "cipher-2"]
            }
        };
        sutProvider.GetDependency<IRiskInsightsReportQuery>()
            .GetRiskInsightsReportDetails(Arg.Is<RiskInsightsReportRequest>(_ => _.OrganizationId == orgId))
            .Returns(details);

        // Act
        var result = (await sutProvider.Sut.GetMemberCipherDetails(orgId)).ToList();

        // Assert
        var response = Assert.Single(result);
        Assert.Equal("user@example.com", response.Email);
        Assert.Equal(["cipher-1", "cipher-2"], response.CipherIds);
    }

    [Theory, BitAutoData]
    public async Task GetMemberCipherDetails_withoutAccess_throwsNotFound(
        SutProvider<ReportsController> sutProvider,
        Guid orgId)
    {
        // Arrange
        sutProvider.GetDependency<ICurrentContext>().AccessReports(Arg.Any<Guid>()).Returns(false);

        // Act & Assert
        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.GetMemberCipherDetails(orgId));

        await sutProvider.GetDependency<IRiskInsightsReportQuery>()
            .DidNotReceive()
            .GetRiskInsightsReportDetails(Arg.Any<RiskInsightsReportRequest>());
    }

    [Theory, BitAutoData]
    public async Task GetMemberCipherDetails_withoutUseRiskInsights_throwsBadRequest(
        SutProvider<ReportsController> sutProvider,
        Guid orgId)
    {
        // Arrange
        SetupAuthorization(sutProvider, useRiskInsights: false);

        // Act & Assert
        await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.GetMemberCipherDetails(orgId));

        await sutProvider.GetDependency<IRiskInsightsReportQuery>()
            .DidNotReceive()
            .GetRiskInsightsReportDetails(Arg.Any<RiskInsightsReportRequest>());
    }

    [Theory, BitAutoData]
    public async Task GetMemberCipherDetails_withoutOrganizationAbility_throwsBadRequest(
        SutProvider<ReportsController> sutProvider,
        Guid orgId)
    {
        // Arrange
        SetupMissingOrganizationAbility(sutProvider);

        // Act & Assert
        await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.GetMemberCipherDetails(orgId));

        await sutProvider.GetDependency<IRiskInsightsReportQuery>()
            .DidNotReceive()
            .GetRiskInsightsReportDetails(Arg.Any<RiskInsightsReportRequest>());
    }

    // GetPasswordHealthReportApplications

    [Theory, BitAutoData]
    public async Task GetPasswordHealthReportApplicationAsync_Success(SutProvider<ReportsController> sutProvider)
    {
        // Arrange
        SetupAuthorization(sutProvider);

        // Act
        var orgId = Guid.NewGuid();
        var result = await sutProvider.Sut.GetPasswordHealthReportApplications(orgId);

        // Assert
        _ = sutProvider.GetDependency<IGetPasswordHealthReportApplicationQuery>()
            .Received(1)
            .GetPasswordHealthReportApplicationAsync(Arg.Is<Guid>(_ => _ == orgId));
    }

    [Theory, BitAutoData]
    public async Task GetPasswordHealthReportApplicationAsync_withoutAccess(SutProvider<ReportsController> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<ICurrentContext>().AccessReports(Arg.Any<Guid>()).Returns(false);

        // Act & Assert
        var orgId = Guid.NewGuid();
        await Assert.ThrowsAsync<NotFoundException>(async () => await sutProvider.Sut.GetPasswordHealthReportApplications(orgId));

        // Assert
        await sutProvider.GetDependency<IGetPasswordHealthReportApplicationQuery>()
            .DidNotReceive()
            .GetPasswordHealthReportApplicationAsync(Arg.Any<Guid>());
    }

    [Theory, BitAutoData]
    public async Task GetPasswordHealthReportApplicationAsync_withoutUseRiskInsights_throwsBadRequest(
        SutProvider<ReportsController> sutProvider,
        Guid orgId)
    {
        // Arrange
        SetupAuthorization(sutProvider, useRiskInsights: false);

        // Act & Assert
        await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.GetPasswordHealthReportApplications(orgId));

        await sutProvider.GetDependency<IGetPasswordHealthReportApplicationQuery>()
            .DidNotReceive()
            .GetPasswordHealthReportApplicationAsync(Arg.Any<Guid>());
    }

    [Theory, BitAutoData]
    public async Task GetPasswordHealthReportApplicationAsync_withoutOrganizationAbility_throwsBadRequest(
        SutProvider<ReportsController> sutProvider,
        Guid orgId)
    {
        // Arrange
        SetupMissingOrganizationAbility(sutProvider);

        // Act & Assert
        await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.GetPasswordHealthReportApplications(orgId));

        await sutProvider.GetDependency<IGetPasswordHealthReportApplicationQuery>()
            .DidNotReceive()
            .GetPasswordHealthReportApplicationAsync(Arg.Any<Guid>());
    }


    // AddPasswordHealthReportApplications 

    [Theory, BitAutoData]
    public async Task AddPasswordHealthReportApplicationAsync_multiple_withAccess_success(
        SutProvider<ReportsController> sutProvider)
    {
        // Arrange
        SetupAuthorization(sutProvider);

        // Act
        var fixture = new Fixture();
        var request = fixture.CreateMany<PasswordHealthReportApplicationModel>(2);
        await sutProvider.Sut.AddPasswordHealthReportApplications(request);

        // Assert
        _ = sutProvider.GetDependency<IAddPasswordHealthReportApplicationCommand>()
            .Received(1)
            .AddPasswordHealthReportApplicationAsync(Arg.Any<IEnumerable<AddPasswordHealthReportApplicationRequest>>());
    }

    [Theory, BitAutoData]
    public async Task AddPasswordHealthReportApplicationAsync_multiple_withoutAccess_throwsNotFound(
        SutProvider<ReportsController> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<ICurrentContext>().AccessReports(Arg.Any<Guid>()).Returns(false);

        // Act & Assert
        var fixture = new Fixture();
        var request = fixture.CreateMany<PasswordHealthReportApplicationModel>(2);
        await Assert.ThrowsAsync<NotFoundException>(() =>
            sutProvider.Sut.AddPasswordHealthReportApplications(request));

        await sutProvider.GetDependency<IAddPasswordHealthReportApplicationCommand>()
            .DidNotReceive()
            .AddPasswordHealthReportApplicationAsync(Arg.Any<IEnumerable<AddPasswordHealthReportApplicationRequest>>());
    }

    [Theory, BitAutoData]
    public async Task AddPasswordHealthReportApplicationAsync_multiple_withoutUseRiskInsights_throwsBadRequest(
        SutProvider<ReportsController> sutProvider)
    {
        // Arrange
        SetupAuthorization(sutProvider, useRiskInsights: false);

        // Act & Assert
        var fixture = new Fixture();
        var request = fixture.CreateMany<PasswordHealthReportApplicationModel>(2);
        await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.AddPasswordHealthReportApplications(request));

        await sutProvider.GetDependency<IAddPasswordHealthReportApplicationCommand>()
            .DidNotReceive()
            .AddPasswordHealthReportApplicationAsync(Arg.Any<IEnumerable<AddPasswordHealthReportApplicationRequest>>());
    }

    [Theory, BitAutoData]
    public async Task AddPasswordHealthReportApplicationAsync_multiple_oneOrgWithoutUseRiskInsights_throwsBadRequest(
        SutProvider<ReportsController> sutProvider)
    {
        // Arrange: every org in the batch is authorized except the second one, which lacks the ability
        SetupAuthorization(sutProvider);

        var fixture = new Fixture();
        var request = fixture.CreateMany<PasswordHealthReportApplicationModel>(2).ToList();

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(request[1].OrganizationId)
            .Returns(new OrganizationAbility { UseRiskInsights = false });

        // Act & Assert
        await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.AddPasswordHealthReportApplications(request));

        await sutProvider.GetDependency<IAddPasswordHealthReportApplicationCommand>()
            .DidNotReceive()
            .AddPasswordHealthReportApplicationAsync(Arg.Any<IEnumerable<AddPasswordHealthReportApplicationRequest>>());
    }

    // DropPasswordHealthReportApplication

    [Theory, BitAutoData]
    public async Task DropPasswordHealthReportApplicationAsync_withoutAccess(SutProvider<ReportsController> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<ICurrentContext>().AccessReports(Arg.Any<Guid>()).Returns(false);

        // Act
        var fixture = new Fixture();
        var request = fixture.Create<DropPasswordHealthReportApplicationRequest>();
        await Assert.ThrowsAsync<NotFoundException>(async () =>
                await sutProvider.Sut.DropPasswordHealthReportApplication(request));

        // Assert
        await sutProvider.GetDependency<IDropPasswordHealthReportApplicationCommand>()
            .DidNotReceive()
            .DropPasswordHealthReportApplicationAsync(Arg.Any<DropPasswordHealthReportApplicationRequest>());
    }

    [Theory, BitAutoData]
    public async Task DropPasswordHealthReportApplicationAsync_withoutUseRiskInsights_throwsBadRequest(
        SutProvider<ReportsController> sutProvider,
        DropPasswordHealthReportApplicationRequest request)
    {
        // Arrange
        SetupAuthorization(sutProvider, useRiskInsights: false);

        // Act & Assert
        await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.DropPasswordHealthReportApplication(request));

        await sutProvider.GetDependency<IDropPasswordHealthReportApplicationCommand>()
            .DidNotReceive()
            .DropPasswordHealthReportApplicationAsync(Arg.Any<DropPasswordHealthReportApplicationRequest>());
    }

    [Theory, BitAutoData]
    public async Task DropPasswordHealthReportApplicationAsync_withoutOrganizationAbility_throwsBadRequest(
        SutProvider<ReportsController> sutProvider,
        DropPasswordHealthReportApplicationRequest request)
    {
        // Arrange
        SetupMissingOrganizationAbility(sutProvider);

        // Act & Assert
        await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.DropPasswordHealthReportApplication(request));

        await sutProvider.GetDependency<IDropPasswordHealthReportApplicationCommand>()
            .DidNotReceive()
            .DropPasswordHealthReportApplicationAsync(Arg.Any<DropPasswordHealthReportApplicationRequest>());
    }

    [Theory, BitAutoData]
    public async Task DropPasswordHealthReportApplicationAsync_withAccess_success(SutProvider<ReportsController> sutProvider)
    {
        // Arrange
        SetupAuthorization(sutProvider);

        // Act
        var fixture = new Fixture();
        var request = fixture.Create<DropPasswordHealthReportApplicationRequest>();
        await sutProvider.Sut.DropPasswordHealthReportApplication(request);

        // Assert
        _ = sutProvider.GetDependency<IDropPasswordHealthReportApplicationCommand>()
            .Received(1)
            .DropPasswordHealthReportApplicationAsync(Arg.Is<DropPasswordHealthReportApplicationRequest>(_ =>
                _.OrganizationId == request.OrganizationId &&
                _.PasswordHealthReportApplicationIds == request.PasswordHealthReportApplicationIds));
    }

    // GetPasskeyDirectory - not organization scoped, so it is not gated on UseRiskInsights

    [Theory, BitAutoData]
    public async Task GetPasskeyDirectory_ReturnsExpectedEntries(SutProvider<ReportsController> sutProvider)
    {
        // Arrange
        var entries = new List<PasskeyDirectoryEntry>
        {
            new() { DomainName = "example.com", Passwordless = true, Mfa = false, Instructions = "https://example.com/help" },
            new() { DomainName = "test.com", Passwordless = false, Mfa = true, Instructions = "" }
        };
        sutProvider.GetDependency<IGetPasskeyDirectoryQuery>()
            .GetPasskeyDirectoryAsync()
            .Returns(entries);

        // Act
        var result = (await sutProvider.Sut.GetPasskeyDirectoryAsync()).ToList();

        // Assert
        Assert.Equal(2, result.Count);
        Assert.Equal("example.com", result[0].DomainName);
        Assert.True(result[0].Passwordless);
        Assert.False(result[0].Mfa);
        Assert.Equal("https://example.com/help", result[0].Instructions);
        Assert.Equal("test.com", result[1].DomainName);
        Assert.False(result[1].Passwordless);
        Assert.True(result[1].Mfa);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void GetPasskeyDirectory_IsGatedOnPasskeyDirectoryReportOnly(
        bool baseFlagEnabled, bool organizationsFlagEnabled, bool expectedAllowed)
    {
        // Both the personal and organization reports call this endpoint, so it stays on the base flag.
        // The organization flag must not open or close it.
        var method = typeof(ReportsController).GetMethod(nameof(ReportsController.GetPasskeyDirectoryAsync));
        Assert.NotNull(method);
        var attribute = method.GetCustomAttributes<RequireFeatureAttribute>().SingleOrDefault();
        Assert.NotNull(attribute);

        var featureService = Substitute.For<IFeatureService>();
        featureService.IsEnabled(FeatureFlagKeys.PasskeyDirectoryReport, Arg.Any<bool>()).Returns(baseFlagEnabled);
        featureService.IsEnabled(FeatureFlagKeys.PasskeyDirectoryReportOrganizations, Arg.Any<bool>())
            .Returns(organizationsFlagEnabled);

        Assert.Equal(expectedAllowed, attribute.FeatureCheck(featureService));
    }

    private static void SetupAuthorization(
        SutProvider<ReportsController> sutProvider,
        bool useRiskInsights = true)
    {
        sutProvider.GetDependency<ICurrentContext>()
            .AccessReports(Arg.Any<Guid>())
            .Returns(true);

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(Arg.Any<Guid>())
            .Returns(new OrganizationAbility { UseRiskInsights = useRiskInsights });
    }

    private static void SetupMissingOrganizationAbility(SutProvider<ReportsController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentContext>()
            .AccessReports(Arg.Any<Guid>())
            .Returns(true);

        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(Arg.Any<Guid>())
            .Returns((OrganizationAbility?)null);
    }
}
