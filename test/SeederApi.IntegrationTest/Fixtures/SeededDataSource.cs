using System.Text.Json;
using Bit.Core;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Billing.Premium.Queries;
using Bit.Core.Repositories;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Pam.Enums;
using Bit.Seeder.Queries;
using Bit.SeederApi.Models.Request;
using Bit.Test.Common.Helpers;
using Bitwarden.Server.Sdk.Features;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Fixtures;

/// <summary>
/// Reads what the SeederApi host stored, through the host's database context, its services, or POST /query.
/// </summary>
/// <remarks>
/// The SeederApi has no endpoints for most of these rows, so the reads use the host's services directly. A host
/// outside the test process would need endpoints for them.
/// </remarks>
internal sealed class SeededDataSource(IServiceProvider services, Lazy<HttpClient> seedClient)
{
    /// <summary>
    /// Runs <paramref name="read"/> against the host's database context with change tracking off.
    /// </summary>
    /// <remarks>
    /// <c>SaveChanges</c> throws inside <paramref name="read"/>. <c>ExecuteUpdate</c>, <c>ExecuteDelete</c> and raw
    /// SQL bypass that guard, so a read must not call them.
    /// </remarks>
    internal async Task<T> ReadAsync<T>(Func<DatabaseContext, Task<T>> read)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        db.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        db.SavingChanges += (_, _) => throw new InvalidOperationException(
            "ReadAsync is read-only. Add a write as an intent method on SeederApiApplicationFactory.");
        return await read(db);
    }

    /// <summary>
    /// Reads the organization's invite link through <see cref="IOrganizationInviteLinkRepository"/>, as the server
    /// does when the link is opened, so <c>Code</c> comes back unprotected.
    /// </summary>
    internal Task<Core.AdminConsole.Entities.OrganizationInviteLink?> GetOrganizationInviteLinkAsync(
        Guid organizationId) =>
        WithServicesAsync(services => services
            .GetRequiredService<IOrganizationInviteLinkRepository>()
            .GetByOrganizationIdAsync(organizationId));

    /// <summary>
    /// Whether <see cref="HasPremiumAccessQuery"/> grants the user premium access now, with the reverse Premium trial
    /// feature flag on or off.
    /// </summary>
    internal Task<bool> HasPremiumAccessAsync(Guid userId, bool reverseTrialFlagEnabled) =>
        WithServicesAsync(services =>
        {
            var featureService = Substitute.For<IFeatureService>();
            featureService.IsEnabled(FeatureFlagKeys.PM35254_ReversePremiumTrial).Returns(reverseTrialFlagEnabled);
            var query = new HasPremiumAccessQuery(
                services.GetRequiredService<IUserRepository>(), featureService, TimeProvider.System);
            return query.HasPremiumAccessAsync(userId);
        });

    /// <summary>
    /// The status the server derives now for the access request and the lease it produced, if any.
    /// </summary>
    internal Task<(AccessRequestStatus Status, AccessLeaseStatus? LeaseStatus)> GetAccessRequestStatusAsync(
        Guid accessRequestId) =>
        ReadAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var request = await db.AccessRequests.SingleAsync(r => r.Id == accessRequestId);
            var lease = await db.AccessLeases.SingleOrDefaultAsync(l => l.AccessRequestId == accessRequestId);
            var status = AccessStatusDerivation.ComputeStatus(request.Action, lease is not null,
                request.ExtensionOfLeaseId is not null, request.NotAfter, now);
            AccessLeaseStatus? leaseStatus = lease is null
                ? null
                : AccessStatusDerivation.ComputeLeaseStatus(lease.Action, lease.NotAfter, now);
            return (status, leaseStatus);
        });

    internal Task<PamRotationJobStateQuery.Response> GetPamRotationJobStateAsync(Guid jobId) =>
        PostQueryAsync<PamRotationJobStateQuery.Response>(nameof(PamRotationJobStateQuery),
            new PamRotationJobStateQuery.Request { JobId = jobId });

    internal Task<PamAccessConnectorStateQuery.Response> GetPamAccessConnectorStateAsync(Guid accessConnectorId) =>
        PostQueryAsync<PamAccessConnectorStateQuery.Response>(nameof(PamAccessConnectorStateQuery),
            new PamAccessConnectorStateQuery.Request { AccessConnectorId = accessConnectorId });

    internal Task<OrganizationCipherQuery.Response> GetOrganizationCipherStateAsync(Guid cipherId) =>
        PostQueryAsync<OrganizationCipherQuery.Response>(nameof(OrganizationCipherQuery),
            new OrganizationCipherQuery.Request { CipherId = cipherId });

    private async Task<T> WithServicesAsync<T>(Func<IServiceProvider, Task<T>> read)
    {
        using var scope = services.CreateScope();
        return await read(scope.ServiceProvider);
    }

    private async Task<TResponse> PostQueryAsync<TResponse>(string template, object arguments)
    {
        var response = await seedClient.Value.PostAsJsonAsync("/query", new QueryRequestModel
        {
            Template = template,
            Arguments = JsonSerializer.SerializeToElement(arguments, arguments.GetType())
        });
        await Assert.SuccessResponseAsync(response);

        var result = await response.Content.ReadFromJsonAsync<TResponse>();
        Assert.NotNull(result);
        return result;
    }
}
