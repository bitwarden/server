using Bit.Core.Exceptions;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.OrganizationFeatures.Commands.Interfaces;
using Bit.Services.Pam.Services;

namespace Bit.Services.Pam.OrganizationFeatures.Commands;

public class DeleteAccessRuleCommand : IDeleteAccessRuleCommand
{
    private readonly IAccessRuleRepository _repository;
    private readonly TimeProvider _timeProvider;
    private readonly IAccessAuditEventEmitter _accessAuditEventEmitter;
    private readonly IRuleMemberSyncNotifier _ruleMemberSyncNotifier;

    public DeleteAccessRuleCommand(
        IAccessRuleRepository repository,
        TimeProvider timeProvider,
        IAccessAuditEventEmitter accessAuditEventEmitter,
        IRuleMemberSyncNotifier ruleMemberSyncNotifier)
    {
        _repository = repository;
        _timeProvider = timeProvider;
        _accessAuditEventEmitter = accessAuditEventEmitter;
        _ruleMemberSyncNotifier = ruleMemberSyncNotifier;
    }

    public async Task DeleteAsync(Guid organizationId, Guid id, Guid userId)
    {
        // The details carry the collections the rule gated, which the hard delete detaches.
        var existing = await _repository.GetDetailsByIdAsync(id);
        if (existing is null || existing.OrganizationId != organizationId)
        {
            throw new NotFoundException();
        }

        // Captures the rule name before the hard delete removes it.
        var audit = new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.RuleDeleted,
            OccurredDate = _timeProvider.GetUtcNow().UtcDateTime,
            OrganizationId = existing.OrganizationId,
            ActorId = userId,
            AccessRuleId = existing.Id,
            RuleName = existing.Name,
        };
        await _accessAuditEventEmitter.EmitAsync(audit with { Phase = AccessAuditEventPhase.Attempt });

        // The rule's collections become ungoverned.
        await _repository.DeleteAsync(existing);

        await _accessAuditEventEmitter.EmitAsync(audit with { Phase = AccessAuditEventPhase.Outcome });

        // Only an enabled rule gated its collections, so only then do their members' clients need to resync.
        if (existing.Enabled)
        {
            await _ruleMemberSyncNotifier.NotifyCollectionMembersAsync(
                organizationId, existing.CollectionIds.ToList());
        }
    }
}
