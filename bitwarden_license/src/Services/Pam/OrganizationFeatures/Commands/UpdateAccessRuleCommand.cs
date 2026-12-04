using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.OrganizationFeatures.Commands.Interfaces;
using Bit.Services.Pam.Services;

namespace Bit.Services.Pam.OrganizationFeatures.Commands;

public class UpdateAccessRuleCommand : IUpdateAccessRuleCommand
{
    private readonly IAccessRuleRepository _repository;
    private readonly ICollectionRepository _collectionRepository;
    private readonly IAccessRuleWriteValidator _validator;
    private readonly TimeProvider _timeProvider;
    private readonly IAccessAuditEventEmitter _accessAuditEventEmitter;
    private readonly IRuleMemberSyncNotifier _ruleMemberSyncNotifier;

    public UpdateAccessRuleCommand(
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

    public async Task<AccessRuleDetails> UpdateAsync(Guid organizationId, Guid id, AccessRule update,
        IEnumerable<Guid> collectionIds)
    {
        var existing = await _repository.GetDetailsByIdAsync(id);
        if (existing is null || existing.OrganizationId != organizationId)
        {
            throw new NotFoundException();
        }

        var desiredCollectionIds = await _validator.ValidateAsync(organizationId, update, collectionIds, id);

        var now = _timeProvider.GetUtcNow().UtcDateTime;

        // Not the fetched AccessRuleDetails: ReplaceAsync would pass its extra CollectionIds to AccessRule_Update.
        var toPersist = new AccessRule
        {
            Id = existing.Id,
            OrganizationId = existing.OrganizationId,
            Name = update.Name,
            Description = update.Description,
            Conditions = update.Conditions,
            SingleActiveLease = update.SingleActiveLease,
            DefaultLeaseDurationSeconds = update.DefaultLeaseDurationSeconds,
            MaxLeaseDurationSeconds = update.MaxLeaseDurationSeconds,
            Enabled = update.Enabled,
            AllowsExtensions = update.AllowsExtensions,
            MaxExtensionDurationSeconds = update.MaxExtensionDurationSeconds,
            CreationDate = existing.CreationDate,
            RevisionDate = now,
            LastEditedBy = update.LastEditedBy,
        };

        // RuleName is the name after the edit. The outcome is emitted once the collection links are written.
        var audit = new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.RuleUpdated,
            OccurredDate = now,
            OrganizationId = organizationId,
            ActorId = update.LastEditedBy,
            AccessRuleId = id,
            RuleName = update.Name,
        };
        await _accessAuditEventEmitter.EmitAsync(audit with { Phase = AccessAuditEventPhase.Attempt });

        await _repository.ReplaceAsync(toPersist);

        var toClear = existing.CollectionIds.Except(desiredCollectionIds).ToList();
        await _collectionRepository.SetAccessRuleAssociationsAsync(organizationId, id, desiredCollectionIds, toClear);

        await _accessAuditEventEmitter.EmitAsync(audit with { Phase = AccessAuditEventPhase.Outcome });

        var gatingChanged = GetCollectionsWhoseGatingChanged(existing, update.Enabled, desiredCollectionIds);
        if (gatingChanged.Count > 0)
        {
            await _ruleMemberSyncNotifier.NotifyCollectionMembersAsync(organizationId, gatingChanged);
        }

        return AccessRuleDetails.From(toPersist, desiredCollectionIds);
    }

    /// <summary>
    /// The collections whose "governed by an enabled rule" state this update flips, which is what their members'
    /// clients show as gated. A collection added to the rule flips when the rule is now enabled, one removed flips
    /// when it was enabled, and one that stays flips when the rule is switched on or off. A collection added may
    /// already have been governed by another enabled rule, so this can name a few more than actually flip.
    /// </summary>
    private static List<Guid> GetCollectionsWhoseGatingChanged(
        AccessRuleDetails existing, bool enabledNow, IReadOnlyCollection<Guid> desiredCollectionIds)
    {
        var enabledBefore = existing.Enabled;
        var before = existing.CollectionIds.ToHashSet();
        var after = desiredCollectionIds.ToHashSet();

        var changed = new HashSet<Guid>();
        if (enabledNow)
        {
            changed.UnionWith(after.Except(before));
        }

        if (enabledBefore)
        {
            changed.UnionWith(before.Except(after));
        }

        if (enabledBefore != enabledNow)
        {
            changed.UnionWith(before.Intersect(after));
        }

        return changed.ToList();
    }
}
