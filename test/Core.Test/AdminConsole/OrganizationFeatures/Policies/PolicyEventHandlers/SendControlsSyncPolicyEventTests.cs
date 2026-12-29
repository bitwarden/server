using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.Models;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyEventHandlers;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Enums;
using Bit.Core.Services;
using Bit.Core.Test.AdminConsole.AutoFixture;
using Bit.Core.Tools.Entities;
using Bit.Core.Tools.Enums;
using Bit.Core.Tools.Repositories;
using Bit.Core.Utilities;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.Policies.PolicyEventHandlers;

[SutProviderCustomize]
public class SendControlsSyncPolicyEventTests
{
    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_SyncsDisableSend_ToLegacyDisableSendPolicy(
        [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { DisableSend = true, DisableHideEmail = false });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns((Policy?)null);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns((Policy?)null);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<IPolicyRepository>()
            .Received(1)
            .UpsertAsync(Arg.Is<Policy>(p =>
                p.OrganizationId == policyUpdate.OrganizationId &&
                p.Type == PolicyType.DisableSend &&
                p.Enabled == true));
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_SyncsDisableHideEmail_ToLegacySendOptionsPolicy(
        [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { DisableSend = false, DisableHideEmail = true });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns((Policy?)null);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns((Policy?)null);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<IPolicyRepository>()
            .Received(1)
            .UpsertAsync(Arg.Is<Policy>(p =>
                p.OrganizationId == policyUpdate.OrganizationId &&
                p.Type == PolicyType.SendOptions &&
                p.Enabled == true &&
                (p.GetDataModel<SendOptionsPolicyData>().DisableHideEmail == true)));
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_DisablesLegacyPolicies_WhenSendControlsPolicyDisabled(
        [PolicyUpdate(PolicyType.SendControls, enabled: false)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: false)] Policy postUpsertedPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { DisableSend = true, DisableHideEmail = true });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns((Policy?)null);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns((Policy?)null);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<IPolicyRepository>()
            .Received(1)
            .UpsertAsync(Arg.Is<Policy>(p =>
                p.Type == PolicyType.DisableSend &&
                p.Enabled == false));
        await sutProvider.GetDependency<IPolicyRepository>()
            .Received(1)
            .UpsertAsync(Arg.Is<Policy>(p =>
                p.Type == PolicyType.SendOptions &&
                p.Enabled == false));
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_UpdatesExistingLegacyPolicies(
        [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
        [Policy(PolicyType.DisableSend, enabled: false)] Policy existingDisableSendPolicy,
        [Policy(PolicyType.SendOptions, enabled: false)] Policy existingSendOptionsPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingDisableSendPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingSendOptionsPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { DisableSend = true, DisableHideEmail = true });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns(existingDisableSendPolicy);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns(existingSendOptionsPolicy);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<IPolicyRepository>()
            .Received(1)
            .UpsertAsync(Arg.Is<Policy>(p =>
                p.Id == existingDisableSendPolicy.Id &&
                p.Enabled == true));
        await sutProvider.GetDependency<IPolicyRepository>()
            .Received(1)
            .UpsertAsync(Arg.Is<Policy>(p =>
                p.Id == existingSendOptionsPolicy.Id &&
                p.Enabled == true));
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_DisablingPolicyEnablesAllSends(
        [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
        [Policy(PolicyType.DisableSend, enabled: false)] Policy existingDisableSendPolicy,
        [Policy(PolicyType.SendOptions, enabled: false)] Policy existingSendOptionsPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingDisableSendPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingSendOptionsPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.PasswordProtected });
        postUpsertedPolicy.Enabled = false;

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns(existingDisableSendPolicy);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns(existingSendOptionsPolicy);

        var previouslyDisabledSend1 = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.None,
            Disabled = true,
        };
        var previouslyDisabledSend2 = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.Email,
            Disabled = true,
        };
        var sendIds = new List<Guid>([previouslyDisabledSend1.Id, previouslyDisabledSend2.Id]);
        sutProvider.GetDependency<ISendRepository>()
            .GetIdsByOrganizationIdAsync(policyUpdate.OrganizationId)
            .Returns(sendIds);
        sutProvider.GetDependency<ISendRepository>()
            .GetManyByIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([previouslyDisabledSend1, previouslyDisabledSend2]);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Count() == 2 && l.Contains(previouslyDisabledSend1.Id) && l.Contains(previouslyDisabledSend2.Id)), false);
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_DisableSendDisablesAllSends(
        [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
        [Policy(PolicyType.DisableSend, enabled: false)] Policy existingDisableSendPolicy,
        [Policy(PolicyType.SendOptions, enabled: false)] Policy existingSendOptionsPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingDisableSendPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingSendOptionsPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { DisableSend = true });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns(existingDisableSendPolicy);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns(existingSendOptionsPolicy);

        var otherwiseCompliantSend1 = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.None,
        };
        var otherwiseCompliantSend2 = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.Password,
        };
        var sendIds = new List<Guid>([otherwiseCompliantSend1.Id, otherwiseCompliantSend2.Id]);
        sutProvider.GetDependency<ISendRepository>()
            .GetIdsByOrganizationIdAsync(policyUpdate.OrganizationId)
            .Returns(sendIds);
        sutProvider.GetDependency<ISendRepository>()
            .GetManyByIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([otherwiseCompliantSend1, otherwiseCompliantSend2]);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Count() == 2 && l.Contains(otherwiseCompliantSend1.Id) && l.Contains(otherwiseCompliantSend2.Id)), true);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogSendEventsAsync(
                Arg.Is<IEnumerable<(Send send, EventType type)>>(events =>
                    events.Count() == 2
                    && events.All(e => e.type == EventType.Send_PolicyDisabled)
                    && events.Any(e => e.send.Id == otherwiseCompliantSend1.Id)
                    && events.Any(e => e.send.Id == otherwiseCompliantSend2.Id)),
                policyUpdate.OrganizationId);
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_DisableHideEmailDisablesRelevantSends(
        [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
        [Policy(PolicyType.DisableSend, enabled: false)] Policy existingDisableSendPolicy,
        [Policy(PolicyType.SendOptions, enabled: false)] Policy existingSendOptionsPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingDisableSendPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingSendOptionsPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { DisableHideEmail = true });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns(existingDisableSendPolicy);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns(existingSendOptionsPolicy);

        var compliantSend = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.None,
        };
        var nonCompliantSend = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            HideEmail = true
        };
        var sendIds = new List<Guid>([compliantSend.Id, nonCompliantSend.Id]);
        sutProvider.GetDependency<ISendRepository>()
            .GetIdsByOrganizationIdAsync(policyUpdate.OrganizationId)
            .Returns(sendIds);
        sutProvider.GetDependency<ISendRepository>()
            .GetManyByIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([compliantSend, nonCompliantSend]);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Contains(compliantSend.Id)), Arg.Any<bool>());
        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Count == 1 && l.Contains(nonCompliantSend.Id)), true);
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_AuthTypePasswordDisablesRelevantSends(
        [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
        [Policy(PolicyType.DisableSend, enabled: false)] Policy existingDisableSendPolicy,
        [Policy(PolicyType.SendOptions, enabled: false)] Policy existingSendOptionsPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingDisableSendPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingSendOptionsPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.PasswordProtected });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns(existingDisableSendPolicy);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns(existingSendOptionsPolicy);

        var compliantSend = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.Password,
        };
        var nonCompliantSend1 = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.None
        };
        var nonCompliantSend2 = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.Email
        };
        var sendIds = new List<Guid>([compliantSend.Id, nonCompliantSend1.Id, nonCompliantSend2.Id]);
        sutProvider.GetDependency<ISendRepository>()
            .GetIdsByOrganizationIdAsync(policyUpdate.OrganizationId)
            .Returns(sendIds);
        sutProvider.GetDependency<ISendRepository>()
            .GetManyByIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([compliantSend, nonCompliantSend1, nonCompliantSend2]);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Contains(compliantSend.Id)), Arg.Any<bool>());
        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Count == 2 && l.Contains(nonCompliantSend1.Id) && l.Contains(nonCompliantSend2.Id)), true);
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_AuthTypeEmailNoDomainDisablesRelevantSends(
        [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
        [Policy(PolicyType.DisableSend, enabled: false)] Policy existingDisableSendPolicy,
        [Policy(PolicyType.SendOptions, enabled: false)] Policy existingSendOptionsPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingDisableSendPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingSendOptionsPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.SpecificPeople });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns(existingDisableSendPolicy);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns(existingSendOptionsPolicy);

        var compliantSend = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.Email,
        };
        var nonCompliantSend1 = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.None
        };
        var nonCompliantSend2 = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.Password
        };
        var sendIds = new List<Guid>([compliantSend.Id, nonCompliantSend1.Id, nonCompliantSend2.Id]);
        sutProvider.GetDependency<ISendRepository>()
            .GetIdsByOrganizationIdAsync(policyUpdate.OrganizationId)
            .Returns(sendIds);
        sutProvider.GetDependency<ISendRepository>()
            .GetManyByIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([compliantSend, nonCompliantSend1, nonCompliantSend2]);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Contains(compliantSend.Id)), Arg.Any<bool>());
        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Count == 2 && l.Contains(nonCompliantSend1.Id) && l.Contains(nonCompliantSend2.Id)), true);
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_AuthTypeEmailWithDomainDisablesRelevantSends(
            [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
            [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
            [Policy(PolicyType.DisableSend, enabled: false)] Policy existingDisableSendPolicy,
            [Policy(PolicyType.SendOptions, enabled: false)] Policy existingSendOptionsPolicy,
            SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingDisableSendPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingSendOptionsPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.SpecificPeople, AllowedDomains = "duckdodgers.com" });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns(existingDisableSendPolicy);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns(existingSendOptionsPolicy);

        var compliantSend = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.Email,
            Emails = "daffy@duckdodgers.com"
        };
        var nonCompliantSend1 = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.None
        };
        var nonCompliantSend2 = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.Password
        };
        var nonCompliantSend3 = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            AuthType = AuthType.Email,
            Emails = "marvin@mars.planet"
        };
        var sendIds = new List<Guid>([compliantSend.Id, nonCompliantSend1.Id, nonCompliantSend2.Id, nonCompliantSend3.Id]);
        sutProvider.GetDependency<ISendRepository>()
            .GetIdsByOrganizationIdAsync(policyUpdate.OrganizationId)
            .Returns(sendIds);
        sutProvider.GetDependency<ISendRepository>()
            .GetManyByIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([compliantSend, nonCompliantSend1, nonCompliantSend2, nonCompliantSend3]);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Contains(compliantSend.Id)), Arg.Any<bool>());
        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Count == 3 && l.Contains(nonCompliantSend1.Id) && l.Contains(nonCompliantSend2.Id) && l.Contains(nonCompliantSend3.Id)), true);
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_AllowedSendTypesDisablesNoncompliantSends(
        [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
        [Policy(PolicyType.DisableSend, enabled: false)] Policy existingDisableSendPolicy,
        [Policy(PolicyType.SendOptions, enabled: false)] Policy existingSendOptionsPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingDisableSendPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingSendOptionsPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = [SendType.Text] });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns(existingDisableSendPolicy);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns(existingSendOptionsPolicy);

        var compliantSend = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Type = SendType.Text
        };
        var nonCompliantSend = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Type = SendType.File
        };
        var sendIds = new List<Guid>([compliantSend.Id, nonCompliantSend.Id]);
        sutProvider.GetDependency<ISendRepository>()
            .GetIdsByOrganizationIdAsync(policyUpdate.OrganizationId)
            .Returns(sendIds);
        sutProvider.GetDependency<ISendRepository>()
            .GetManyByIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([compliantSend, nonCompliantSend]);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Contains(compliantSend.Id)), Arg.Any<bool>());
        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Count() == 1 && l.ElementAt(0) == nonCompliantSend.Id), true);
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_DeletionHoursDisablesNoncompliantSends(
        [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
        [Policy(PolicyType.DisableSend, enabled: false)] Policy existingDisableSendPolicy,
        [Policy(PolicyType.SendOptions, enabled: false)] Policy existingSendOptionsPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingDisableSendPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingSendOptionsPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { DeletionHours = 72 });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns(existingDisableSendPolicy);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns(existingSendOptionsPolicy);

        var twoDaysAgo = DateTime.UtcNow.AddDays(-2);
        var nonCompliantSend = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            CreationDate = twoDaysAgo,
            DeletionDate = twoDaysAgo.AddDays(7)
        };
        var compliantSend = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            CreationDate = twoDaysAgo,
            DeletionDate = twoDaysAgo.AddDays(3)
        };
        var sendIds = new List<Guid>([nonCompliantSend.Id, compliantSend.Id]);
        sutProvider.GetDependency<ISendRepository>()
            .GetIdsByOrganizationIdAsync(policyUpdate.OrganizationId)
            .Returns(sendIds);
        sutProvider.GetDependency<ISendRepository>()
            .GetManyByIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([nonCompliantSend, compliantSend]);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Contains(compliantSend.Id)), Arg.Any<bool>());
        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Count() == 1 && l.ElementAt(0) == nonCompliantSend.Id), true);
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_IgnoresOwnersAndAdminsNonCompliantSends(
        [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
        [Policy(PolicyType.DisableSend, enabled: false)] Policy existingDisableSendPolicy,
        [Policy(PolicyType.SendOptions, enabled: false)] Policy existingSendOptionsPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingDisableSendPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingSendOptionsPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = [SendType.Text] });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns(existingDisableSendPolicy);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns(existingSendOptionsPolicy);

        // Owners and admins of the saving org are exempt from its policy, so the requirement query
        // returns no restriction for them from this org.
        var adminUserId = Guid.NewGuid();
        var ownerUserId = Guid.NewGuid();
        var adminNoncompliantSend = new Send
        {
            Id = Guid.NewGuid(),
            Type = SendType.File,
            UserId = adminUserId,
        };
        var ownerNoncompliantSend = new Send
        {
            Id = Guid.NewGuid(),
            Type = SendType.File,
            UserId = ownerUserId,
        };
        var sendIds = new List<Guid>([adminNoncompliantSend.Id, ownerNoncompliantSend.Id]);
        sutProvider.GetDependency<ISendRepository>()
            .GetIdsByOrganizationIdAsync(policyUpdate.OrganizationId)
            .Returns(sendIds);
        sutProvider.GetDependency<ISendRepository>()
            .GetManyByIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([adminNoncompliantSend, ownerNoncompliantSend]);

        StubRequirements(sutProvider, _ => []);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Any<List<Guid>>(), Arg.Any<bool>());
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_ReEnablesDisabledSendThatIsNowCompliant(
        [PolicyUpdate(PolicyType.SendControls, enabled: true)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: true)] Policy postUpsertedPolicy,
        [Policy(PolicyType.DisableSend, enabled: false)] Policy existingDisableSendPolicy,
        [Policy(PolicyType.SendOptions, enabled: false)] Policy existingSendOptionsPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingDisableSendPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingSendOptionsPolicy.OrganizationId = policyUpdate.OrganizationId;
        // A policy that only restricts AllowedSendTypes to File; the Send below is compliant.
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = [SendType.File] });

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns(existingDisableSendPolicy);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns(existingSendOptionsPolicy);

        // There is no mechanism to distinguish a Send the policy previously disabled from one its
        // owner disabled themselves. Without that provenance, a relaxed (but still enabled) policy
        // must re-enable any currently-disabled Send that is now compliant, or a Send disabled while
        // the policy was stricter would stay disabled forever even after the policy no longer
        // condemns it and the member never left the org.
        var disabledCompliantSend = new Send
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Type = SendType.File,
            Disabled = true,
        };
        var sendIds = new List<Guid>([disabledCompliantSend.Id]);
        sutProvider.GetDependency<ISendRepository>()
            .GetIdsByOrganizationIdAsync(policyUpdate.OrganizationId)
            .Returns(sendIds);
        sutProvider.GetDependency<ISendRepository>()
            .GetManyByIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([disabledCompliantSend]);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Contains(disabledCompliantSend.Id)), false);
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_PolicyDisabled_StillReEnablesPreviouslyDisabledSends(
        [PolicyUpdate(PolicyType.SendControls, enabled: false)] PolicyUpdate policyUpdate,
        [Policy(PolicyType.SendControls, enabled: false)] Policy postUpsertedPolicy,
        [Policy(PolicyType.DisableSend, enabled: false)] Policy existingDisableSendPolicy,
        [Policy(PolicyType.SendOptions, enabled: false)] Policy existingSendOptionsPolicy,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        postUpsertedPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingDisableSendPolicy.OrganizationId = policyUpdate.OrganizationId;
        existingSendOptionsPolicy.OrganizationId = policyUpdate.OrganizationId;
        postUpsertedPolicy.Enabled = false;
        postUpsertedPolicy.SetDataModel(new SendControlsPolicyData());

        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.DisableSend)
            .Returns(existingDisableSendPolicy);
        sutProvider.GetDependency<IPolicyRepository>()
            .GetByOrganizationIdTypeAsync(policyUpdate.OrganizationId, PolicyType.SendOptions)
            .Returns(existingSendOptionsPolicy);

        var previouslyDisabledSend = new Send { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), Disabled = true };
        var sendIds = new List<Guid>([previouslyDisabledSend.Id]);
        sutProvider.GetDependency<ISendRepository>()
            .GetIdsByOrganizationIdAsync(policyUpdate.OrganizationId)
            .Returns(sendIds);
        sutProvider.GetDependency<ISendRepository>()
            .GetManyByIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns([previouslyDisabledSend]);

        StubRequirementsFromSavedPolicyOnly(sutProvider, postUpsertedPolicy);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(policyUpdate), postUpsertedPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Contains(previouslyDisabledSend.Id)), false);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogSendEventsAsync(
                Arg.Is<IEnumerable<(Send send, EventType type)>>(events =>
                    events.Count() == 1
                    && events.Single().type == EventType.Send_PolicyEnabled
                    && events.Single().send.Id == previouslyDisabledSend.Id),
                policyUpdate.OrganizationId);
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_TwoOrgs_AllowedDomainsAreUnioned_NeitherSweepFlipFlops(
        Guid orgAId,
        Guid orgBId,
        Guid userId,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        var orgAData = new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.SpecificPeople, AllowedDomains = "a.com" };
        var orgBData = new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.SpecificPeople, AllowedDomains = "b.com" };
        var orgAPolicy = CreateSendControlsPolicy(orgAId, orgAData);
        var orgBPolicy = CreateSendControlsPolicy(orgBId, orgBData);

        var sendToOrgBDomain = new Send { Id = Guid.NewGuid(), UserId = userId, AuthType = AuthType.Email, Emails = "x@b.com" };
        var sendToUnlistedDomain = new Send { Id = Guid.NewGuid(), UserId = userId, AuthType = AuthType.Email, Emails = "x@c.com" };
        StubSends(sutProvider, sendToOrgBDomain, sendToUnlistedDomain);
        StubRequirements(sutProvider, _ => [orgAData, orgBData]);

        // Org A saves its policy: a Send to b.com is allowed by the union, a Send to c.com is not.
        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(ToPolicyUpdate(orgAPolicy)), orgAPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Contains(sendToOrgBDomain.Id)), Arg.Any<bool>());
        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Count == 1 && l.Contains(sendToUnlistedDomain.Id)), true);
        await sutProvider.GetDependency<IPolicyRequirementQuery>()
            .Received(1)
            .GetAsync<SendControlsPolicyRequirement>(Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == 1 && ids.Contains(userId)));

        // Org B then saves its policy against the persisted result of org A's sweep.
        sendToUnlistedDomain.Disabled = true;
        sutProvider.GetDependency<ISendRepository>().ClearReceivedCalls();

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(ToPolicyUpdate(orgBPolicy)), orgBPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Any<List<Guid>>(), Arg.Any<bool>());
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_TwoOrgs_MostRestrictiveAccessTypeApplies(
        Guid orgAId,
        Guid orgBId,
        Guid userId,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        var orgAData = new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.PasswordProtected };
        var orgBData = new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.SpecificPeople };
        var orgAPolicy = CreateSendControlsPolicy(orgAId, orgAData);
        var orgBPolicy = CreateSendControlsPolicy(orgBId, orgBData);

        var emailSend = new Send { Id = Guid.NewGuid(), UserId = userId, AuthType = AuthType.Email, Emails = "x@example.com" };
        var passwordSend = new Send { Id = Guid.NewGuid(), UserId = userId, AuthType = AuthType.Password };
        StubSends(sutProvider, emailSend, passwordSend);
        StubRequirements(sutProvider, _ => [orgAData, orgBData]);

        // Org A requires a password, but the effective requirement is email verification (from org B).
        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(ToPolicyUpdate(orgAPolicy)), orgAPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Contains(emailSend.Id)), Arg.Any<bool>());
        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Count == 1 && l.Contains(passwordSend.Id)), true);
        await sutProvider.GetDependency<IEventService>()
            .Received(1)
            .LogSendEventsAsync(
                Arg.Is<IEnumerable<(Send send, EventType type)>>(events =>
                    events.Count() == 1
                    && events.Single().type == EventType.Send_PolicyDisabled
                    && events.Single().send.Id == passwordSend.Id),
                orgAId);

        passwordSend.Disabled = true;
        sutProvider.GetDependency<ISendRepository>().ClearReceivedCalls();

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(ToPolicyUpdate(orgBPolicy)), orgBPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Any<List<Guid>>(), Arg.Any<bool>());
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_PolicyDisabled_ReEnablesOnlySendsCompliantWithOtherOrgsPolicies(
        Guid orgAId,
        Guid userInOrgBId,
        Guid userOnlyInOrgAId,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        var disabledOrgAPolicy = CreateSendControlsPolicy(orgAId, new SendControlsPolicyData { DisableSend = true });
        disabledOrgAPolicy.Enabled = false;
        // Org A's disabled policy is no longer returned by the requirement query; only org B's remains.
        var orgBData = new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.PasswordProtected };

        var disabledPasswordSend = new Send { Id = Guid.NewGuid(), UserId = userInOrgBId, AuthType = AuthType.Password, Disabled = true };
        var disabledUnprotectedSend = new Send { Id = Guid.NewGuid(), UserId = userInOrgBId, AuthType = AuthType.None, Disabled = true };
        var enabledUnprotectedSend = new Send { Id = Guid.NewGuid(), UserId = userInOrgBId, AuthType = AuthType.None };
        var disabledSendOfUnrestrictedUser = new Send { Id = Guid.NewGuid(), UserId = userOnlyInOrgAId, AuthType = AuthType.None, Disabled = true };
        StubSends(sutProvider, disabledPasswordSend, disabledUnprotectedSend, enabledUnprotectedSend, disabledSendOfUnrestrictedUser);
        StubRequirements(sutProvider, userId => userId == userInOrgBId ? [orgBData] : []);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(ToPolicyUpdate(disabledOrgAPolicy)), disabledOrgAPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l =>
                l.Count == 2 && l.Contains(disabledPasswordSend.Id) && l.Contains(disabledSendOfUnrestrictedUser.Id)), false);
        // Disabling a policy never disables Sends, even ones that are non-compliant with another org's policy.
        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Any<List<Guid>>(), true);
    }

    [Theory, BitAutoData]
    public async Task ExecutePostUpsertSideEffectAsync_AdminOfSavingOrg_IsStillBoundByOtherOrgsPolicies(
        Guid orgAId,
        Guid adminOfOrgAId,
        SutProvider<SendControlsSyncPolicyEvent> sutProvider)
    {
        var orgAPolicy = CreateSendControlsPolicy(orgAId, new SendControlsPolicyData { DisableSend = true });
        // The user is exempt from org A's policy as its admin, so only org B's policy applies to them.
        var orgBData = new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.PasswordProtected };

        var passwordSend = new Send { Id = Guid.NewGuid(), UserId = adminOfOrgAId, AuthType = AuthType.Password };
        var unprotectedSend = new Send { Id = Guid.NewGuid(), UserId = adminOfOrgAId, AuthType = AuthType.None };
        StubSends(sutProvider, passwordSend, unprotectedSend);
        StubRequirements(sutProvider, _ => [orgBData]);

        await sutProvider.Sut.ExecutePostUpsertSideEffectAsync(
            new SavePolicyModel(ToPolicyUpdate(orgAPolicy)), orgAPolicy, null);

        await sutProvider.GetDependency<ISendRepository>()
            .DidNotReceive()
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Contains(passwordSend.Id)), Arg.Any<bool>());
        await sutProvider.GetDependency<ISendRepository>()
            .Received(1)
            .UpdateManyDisabledAsync(Arg.Is<List<Guid>>(l => l.Count == 1 && l.Contains(unprotectedSend.Id)), true);
    }

    /// <summary>
    /// Stubs the requirement query as if the saving org's policy is the only Send Controls policy that applies to
    /// every Send owner (no exemptions, no other orgs). A disabled policy contributes no restrictions.
    /// </summary>
    private static void StubRequirementsFromSavedPolicyOnly(
        SutProvider<SendControlsSyncPolicyEvent> sutProvider,
        Policy savedPolicy)
    {
        var data = savedPolicy.GetDataModel<SendControlsPolicyData>();
        StubRequirements(sutProvider, _ => savedPolicy.Enabled ? [data] : []);
    }

    /// <summary>
    /// Stubs the requirement query to build each user's requirement with the real factory from the given
    /// enforced (already exemption-filtered, enabled) policy data.
    /// </summary>
    private static void StubRequirements(
        SutProvider<SendControlsSyncPolicyEvent> sutProvider,
        Func<Guid, IEnumerable<SendControlsPolicyData>> enforcedPolicyDataForUser)
    {
        var factory = new SendControlsPolicyRequirementFactory();
        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<SendControlsPolicyRequirement>(Arg.Any<IEnumerable<Guid>>())
            .Returns(call => call.Arg<IEnumerable<Guid>>()
                .Select(userId => (userId, factory.Create(enforcedPolicyDataForUser(userId).Select(data => new PolicyDetails
                {
                    PolicyType = PolicyType.SendControls,
                    PolicyData = CoreHelpers.ClassToJsonData(data),
                }))))
                .ToList());
    }

    private static void StubSends(SutProvider<SendControlsSyncPolicyEvent> sutProvider, params Send[] sends)
    {
        sutProvider.GetDependency<ISendRepository>()
            .GetIdsByOrganizationIdAsync(Arg.Any<Guid>())
            .Returns(sends.Select(s => s.Id).ToList());
        sutProvider.GetDependency<ISendRepository>()
            .GetManyByIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(call => sends.Where(s => call.Arg<IEnumerable<Guid>>().Contains(s.Id)).ToList());
    }

    private static Policy CreateSendControlsPolicy(Guid organizationId, SendControlsPolicyData data)
    {
        var policy = new Policy { OrganizationId = organizationId, Type = PolicyType.SendControls, Enabled = true };
        policy.SetDataModel(data);
        return policy;
    }

    private static PolicyUpdate ToPolicyUpdate(Policy policy) => new()
    {
        OrganizationId = policy.OrganizationId,
        Type = policy.Type,
        Enabled = policy.Enabled,
        Data = policy.Data,
    };
}
