using Bit.Pam.Repositories;
using Bit.Services.Pam.Governance.Logic;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries.Interfaces;
using Bit.Services.Pam.Governance.Services;

namespace Bit.Services.Pam.Governance.Queries;

/// <inheritdoc cref="IListGovernanceCoverageQuery"/>
public class ListGovernanceCoverageQuery : IListGovernanceCoverageQuery
{
    private readonly IGovernanceInventoryLoader _inventoryLoader;
    private readonly IGovernanceSensitivityReader _sensitivityReader;
    private readonly IPamRotationConfigRepository _rotationConfigRepository;
    private readonly TimeProvider _timeProvider;

    public ListGovernanceCoverageQuery(
        IGovernanceInventoryLoader inventoryLoader,
        IGovernanceSensitivityReader sensitivityReader,
        IPamRotationConfigRepository rotationConfigRepository,
        TimeProvider timeProvider)
    {
        _inventoryLoader = inventoryLoader;
        _sensitivityReader = sensitivityReader;
        _rotationConfigRepository = rotationConfigRepository;
        _timeProvider = timeProvider;
    }

    public async Task<GovernanceCoveragePage> ListAsync(
        Guid organizationId, DateTime? start, DateTime? end, bool ungovernedOnly, int offset, int pageSize)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var (windowStart, windowEnd) = GovernanceWindow.Resolve(start, end, now);

        var inventoryTask = _inventoryLoader.LoadAsync(organizationId);
        var configsTask = _rotationConfigRepository.GetManyDetailsByOrganizationIdAsync(organizationId);
        await Task.WhenAll(inventoryTask, configsTask);

        var sensitive = await _sensitivityReader.ReadAsync(
            organizationId, windowStart, windowEnd, configsTask.Result);
        var coverage = GovernanceCoverageCalculator.Calculate(inventoryTask.Result, sensitive.CipherIds);

        IReadOnlyList<CollectionCoverage> rows = ungovernedOnly
            ? coverage.Collections.Where(c => !c.Governed).ToList()
            : coverage.Collections;

        return new GovernanceCoveragePage(
            GovernancePage<CollectionCoverage>.Slice(rows, offset, pageSize),
            sensitive.CredentialAccessIncluded);
    }
}
