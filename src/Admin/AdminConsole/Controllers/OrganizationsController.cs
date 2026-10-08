// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using System.Net;
using Bit.Admin.AdminConsole.Models;
using Bit.Admin.Enums;
using Bit.Admin.Services;
using Bit.Admin.Utilities;
using Bit.Core;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums.Provider;
using Bit.Core.AdminConsole.OrganizationFeatures.Organizations.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.AutoConfirmUser;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.Enforcement.AutoConfirm;
using Bit.Core.AdminConsole.Providers.Interfaces;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.AdminConsole.Utilities;
using Bit.Core.AdminConsole.Utilities.v2;
using Bit.Core.Billing.Constants;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Extensions;
using Bit.Core.Billing.Models;
using Bit.Core.Billing.Organizations.Helpers;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Billing.Organizations.PlanMigration.Entities;
using Bit.Core.Billing.Organizations.PlanMigration.Repositories;
using Bit.Core.Billing.Organizations.PlanMigration.ValueObjects;
using Bit.Core.Billing.Organizations.Queries;
using Bit.Core.Billing.Organizations.Services;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Providers.Services;
using Bit.Core.Billing.Services;
using Bit.Core.Dirt.Enums;
using Bit.Core.Enums;
using Bit.Core.Models.OrganizationConnectionConfigs;
using Bit.Core.OrganizationFeatures.OrganizationSponsorships.FamiliesForEnterprise.Interfaces;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.Core.Vault.Repositories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Stripe;

namespace Bit.Admin.AdminConsole.Controllers;

[Authorize]
public class OrganizationsController : Controller
{
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly IOrganizationConnectionRepository _organizationConnectionRepository;
    private readonly ISelfHostedSyncSponsorshipsCommand _syncSponsorshipsCommand;
    private readonly ICipherRepository _cipherRepository;
    private readonly ICollectionRepository _collectionRepository;
    private readonly IGroupRepository _groupRepository;
    private readonly IPolicyRepository _policyRepository;
    private readonly IStripePaymentService _paymentService;
    private readonly IOrganizationAbilityCacheService _organizationAbilityCacheService;
    private readonly GlobalSettings _globalSettings;
    private readonly IProviderRepository _providerRepository;
    private readonly ILogger<OrganizationsController> _logger;
    private readonly IAccessControlService _accessControlService;
    private readonly ISecretRepository _secretRepository;
    private readonly IProjectRepository _projectRepository;
    private readonly IServiceAccountRepository _serviceAccountRepository;
    private readonly IProviderOrganizationRepository _providerOrganizationRepository;
    private readonly IRemoveOrganizationFromProviderCommand _removeOrganizationFromProviderCommand;
    private readonly IProviderBillingService _providerBillingService;
    private readonly IOrganizationInitiateDeleteCommand _organizationInitiateDeleteCommand;
    private readonly IPricingClient _pricingClient;
    private readonly IResendOrganizationInviteCommand _resendOrganizationInviteCommand;
    private readonly IOrganizationBillingService _organizationBillingService;
    private readonly IEventService _eventService;
    private readonly IAutomaticUserConfirmationOrganizationPolicyComplianceHandler _automaticUserConfirmationOrganizationPolicyComplianceHandler;
    private readonly IOrganizationAutoConfirmEnabledNotificationCommand _organizationAutoConfirmEnabledNotificationCommand;
    private readonly ISubscriberService _subscriberService;
    private readonly IOrganizationPlanMigrationCohortRepository _organizationPlanMigrationCohortRepository;
    private readonly IOrganizationPlanMigrationCohortAssignmentRepository _organizationPlanMigrationCohortAssignmentRepository;
    private readonly Bitwarden.Server.Sdk.Features.IFeatureService _featureService;
    private readonly IGetOrganizationTrialQuery _getOrganizationTrialQuery;
    private readonly IStripeAdapter _stripeAdapter;
    private readonly IOrganizationPartnershipRepository _organizationPartnershipRepository;

    public OrganizationsController(
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository,
        IOrganizationConnectionRepository organizationConnectionRepository,
        ISelfHostedSyncSponsorshipsCommand syncSponsorshipsCommand,
        ICipherRepository cipherRepository,
        ICollectionRepository collectionRepository,
        IGroupRepository groupRepository,
        IPolicyRepository policyRepository,
        IStripePaymentService paymentService,
        IOrganizationAbilityCacheService organizationAbilityCacheService,
        GlobalSettings globalSettings,
        IProviderRepository providerRepository,
        ILogger<OrganizationsController> logger,
        IAccessControlService accessControlService,
        ISecretRepository secretRepository,
        IProjectRepository projectRepository,
        IServiceAccountRepository serviceAccountRepository,
        IProviderOrganizationRepository providerOrganizationRepository,
        IRemoveOrganizationFromProviderCommand removeOrganizationFromProviderCommand,
        IProviderBillingService providerBillingService,
        IOrganizationInitiateDeleteCommand organizationInitiateDeleteCommand,
        IPricingClient pricingClient,
        IResendOrganizationInviteCommand resendOrganizationInviteCommand,
        IOrganizationBillingService organizationBillingService,
        IEventService eventService,
        IAutomaticUserConfirmationOrganizationPolicyComplianceHandler automaticUserConfirmationOrganizationPolicyComplianceHandler,
        IOrganizationAutoConfirmEnabledNotificationCommand organizationAutoConfirmEnabledNotificationCommand,
        ISubscriberService subscriberService,
        IOrganizationPlanMigrationCohortRepository organizationPlanMigrationCohortRepository,
        IOrganizationPlanMigrationCohortAssignmentRepository organizationPlanMigrationCohortAssignmentRepository,
        Bitwarden.Server.Sdk.Features.IFeatureService featureService,
        IGetOrganizationTrialQuery getOrganizationTrialQuery,
        IStripeAdapter stripeAdapter,
        IOrganizationPartnershipRepository organizationPartnershipRepository)
    {
        _organizationRepository = organizationRepository;
        _organizationUserRepository = organizationUserRepository;
        _organizationConnectionRepository = organizationConnectionRepository;
        _syncSponsorshipsCommand = syncSponsorshipsCommand;
        _cipherRepository = cipherRepository;
        _collectionRepository = collectionRepository;
        _groupRepository = groupRepository;
        _policyRepository = policyRepository;
        _paymentService = paymentService;
        _organizationAbilityCacheService = organizationAbilityCacheService;
        _globalSettings = globalSettings;
        _providerRepository = providerRepository;
        _logger = logger;
        _accessControlService = accessControlService;
        _secretRepository = secretRepository;
        _projectRepository = projectRepository;
        _serviceAccountRepository = serviceAccountRepository;
        _providerOrganizationRepository = providerOrganizationRepository;
        _removeOrganizationFromProviderCommand = removeOrganizationFromProviderCommand;
        _providerBillingService = providerBillingService;
        _organizationInitiateDeleteCommand = organizationInitiateDeleteCommand;
        _pricingClient = pricingClient;
        _resendOrganizationInviteCommand = resendOrganizationInviteCommand;
        _organizationBillingService = organizationBillingService;
        _eventService = eventService;
        _automaticUserConfirmationOrganizationPolicyComplianceHandler = automaticUserConfirmationOrganizationPolicyComplianceHandler;
        _organizationAutoConfirmEnabledNotificationCommand = organizationAutoConfirmEnabledNotificationCommand;
        _subscriberService = subscriberService;
        _organizationPlanMigrationCohortRepository = organizationPlanMigrationCohortRepository;
        _organizationPlanMigrationCohortAssignmentRepository = organizationPlanMigrationCohortAssignmentRepository;
        _featureService = featureService;
        _getOrganizationTrialQuery = getOrganizationTrialQuery;
        _stripeAdapter = stripeAdapter;
        _organizationPartnershipRepository = organizationPartnershipRepository;
    }

    private bool CanManagePlanMigrationCohortAssignment() =>
        _featureService.IsEnabled(FeatureFlagKeys.PM35215_BusinessPlanPriceMigration)
        && _accessControlService.UserHasPermission(Permission.Tools_ManagePlanMigrationCohorts);

    [RequirePermission(Permission.Org_List_View)]
    public async Task<IActionResult> Index(string name = null, string userEmail = null, bool? paid = null,
        int page = 1, int count = 25)
    {
        if (page < 1)
        {
            page = 1;
        }

        if (count < 1)
        {
            count = 1;
        }

        var encodedName = WebUtility.HtmlEncode(name);
        var skip = (page - 1) * count;
        var organizations = await _organizationRepository.SearchAsync(encodedName, userEmail, paid, skip, count);
        return View(new OrganizationsModel
        {
            Items = organizations as List<Organization>,
            Name = string.IsNullOrWhiteSpace(name) ? null : name,
            UserEmail = string.IsNullOrWhiteSpace(userEmail) ? null : userEmail,
            Paid = paid,
            Page = page,
            Count = count,
            Action = _globalSettings.SelfHosted ? "View" : "Edit",
            SelfHosted = _globalSettings.SelfHosted
        });
    }

    public async Task<IActionResult> View(Guid id)
    {
        var organization = await _organizationRepository.GetByIdAsync(id);
        if (organization == null)
        {
            return RedirectToAction("Index");
        }

        var provider = await _providerRepository.GetByOrganizationIdAsync(id);
        var ciphers = await _cipherRepository.GetManyByOrganizationIdAsync(id);
        var collections = await _collectionRepository.GetManyByOrganizationIdAsync(id);
        IEnumerable<Group> groups = null;
        if (organization.UseGroups)
        {
            groups = await _groupRepository.GetManyByOrganizationIdAsync(id);
        }
        IEnumerable<Policy> policies = null;
        if (organization.UsePolicies)
        {
            policies = await _policyRepository.GetManyByOrganizationIdAsync(id);
        }
        var users = await _organizationUserRepository.GetManyDetailsByOrganizationAsync(id);
        var billingSyncConnection = _globalSettings.EnableCloudCommunication ? await _organizationConnectionRepository.GetByOrganizationIdTypeAsync(id, OrganizationConnectionType.CloudBillingSync) : null;
        var secrets = organization.UseSecretsManager ? await _secretRepository.GetSecretsCountByOrganizationIdAsync(id) : -1;
        var projects = organization.UseSecretsManager ? await _projectRepository.GetProjectCountByOrganizationIdAsync(id) : -1;
        var serviceAccounts = organization.UseSecretsManager ? await _serviceAccountRepository.GetServiceAccountCountByOrganizationIdAsync(id) : -1;
        var smSeats = organization.UseSecretsManager
            ? await _organizationUserRepository.GetOccupiedSmSeatCountByOrganizationIdAsync(organization.Id)
            : -1;
        var model = new OrganizationViewModel(organization, provider, billingSyncConnection, users, ciphers, collections, groups, policies,
            secrets, projects, serviceAccounts, smSeats);
        await SetPartnershipAsync(model);
        return View(model);
    }

    [SelfHosted(NotSelfHostedOnly = true)]
    public async Task<IActionResult> Edit(Guid id)
    {
        var organization = await _organizationRepository.GetByIdAsync(id);
        if (organization == null)
        {
            return RedirectToAction("Index");
        }

        var provider = await _providerRepository.GetByOrganizationIdAsync(id);
        var ciphers = await _cipherRepository.GetManyByOrganizationIdAsync(id);
        var collections = await _collectionRepository.GetManyByOrganizationIdAsync(id);
        IEnumerable<Group> groups = null;
        if (organization.UseGroups)
        {
            groups = await _groupRepository.GetManyByOrganizationIdAsync(id);
        }
        IEnumerable<Policy> policies = null;
        if (organization.UsePolicies)
        {
            policies = await _policyRepository.GetManyByOrganizationIdAsync(id);
        }
        var users = await _organizationUserRepository.GetManyDetailsByOrganizationAsync(id);
        BillingInfo billingInfo = null;
        BillingHistoryInfo billingHistoryInfo = null;
        try
        {
            billingInfo = await _paymentService.GetBillingAsync(organization);
            billingHistoryInfo = await _paymentService.GetBillingHistoryAsync(organization);
        }
        catch (StripeException ex) when (ex.StripeError?.Code == StripeConstants.ErrorCodes.ResourceMissing)
        {
            billingInfo = null;
            billingHistoryInfo = null;
            _logger.LogError(ex,
                "Billing information for organization {OrganizationId} could not be loaded because the Stripe customer was not found. It may have been deleted.",
                id);
            TempData["Warning"] =
                "Billing information could not be loaded. The Stripe customer may have been deleted. " +
                "You can still edit the organization and set a valid Gateway Customer ID.";
        }
        catch (Exception ex)
        {
            billingInfo = null;
            billingHistoryInfo = null;
            _logger.LogError(ex,
                "Failed to load billing information for organization {OrganizationId}.",
                id);
            TempData["Error"] =
                "Billing information could not be loaded. You can still edit the organization or try reloading the page. " +
                "Contact support if the problem persists.";
        }
        var billingSyncConnection = _globalSettings.EnableCloudCommunication ? await _organizationConnectionRepository.GetByOrganizationIdTypeAsync(id, OrganizationConnectionType.CloudBillingSync) : null;
        var secrets = organization.UseSecretsManager ? await _secretRepository.GetSecretsCountByOrganizationIdAsync(id) : -1;
        var projects = organization.UseSecretsManager ? await _projectRepository.GetProjectCountByOrganizationIdAsync(id) : -1;
        var serviceAccounts = organization.UseSecretsManager ? await _serviceAccountRepository.GetServiceAccountCountByOrganizationIdAsync(id) : -1;

        var smSeats = organization.UseSecretsManager
            ? await _organizationUserRepository.GetOccupiedSmSeatCountByOrganizationIdAsync(organization.Id)
            : -1;

        var plans = await _pricingClient.ListPlans();

        var canManageMigrationCohortAssignment = CanManagePlanMigrationCohortAssignment();
        List<OrganizationPlanMigrationCohort> visibleCohorts = null;
        OrganizationPlanMigrationCohortAssignment currentAssignment = null;
        var migrationCohortMismatch = false;
        var migrationCohortOrphaned = false;
        if (canManageMigrationCohortAssignment)
        {
            var migrationCohorts = await _organizationPlanMigrationCohortRepository.GetManyAsync();
            visibleCohorts = migrationCohorts
                .Where(c => !c.MigrationPathId.HasValue
                            || MigrationPaths.FromId(c.MigrationPathId.Value)?.FromPlan == organization.PlanType)
                .ToList();
            currentAssignment =
                await _organizationPlanMigrationCohortAssignmentRepository.GetByOrganizationIdAsync(id);

            if (currentAssignment?.CohortId is { } assignedId
                && visibleCohorts.All(c => c.Id != assignedId))
            {
                var assignedCohort = await _organizationPlanMigrationCohortRepository.GetByIdAsync(assignedId);
                if (assignedCohort != null)
                {
                    visibleCohorts.Add(assignedCohort);
                    // Flag a plan mismatch for display. A null FromId (an unregistered/retired path id during a
                    // multi-stage rollout) is treated as a mismatch too: the cohort can't be validly applied to
                    // this plan, so labeling it is correct. The POST resolver mirrors this — it blocks switching
                    // to a null-path cohort with the same "not compatible" guard, while still letting the current
                    // value round-trip unchanged.
                    migrationCohortMismatch = assignedCohort.MigrationPathId.HasValue
                        && MigrationPaths.FromId(assignedCohort.MigrationPathId.Value)?.FromPlan != organization.PlanType;
                }
                else
                {
                    migrationCohortOrphaned = true;
                    _logger.LogWarning(
                        "Organization {OrganizationId} has a migration cohort assignment referencing missing cohort {CohortId}.",
                        id, assignedId);
                }
            }
        }

        var model = new OrganizationEditModel(
            organization,
            provider,
            users,
            ciphers,
            collections,
            groups,
            policies,
            billingInfo,
            billingHistoryInfo,
            billingSyncConnection,
            _globalSettings,
            plans,
            secrets,
            projects,
            serviceAccounts,
            smSeats)
        {
            MigrationCohortId = currentAssignment?.CohortId,
            AvailableMigrationCohorts = visibleCohorts,
            MigrationCohortMismatch = migrationCohortMismatch,
            MigrationCohortOrphaned = migrationCohortOrphaned,
            MigrationCohortLocked = currentAssignment?.IsLocked() ?? false,
            MigrationCohortLockReason = currentAssignment switch
            {
                { MigratedDate: not null } => "Locked: this organization has already been migrated.",
                { ScheduledDate: not null } => "Locked: a migration has already been scheduled for this organization.",
                { ChurnDiscountAppliedDate: not null } => "Locked: a churn-mitigation discount has already been applied to this organization.",
                _ => null,
            },
            Trial = await GetTrialAsync(organization),
        };
        await SetPartnershipAsync(model);

        if (provider == null)
        {
            if (_featureService.IsEnabled(FeatureFlagKeys.PM39883_Pam_Billing_Support))
            {
                model.PrivilegedControlsStripeSeats = await GetPrivilegedControlsStripeSeatsAsync(organization);
            }

            model.OccupiedPamSeatsCount =
                await _organizationUserRepository.GetOccupiedPamSeatCountByOrganizationIdAsync(organization.Id);
        }

        return View(model);
    }

    /// <summary>
    /// The organization's trial when the current user may extend trials, otherwise null.
    /// </summary>
    private async Task<OrganizationTrial> GetTrialAsync(Organization organization)
    {
        if (!_featureService.IsEnabled(FeatureFlagKeys.PM35092AuthSalesAssistedTrials)
            || !_accessControlService.UserHasPermission(Permission.Org_ExtendTrial))
        {
            return null;
        }

        try
        {
            return await _getOrganizationTrialQuery.Run(organization);
        }
        catch (Exception ex)
        {
            // Stripe being unreachable must not block the Edit page; the command re-validates on POST.
            _logger.LogError(ex,
                "Failed to load the trial for organization {OrganizationId}.",
                organization.Id);
            return null;
        }
    }

    /// <summary>
    /// The quantity of the Stripe subscription's Privileged Controls seat line, or null when there is no such line.
    /// </summary>
    private async Task<int?> GetPrivilegedControlsStripeSeatsAsync(Organization organization)
    {
        if (string.IsNullOrEmpty(organization.GatewaySubscriptionId))
        {
            return null;
        }

        try
        {
            var subscription = await OrganizationSubscriptionHelpers.TryGetSubscriptionAsync(
                _stripeAdapter, _logger, organization);

            var item = subscription?.Items?.Data?.FirstOrDefault(i =>
                i.Price?.Metadata?.GetValueOrDefault(StripeConstants.MetadataKeys.PurchasableReference)
                    == StripeConstants.PurchasableReferences.PrivilegedControlsSeat);

            return item == null ? null : (int)item.Quantity;
        }
        catch (Exception ex)
        {
            // Stripe being unreachable must not block the Edit page.
            _logger.LogError(ex,
                "Failed to load the Privileged Controls seats for organization {OrganizationId}.",
                organization.Id);
            return null;
        }
    }

    private async Task SetPartnershipAsync(OrganizationViewModel model)
    {
        model.PartnershipsEnabled = _featureService.IsEnabled(FeatureFlagKeys.PartnerSponsorships);
        if (model.PartnershipsEnabled)
        {
            model.Partnership = await _organizationPartnershipRepository.GetByOrganizationIdAsync(model.Organization.Id);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [SelfHosted(NotSelfHostedOnly = true)]
    public async Task<IActionResult> Edit(Guid id, OrganizationEditModel model)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelState.GetErrorMessage();
            return RedirectToAction("Edit", new { id });
        }

        var organization = await _organizationRepository.GetByIdAsync(id);

        if (organization == null)
        {
            TempData["Error"] = "Could not find organization to update.";
            return RedirectToAction("Index");
        }

        var existingOrganizationData = new Organization
        {
            Id = organization.Id,
            Name = organization.Name,
            BillingEmail = organization.BillingEmail,
            Status = organization.Status,
            PlanType = organization.PlanType,
            Seats = organization.Seats,
            UseAutomaticUserConfirmation = organization.UseAutomaticUserConfirmation,
            Enabled = organization.Enabled,
            UsePam = organization.UsePam
        };

        if (model.PlanType.HasValue)
        {
            var freePlan = await _pricingClient.GetPlanOrThrow(model.PlanType.Value);
            var isDowngradingToFree = organization.PlanType != PlanType.Free && model.PlanType.Value == PlanType.Free;
            if (isDowngradingToFree)
            {
                if (model.Seats.HasValue && model.Seats.Value > freePlan.PasswordManager.MaxSeats)
                {
                    TempData["Error"] = $"Organizations with more than {freePlan.PasswordManager.MaxSeats} seats cannot be downgraded to the Free plan";
                    return RedirectToAction("Edit", new { id });
                }

                if (model.MaxCollections > freePlan.PasswordManager.MaxCollections)
                {
                    var collectionTerm = CollectionTerminology.Plural(_featureService);
                    TempData["Error"] = $"Organizations with more than {freePlan.PasswordManager.MaxCollections} {collectionTerm} cannot be downgraded to the Free plan. Your organization currently has {organization.MaxCollections} {collectionTerm}.";
                    return RedirectToAction("Edit", new { id });
                }

                model.MaxStorageGb = null;
                model.ExpirationDate = null;
                model.Enabled = true;
            }
        }

        var isProviderManaged = await _providerRepository.GetByOrganizationIdAsync(organization.Id) != null;
        UpdateOrganization(organization, model, isProviderManaged);
        var plan = await _pricingClient.GetPlanOrThrow(organization.PlanType);
        if (organization.UseSecretsManager && !plan.SupportsSecretsManager)
        {
            TempData["Error"] = "Plan does not support Secrets Manager";
            return RedirectToAction("Edit", new { id });
        }

        if (_accessControlService.UserHasPermission(Permission.Org_Plan_Edit)
            && !isProviderManaged
            && ValidatePrivilegedControls(
                organization,
                plan,
                organization.UsePam
                    ? await _organizationUserRepository.GetOccupiedPamSeatCountByOrganizationIdAsync(organization.Id)
                    : 0) is { } privilegedControlsError)
        {
            TempData["Error"] = privilegedControlsError;
            return RedirectToAction("Edit", new { id });
        }

        if (await CheckOrganizationPolicyComplianceAsync(existingOrganizationData, organization) is { } error)
        {
            TempData["Error"] = error.Message;

            return RedirectToAction("Edit", new { id });
        }

        var cohortResolution = await ResolveMigrationCohortAssignmentChangeAsync(organization, model);
        if (cohortResolution.ErrorMessage != null)
        {
            TempData["Error"] = cohortResolution.ErrorMessage;
            return RedirectToAction("Edit", new { id });
        }

        await HandlePotentialProviderSeatScalingAsync(
            existingOrganizationData,
            model);

        if (isProviderManaged && existingOrganizationData.UsePam)
        {
            TempData["Warning"] =
                "Privileged Access Management was turned off because organizations managed by a provider can't use it.";
        }

        await _organizationRepository.ReplaceAsync(organization);

        if (cohortResolution.ShouldWrite)
        {
            try
            {
                if (cohortResolution.AssignmentToReplace != null)
                {
                    await _organizationPlanMigrationCohortAssignmentRepository.DeleteAsync(cohortResolution.AssignmentToReplace);
                }
                if (cohortResolution.CohortToAssign != null)
                {
                    await _organizationPlanMigrationCohortAssignmentRepository.CreateAsync(
                        new OrganizationPlanMigrationCohortAssignment
                        {
                            OrganizationId = id,
                            CohortId = cohortResolution.CohortToAssign.Id,
                        });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to update migration cohort assignment for organization {OrganizationId}.",
                    id);
                TempData["Warning"] =
                    "Organization updated successfully, but the migration cohort assignment could not be saved. Reload this page and retry.";
            }
        }

        await _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(organization);

        if (existingOrganizationData.UseAutomaticUserConfirmation != organization.UseAutomaticUserConfirmation)
        {
            var eventType = organization.UseAutomaticUserConfirmation
                ? EventType.Organization_AutoConfirmEnabled_Portal
                : EventType.Organization_AutoConfirmDisabled_Portal;

            await _eventService.LogOrganizationEventAsync(organization, eventType, EventSystemUser.BitwardenPortal);
        }

        if (!existingOrganizationData.UseAutomaticUserConfirmation && organization.UseAutomaticUserConfirmation)
        {
            try
            {
                var emailsToNotify =
                    (await _organizationUserRepository.GetManyDetailsByOrganizationAsync_vNext(organization.Id))
                    .Where(x =>
                        (x.Type == OrganizationUserType.Admin
                         || x.Type == OrganizationUserType.Owner
                         || x.GetPermissions()?.ManageUsers == true)
                        && !string.IsNullOrWhiteSpace(x.Email))
                    .Select(x => x.Email)
                    .ToList();

                await _organizationAutoConfirmEnabledNotificationCommand.SendEmailAsync(
                    new OrganizationAutoConfirmEnabledNotificationRequest(organization, emailsToNotify));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send email notification to admins when organization auto-confirm was enabled.");
                TempData["Warning"] = "Organization updated successfully, but email notification to admins failed.";
            }
        }

        // Sync name/email changes to Stripe
        if (existingOrganizationData.Name != organization.Name || existingOrganizationData.BillingEmail != organization.BillingEmail)
        {
            try
            {
                await _organizationBillingService.UpdateOrganizationNameAndEmail(organization);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to update Stripe customer for organization {OrganizationId}. Database was updated successfully.",
                    organization.Id);
                TempData["Warning"] = "Organization updated successfully, but Stripe customer name/email synchronization failed.";
            }
        }

        // Clear any pending unpaid-lifecycle cancellation when re-enabling a billing-disabled organization
        if (!existingOrganizationData.Enabled && organization.Enabled)
        {
            try
            {
                await _subscriberService.ResumeFromUnpaidCancellationAsync(organization);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to clear pending unpaid cancellation for organization {OrganizationId} on re-enable.",
                    organization.Id);
                TempData["Warning"] = "Organization updated successfully, but clearing the pending Stripe cancellation failed.";
            }
        }

        // Schedule the unpaid-lifecycle cancellation when disabling an organization whose Stripe subscription
        // is unpaid but was never scheduled by the webhook handler.
        if (existingOrganizationData.Enabled && !organization.Enabled)
        {
            try
            {
                await _subscriberService.ScheduleUnpaidCancellationAsync(organization);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to schedule unpaid cancellation for organization {OrganizationId} on disable.",
                    organization.Id);
                TempData["Warning"] = "Organization updated successfully, but scheduling the Stripe cancellation failed.";
            }
        }

        return RedirectToAction("Edit", new { id });
    }

    private async Task<Error> CheckOrganizationPolicyComplianceAsync(Organization existingOrganizationData, Organization updatedOrganization)
    {
        if (!existingOrganizationData.UseAutomaticUserConfirmation && updatedOrganization.UseAutomaticUserConfirmation)
        {
            var validationResult = await _automaticUserConfirmationOrganizationPolicyComplianceHandler.IsOrganizationCompliantAsync(
                new AutomaticUserConfirmationOrganizationPolicyComplianceHandlerRequest(existingOrganizationData.Id));

            return validationResult.Match(error => error, _ => null);
        }

        return null;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission(Permission.Org_Delete)]
    public async Task<IActionResult> Delete(Guid id)
    {
        var organization = await _organizationRepository.GetByIdAsync(id);

        if (organization == null)
        {
            return RedirectToAction("Index");
        }

        if (organization.IsValidClient())
        {
            var provider = await _providerRepository.GetByOrganizationIdAsync(organization.Id);

            if (provider.IsBillable())
            {
                await _providerBillingService.ScaleSeats(
                    provider,
                    organization.PlanType,
                    -organization.Seats ?? 0);
            }
        }

        // Enqueue the event-log cleanup in the same transaction as the delete. This is an
        // established organization, so its events must be purged from storage for GDPR.
        await _organizationRepository.DeleteAndCreateDeleteTasksAsync(
            organization, [OrganizationDeleteTaskType.EventsCleanup]);
        await _organizationAbilityCacheService.DeleteOrganizationAbilityAsync(organization.Id);

        return RedirectToAction("Index");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequirePermission(Permission.Org_RequestDelete)]
    public async Task<IActionResult> DeleteInitiation(Guid id, OrganizationInitiateDeleteModel model)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = ModelState.GetErrorMessage();
        }
        else
        {
            try
            {
                var organization = await _organizationRepository.GetByIdAsync(id);
                if (organization != null)
                {
                    await _organizationInitiateDeleteCommand.InitiateDeleteAsync(organization, model.AdminEmail);
                    TempData["Success"] = "The request to initiate deletion of the organization has been sent.";
                }
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }
        }

        return RedirectToAction("Edit", new { id });
    }

    [HttpPost]
    public async Task<IActionResult> TriggerBillingSync(Guid id)
    {
        var organization = await _organizationRepository.GetByIdAsync(id);
        if (organization == null)
        {
            return RedirectToAction("Index");
        }
        var connection = (await _organizationConnectionRepository.GetEnabledByOrganizationIdTypeAsync(id, OrganizationConnectionType.CloudBillingSync)).FirstOrDefault();
        if (connection != null)
        {
            try
            {
                var config = connection.GetConfig<BillingSyncConfig>();
                await _syncSponsorshipsCommand.SyncOrganization(id, config.CloudOrganizationId, connection);
                TempData["ConnectionActivated"] = id;
                TempData["ConnectionError"] = null;
            }
            catch (Exception ex)
            {
                TempData["ConnectionError"] = ex.Message;
                _logger.LogWarning(ex, "Error while attempting to do billing sync for organization with id '{OrganizationId}'", id);
            }

            if (_globalSettings.SelfHosted)
            {
                return RedirectToAction("View", new { id });
            }
            else
            {
                return RedirectToAction("Edit", new { id });
            }
        }
        return RedirectToAction("Index");
    }

    [HttpPost]
    public async Task<IActionResult> ResendOwnerInvite(Guid id)
    {
        var organization = await _organizationRepository.GetByIdAsync(id);
        if (organization == null)
        {
            return RedirectToAction("Index");
        }

        var organizationUsers = await _organizationUserRepository.GetManyByOrganizationAsync(id, OrganizationUserType.Owner);
        foreach (var organizationUser in organizationUsers)
        {
            await _resendOrganizationInviteCommand.ResendInviteAsync(id, null, organizationUser.Id, true,
                EventSystemUser.BitwardenPortal);
        }

        return Json(null);
    }

    [HttpPost]
    [RequirePermission(Permission.Provider_Edit)]
    public async Task<IActionResult> UnlinkOrganizationFromProviderAsync(Guid id)
    {
        var organization = await _organizationRepository.GetByIdAsync(id);
        if (organization is null)
        {
            return RedirectToAction("Index");
        }

        var provider = await _providerRepository.GetByOrganizationIdAsync(id);
        if (provider is null)
        {
            return RedirectToAction("Edit", new { id });
        }

        var providerOrganization = await _providerOrganizationRepository.GetByOrganizationId(id);
        if (providerOrganization is null)
        {
            return RedirectToAction("Edit", new { id });
        }

        await _removeOrganizationFromProviderCommand.RemoveOrganizationFromProvider(
            provider,
            providerOrganization,
            organization);

        return Json(null);
    }

    // Form binding can surface "(Not assigned)" as either null or Guid.Empty; collapse them so
    // the diff against the current assignment and the GetByIdAsync lookup are not driven by
    // Guid.Empty as if it were a real cohort id.
    private static Guid? NormalizeCohortId(Guid? value) =>
        value is { } id && id != Guid.Empty ? id : null;

    private sealed record MigrationCohortAssignmentChange(
        OrganizationPlanMigrationCohortAssignment AssignmentToReplace,
        OrganizationPlanMigrationCohort CohortToAssign,
        bool ShouldWrite,
        string ErrorMessage)
    {
        public static MigrationCohortAssignmentChange NoChange { get; } = new(null, null, false, null);

        public static MigrationCohortAssignmentChange Error(string message) => new(null, null, false, message);
    }

    private async Task<MigrationCohortAssignmentChange> ResolveMigrationCohortAssignmentChangeAsync(
        Organization organization,
        OrganizationEditModel model)
    {
        if (!CanManagePlanMigrationCohortAssignment())
        {
            return MigrationCohortAssignmentChange.NoChange;
        }

        var submittedCohortId = NormalizeCohortId(model.MigrationCohortId);
        var assignmentToReplace =
            await _organizationPlanMigrationCohortAssignmentRepository.GetByOrganizationIdAsync(organization.Id);

        if (assignmentToReplace?.CohortId == submittedCohortId)
        {
            return MigrationCohortAssignmentChange.NoChange;
        }

        if (assignmentToReplace?.IsLocked() == true)
        {
            return MigrationCohortAssignmentChange.Error(
                "This organization's migration cohort is locked because its assignment has already entered the migration pipeline.");
        }

        OrganizationPlanMigrationCohort cohortToAssign = null;
        if (submittedCohortId.HasValue)
        {
            cohortToAssign =
                await _organizationPlanMigrationCohortRepository.GetByIdAsync(submittedCohortId.Value);
            if (cohortToAssign == null)
            {
                return MigrationCohortAssignmentChange.Error("The selected migration cohort no longer exists.");
            }

            if (cohortToAssign.MigrationPathId.HasValue)
            {
                var path = MigrationPaths.FromId(cohortToAssign.MigrationPathId.Value);
                if (path == null || path.FromPlan != organization.PlanType)
                {
                    return MigrationCohortAssignmentChange.Error(
                        "The selected migration cohort is not compatible with this organization's plan.");
                }
            }
        }

        return new MigrationCohortAssignmentChange(assignmentToReplace, cohortToAssign, true, null);
    }

    private static string ValidatePrivilegedControls(
        Organization organization,
        Bit.Core.Models.StaticStore.Plan plan,
        int occupiedPamSeats)
    {
        if (!organization.UsePam)
        {
            return null;
        }

        if (!plan.SupportsPrivilegedControls)
        {
            return "Plan does not support Privileged Access Management";
        }

        if (organization.PamSeats is null or < 1)
        {
            return "Privileged Access Management seats must be at least 1";
        }

        if (organization.PamSeats < occupiedPamSeats)
        {
            return $"Privileged Access Management seats can't be lower than the {occupiedPamSeats} members who have access";
        }

        if (organization.PamSeats > organization.Seats)
        {
            return "You cannot have more Privileged Controls seats than Password Manager seats. " +
                   $"This organization has {organization.PamSeats} Privileged Controls seats and {organization.Seats} Password Manager seats.";
        }

        return null;
    }

    private void UpdatePrivilegedControls(Organization organization, OrganizationEditModel model, bool isProviderManaged)
    {
        // Organizations managed by a provider can't use Privileged Access Management, so a save turns it off.
        if (isProviderManaged)
        {
            organization.UsePam = false;
            organization.PamSeats = null;
            organization.MaxAutoscalePamSeats = null;
            return;
        }

        organization.UsePam = model.UsePam;

        // Autoscaling is self-serve, so the Admin Portal never stores a limit.
        organization.MaxAutoscalePamSeats = null;

        // Turning it off keeps the seat count, so it's still there if it's turned back on.
        if (!model.UsePam)
        {
            return;
        }

        organization.PamSeats = model.PamSeats;
    }

    private void UpdateOrganization(Organization organization, OrganizationEditModel model, bool isProviderManaged)
    {
        if (_accessControlService.UserHasPermission(Permission.Org_Name_Edit))
        {
            organization.Name = WebUtility.HtmlEncode(model.Name);
        }

        if (_accessControlService.UserHasPermission(Permission.Org_CheckEnabledBox))
        {
            organization.Enabled = model.Enabled;
        }

        if (_accessControlService.UserHasPermission(Permission.Org_Plan_Edit))
        {
            organization.PlanType = model.PlanType.Value;
            organization.Plan = model.Plan;
            organization.Seats = model.Seats;
            organization.MaxAutoscaleSeats = model.MaxAutoscaleSeats;
            organization.MaxCollections = model.MaxCollections;
            organization.MaxStorageGb = model.MaxStorageGb;

            //features
            organization.SelfHost = model.SelfHost;
            organization.Use2fa = model.Use2fa;
            organization.UseApi = model.UseApi;
            organization.UseGroups = model.UseGroups;
            organization.UsePolicies = model.UsePolicies;
            organization.UseSso = model.UseSso;
            organization.UseKeyConnector = model.UseKeyConnector;
            organization.UseScim = model.UseScim;
            organization.UseDirectory = model.UseDirectory;
            organization.UseEvents = model.UseEvents;
            organization.UseResetPassword = model.UseResetPassword;
            organization.UseCustomPermissions = model.UseCustomPermissions;
            organization.UseTotp = model.UseTotp;
            organization.UsersGetPremium = model.UsersGetPremium;
            organization.UseSecretsManager = model.UseSecretsManager;
            organization.UseRiskInsights = model.UseRiskInsights;
            organization.UseOrganizationDomains = model.UseOrganizationDomains;
            organization.UseAdminSponsoredFamilies = model.UseAdminSponsoredFamilies;
            organization.UseAutomaticUserConfirmation = model.UseAutomaticUserConfirmation;
            organization.UseDisableSmAdsForUsers = model.UseDisableSmAdsForUsers;
            organization.UsePhishingBlocker = model.UsePhishingBlocker;
            organization.UseMyItems = model.UseMyItems;
            organization.UseInviteLinks = model.UseInviteLinks;

            //secrets
            organization.SmSeats = model.SmSeats;
            organization.MaxAutoscaleSmSeats = model.MaxAutoscaleSmSeats;
            organization.SmServiceAccounts = model.SmServiceAccounts;
            organization.MaxAutoscaleSmServiceAccounts = model.MaxAutoscaleSmServiceAccounts;

            UpdatePrivilegedControls(organization, model, isProviderManaged);
        }

        if (_accessControlService.UserHasPermission(Permission.Org_Licensing_Edit))
        {
            organization.LicenseKey = model.LicenseKey;
            organization.ExpirationDate = model.ExpirationDate;
        }

        if (_accessControlService.UserHasPermission(Permission.Org_Billing_Edit))
        {
            organization.BillingEmail = model.BillingEmail?.ToLowerInvariant()?.Trim();
            organization.Gateway = model.Gateway;
            organization.GatewayCustomerId = model.GatewayCustomerId;
            organization.GatewaySubscriptionId = model.GatewaySubscriptionId;
            organization.ExemptFromBillingAutomation = model.ExemptFromBillingAutomation;
        }
    }

    private async Task HandlePotentialProviderSeatScalingAsync(
        Organization organization,
        OrganizationEditModel update)
    {
        var provider = await _providerRepository.GetByOrganizationIdAsync(organization.Id);

        // No scaling required
        if (provider is not { Type: ProviderType.Msp, Status: ProviderStatusType.Billable } ||
            organization is not { Status: OrganizationStatusType.Managed } ||
            !organization.Seats.HasValue ||
            update is { Seats: null, PlanType: null } ||
            update is { PlanType: not PlanType.TeamsMonthly and not PlanType.EnterpriseMonthly } ||
            (PlanTypesMatch() && SeatsMatch()))
        {
            return;
        }

        // Only scale the plan
        if (!PlanTypesMatch() && SeatsMatch())
        {
            await _providerBillingService.ScaleSeats(provider, organization.PlanType, -organization.Seats.Value);
            await _providerBillingService.ScaleSeats(provider, update.PlanType!.Value, organization.Seats.Value);
        }
        // Only scale the seats
        else if (PlanTypesMatch() && !SeatsMatch())
        {
            var seatAdjustment = update.Seats!.Value - organization.Seats.Value;
            await _providerBillingService.ScaleSeats(provider, organization.PlanType, seatAdjustment);
        }
        // Scale both
        else if (!PlanTypesMatch() && !SeatsMatch())
        {
            var seatAdjustment = update.Seats!.Value - organization.Seats.Value;
            var planTypeAdjustment = organization.Seats.Value;
            var totalAdjustment = seatAdjustment + planTypeAdjustment;

            await _providerBillingService.ScaleSeats(provider, organization.PlanType, -organization.Seats.Value);
            await _providerBillingService.ScaleSeats(provider, update.PlanType!.Value, totalAdjustment);
        }

        return;

        bool PlanTypesMatch()
            => update.PlanType.HasValue && update.PlanType.Value == organization.PlanType;

        bool SeatsMatch()
            => update.Seats.HasValue && update.Seats.Value == organization.Seats;
    }
}
