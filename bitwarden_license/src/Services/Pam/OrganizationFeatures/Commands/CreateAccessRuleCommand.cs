using Bit.Core.Repositories;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.OrganizationFeatures.Commands.Interfaces;
using Bit.Services.Pam.Services;

namespace Bit.Services.Pam.OrganizationFeatures.Commands;

public class CreateAccessRuleCommand : ICreateAccessRuleCommand
{
    private readonly IAccessRuleRepository _repository;
    private readonly ICollectionRepository _collectionRepository;
    private readonly IAccessRuleWriteValidator _validator;
    private readonly TimeProvider _timeProvider;
    private readonly IAccessAuditEventEmitter _accessAuditEventEmitter;
    private readonly IRuleMemberSyncNotifier _ruleMemberSyncNotifier;

    public CreateAccessRuleCommand(
        IAccessRuleRepository repository,
        ICollectionRepository collectionRepository,
        IAccessRuleWriteValidator validator,
        TimeProvider timeProvider,
        IAccessAuditEventEmitter accessAuditEventEmitter,
        IRuleMemberSyncNotifier ruleMemberSyncNotifier)
    {
        _repository = repository;
        _collectionRepository = collectionRepository;
        _validator = validator;
        _timeProvider = timeProvider;
        _accessAuditEventEmitter = accessAuditEventEmitter;
        _ruleMemberSyncNotifier = ruleMemberSyncNotifier;
    }

    public async Task<AccessRuleDetails> CreateAsync(AccessRule rule, IEnumerable<Guid> collectionIds)
    {
        var desiredCollectionIds = await _validator.ValidateAsync(rule.OrganizationId, rule, collectionIds);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        rule.CreationDate = now;
        rule.RevisionDate = now;

        // Only the outcome carries the rule id, emitted once the collection links are written.
        var audit = new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.RuleCreated,
            OccurredDate = now,
            OrganizationId = rule.OrganizationId,
            ActorId = rule.LastEditedBy,
            RuleName = rule.Name,
        };
        await _accessAuditEventEmitter.EmitAsync(audit with { Phase = AccessAuditEventPhase.Attempt });

        var created = await _repository.CreateAsync(rule);

        await _collectionRepository.SetAccessRuleAssociationsAsync(
            created.OrganizationId, created.Id, desiredCollectionIds, []);

        await _accessAuditEventEmitter.EmitAsync(
            audit with { Phase = AccessAuditEventPhase.Outcome, AccessRuleId = created.Id });

        // An enabled rule starts gating its collections, so their members' clients must resync to hide the items.
        if (created.Enabled)
        {
            await _ruleMemberSyncNotifier.NotifyCollectionMembersAsync(
                created.OrganizationId, desiredCollectionIds);
        }

        return AccessRuleDetails.From(created, desiredCollectionIds);
    }
}
