using Bit.Core.Context;
using Bit.Core.Exceptions;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Engine;
using Bit.Services.Pam.Models;
using Bit.Services.Pam.OrganizationFeatures.Commands.Interfaces;
using Bit.Services.Pam.Services;
using Bit.Services.Pam.Utilities;

namespace Bit.Services.Pam.OrganizationFeatures.Commands;

public class ActivateAccessRequestCommand : IActivateAccessRequestCommand
{
    private readonly IAccessRequestRepository _accessRequestRepository;
    private readonly IAccessLeaseRepository _accessLeaseRepository;
    private readonly IApproverInboxNotifier _approverInboxNotifier;
    private readonly IRequesterNotifier _requesterNotifier;
    private readonly IGoverningRuleResolver _resolver;
    private readonly IAccessRuleEngine _ruleEngine;
    private readonly ICurrentContext _currentContext;
    private readonly IAccessAuditEventEmitter _accessAuditEventEmitter;

    public ActivateAccessRequestCommand(
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository,
        IApproverInboxNotifier approverInboxNotifier,
        IRequesterNotifier requesterNotifier,
        IGoverningRuleResolver resolver,
        IAccessRuleEngine ruleEngine,
        ICurrentContext currentContext,
        IAccessAuditEventEmitter accessAuditEventEmitter)
    {
        _accessRequestRepository = accessRequestRepository;
        _accessLeaseRepository = accessLeaseRepository;
        _approverInboxNotifier = approverInboxNotifier;
        _requesterNotifier = requesterNotifier;
        _resolver = resolver;
        _ruleEngine = ruleEngine;
        _currentContext = currentContext;
        _accessAuditEventEmitter = accessAuditEventEmitter;
    }

    public async Task<AccessLease> ActivateAsync(Guid userId, Guid requestId, DateTime now)
    {
        var request = await _accessRequestRepository.GetByIdAsync(requestId);

        // 404 for both missing and requests belonging to another user.
        if (request is null || request.RequesterId != userId)
        {
            throw new NotFoundException();
        }

        // An extension never activates; it applied itself at approval by extending the parent lease's end.
        if (request.ExtensionOfLeaseId is not null)
        {
            throw new BadRequestException("This request extended an existing lease and cannot start a new one.");
        }

        // Idempotent while the produced lease is live; a revoked or lapsed lease is final.
        var existing = await _accessLeaseRepository.GetByAccessRequestIdAsync(request.Id);
        if (existing is not null)
        {
            if (existing.IsLive(now))
            {
                return existing;
            }
            throw new ConflictException("This request's access has already been used and is no longer active.");
        }

        // After the idempotency guard: a live lease survives de-licensing, but minting a new one needs a license.
        _currentContext.RequireLicense(request.OrganizationId);

        if (request.Action != AccessRequestAction.Approved)
        {
            throw new ConflictException(request.Action == AccessRequestAction.None
                ? "This request has not been approved yet."
                : "This request can no longer be activated.");
        }

        var lease = new AccessLease
        {
            AccessRequestId = request.Id,
            OrganizationId = request.OrganizationId,
            CollectionId = request.CollectionId,
            CipherId = request.CipherId,
            RequesterId = request.RequesterId,
            // Starts now, not backdated to the approved window's start.
            NotBefore = now,
            NotAfter = request.NotAfter,
            CreationDate = now,
        };
        lease.SetNewId();

        // Attempt before the mint, outcome after. A race lost to another activation leaves the attempt without one.
        var audit = new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.LeaseActivated,
            OccurredDate = now,
            OrganizationId = request.OrganizationId,
            ActorId = userId,
            RequesterId = request.RequesterId,
            CollectionId = request.CollectionId,
            CipherId = request.CipherId,
            AccessRequestId = request.Id,
            AccessLeaseId = lease.Id,
            LeaseNotBefore = lease.NotBefore,
            LeaseNotAfter = lease.NotAfter,
        };
        await _accessAuditEventEmitter.EmitAsync(audit with { Phase = AccessAuditEventPhase.Attempt });

        if (request.NotBefore > now)
        {
            await EmitRejectedAsync(audit, ActivationRejectionDetail.WindowNotStarted);
            throw new BadRequestException("The approved access window has not started yet.");
        }

        if (!request.IsWindowOpen(now))
        {
            await EmitRejectedAsync(audit, ActivationRejectionDetail.WindowEnded);
            throw new BadRequestException("The approved access window has already ended.");
        }

        // Binds only where every cipher path is singleton-governed. The mint enforces it under a lock on the item.
        var signals = AccessSignals.From(_currentContext.IpAddress, new DateTimeOffset(now, TimeSpan.Zero));
        var currentRule = await _resolver.ResolveAsync(userId, request.CipherId, signals);
        var enforceSingleActiveLease = currentRule?.SingleActiveLease == true;

        // Automated conditions (e.g. an IP allowlist) must still hold at activation.
        var denial = await FindConditionDenialAsync(request, currentRule, signals);
        if (denial is not null)
        {
            // The reason code, not the localized message.
            await EmitRejectedAsync(audit, denial.Reason.ToString());
            throw new BadRequestException(AccessDenialMessage.For(denial));
        }

        var outcome = await _accessLeaseRepository.CreateFromApprovedRequestAsync(lease, now, enforceSingleActiveLease);

        if (outcome == AccessLeaseMintOutcome.SingleActiveLeaseConflict)
        {
            await EmitRejectedAsync(audit);
            throw new ConflictException("Another active lease exists for this item. Try again once it ends.");
        }

        // Applies whatever the rule says: a member never holds two live leases on the same item. This can happen when
        // two approved requests are activated at the same moment.
        if (outcome == AccessLeaseMintOutcome.RequesterActiveLeaseConflict)
        {
            await EmitRejectedAsync(audit);
            throw new ConflictException("You already have active access to this item.");
        }

        if (outcome == AccessLeaseMintOutcome.PreconditionFailed)
        {
            // Lost the race to another activation; a live winner lease still counts as success.
            var winner = await _accessLeaseRepository.GetByAccessRequestIdAsync(request.Id);
            if (winner?.IsLive(now) == true)
            {
                return winner;
            }
            await EmitRejectedAsync(audit);
            throw new ConflictException("This request can no longer be activated.");
        }

        await _accessAuditEventEmitter.EmitAsync(audit with { Phase = AccessAuditEventPhase.Outcome });

        await _approverInboxNotifier.NotifyCollectionApproversAsync(request.CollectionId);
        await _requesterNotifier.NotifyRequesterAsync(request.RequesterId);

        return lease;
    }

    private Task EmitRejectedAsync(AccessAuditEventData audit, string? detail = null) =>
        _accessAuditEventEmitter.EmitAsync(
            audit with
            {
                Kind = AccessAuditEventKind.LeaseActivationRejected,
                Phase = AccessAuditEventPhase.Outcome,
                AccessLeaseId = null,
                Detail = detail,
            });

    /// <summary>
    /// Re-evaluates the automated conditions of the rule pinned on the request, falling back to the cipher's current
    /// rule only when none is pinned.
    /// </summary>
    private async Task<AccessEvaluation?> FindConditionDenialAsync(
        AccessRequest request, GoverningRule? currentRule, AccessSignals signals)
    {
        var governingRule = request.RuleId is { } ruleId
            ? await _resolver.ResolvePinnedAsync(ruleId, request.CollectionId)
            : currentRule;

        // No rule left to enforce, so the approved request activates unconditionally.
        if (governingRule is null)
        {
            return null;
        }

        if (governingRule.ConditionsUnreadable)
        {
            return AccessEvaluation.Deny(DenyReason.UnsupportedCondition);
        }

        var evaluation = _ruleEngine.Evaluate(governingRule.AutomatedConditions, signals);
        return evaluation.Outcome switch
        {
            AccessEvaluationOutcome.Allow => null,
            // Already approved; there is no second approver to route to.
            AccessEvaluationOutcome.RequiresApproval => AccessEvaluation.Deny(DenyReason.UnsupportedCondition),
            _ => evaluation,
        };
    }
}

/// <summary>Stable audit <c>Detail</c> codes for refused activations that aren't rule denials.</summary>
internal static class ActivationRejectionDetail
{
    public const string WindowNotStarted = nameof(WindowNotStarted);
    public const string WindowEnded = nameof(WindowEnded);
}
