# Subscriptions.Organization

Feature-tier library exposing the organization subscription HTTP surface — the endpoints an
organization admin hits to preview and manage their organization's subscription, and the endpoint a
user hits to preview buying a new organization.

See [LIBRARY.md](../LIBRARY.md) for the shape all libraries under `src/Libraries/` follow.

## Public surface

`AddOrganizationSubscriptions()` registers the group's services — a scoped handler class per endpoint
(`GetOrganizationSubscriptionPreviewHandler`, `PreviewOrganizationPlanChangeHandler`, `PreviewOrganizationRestartHandler`, `PreviewOrganizationSubscriptionPurchaseHandler`, `PurchasePrivilegedControlsHandler`, `ChangePrivilegedControlsSeatsHandler`, `RemovePrivilegedControlsHandler`), each depending
on `IOrganizationRepository` (or `IUserService` for purchase previews) and the query or command it runs (the three Privileged Controls handlers also depend on
the shared trial query `IIsOnPrivilegedControlsSalesInitiatedTrialQuery`, and `PurchasePrivilegedControlsHandler` on
`IPricingClient` for its plan check); the plan-change command
(`IPreviewOrganizationPlanChangeCommand`), the restart preview command (`IPreviewOrganizationRestartCommand`), the first Privileged Controls purchase command
(`IAddPrivilegedControlsToExistingSubscriptionCommand`), the Privileged Controls seat change command
(`IChangePrivilegedControlsSeatsCommand`), the Privileged Controls removal command
(`IRemovePrivilegedControlsCommand`), the Privileged Controls autoscale command
(`IAutoscalePrivilegedControlsSeatsCommand`), and the purchase query (`IPreviewOrganizationSubscriptionPurchaseQuery`); the `StandaloneOrganizationOwnerRequirementHandler`
authorization handler; and the `Bit.Invoicing` library they depend on. One handler class per endpoint
avoids a shared handler that accumulates a dependency per route.

It also registers the implementation of `IPrivilegedControlsSeatChangeSetFactory`. The interface lives in
`Core` so Admin Console operations, which `Core` cannot reference this library to reach, can inject it; the
implementation stays internal here. `IAutoscalePrivilegedControlsSeatsCommand` and its
`AutoscalePrivilegedControlsSeatsResult` follow the same split: they live in `Core` so hosts and Admin Console
operations can resolve the command, and this library implements it.
`IRevertPrivilegedControlsSeatsCommand`, `IReservePrivilegedControlsSeatsCommand`, and
`ISendPrivilegedControlsSeatNeededEmailCommand` follow the same split: their contracts live in `Core` and this
library implements them. A host that resolves any of these commands without mapping the endpoints calls
`AddPrivilegedControlsSeatAutoscaling()`, which registers the reserve, autoscale, revert, and seat-needed email
commands, the seat reservation validation query, the trial query, and the seat change set factory.
`AddOrganizationSubscriptions()` calls it, so the Api host needs only that one.

`MapOrganizationSubscriptionEndpoints()` attaches the group's cross-cutting chain and maps its
endpoints to an empty group; the host owns the route prefix and mounts it at
`/organizations/{organizationId:guid}/billing/subscription`. The chain applies the
`OrganizationSubscriptions` tag, the `internal` group name (keeps these endpoints out of the public
API spec), the authenticated `Application` policy, the `OrganizationBillingRequirement`, basic
exception handling (from `Bit.ExceptionHandling`), `RequirePaymentProcessorEndpointFilter` (from `Core`; it sits inside the basic exception handling and answers
400 `Not available without a payment processor.` before the handler runs when the deployment has no payment
processor, `globalSettings:billing:hasPaymentProcessor=false`), `StripeCardErrorEndpointFilter` (turns a declined
card into a 400 carrying Stripe's message; it sits inside the basic exception handling, which does not
handle Stripe errors and would answer a declined card with a 500, so every charging endpoint added to
the group gets the mapping), and a `Cache-Control: no-store` filter (the responses are per-organization
billing data, never cached). The group carries no feature gate, so a flag for one kind of endpoint never
gates another: each endpoint declares its own. The Privileged Controls purchase endpoint requires
`PM39883_Pam_Billing_Support`.

`MapOrganizationSubscriptionPurchaseEndpoints()` attaches a second group, which the host mounts at
`/organizations/billing/subscription`. Its chain applies the `OrganizationSubscriptions` tag, the
`internal` group name, the `Application` policy, basic exception handling, the
`RequirePaymentProcessorEndpointFilter` guard, and an endpoint filter that sends `Cache-Control: no-store`. It has no `OrganizationBillingRequirement` and no organization id in its route, because the caller
is buying an organization and doesn't have one yet. It lives here rather than in
`Subscriptions.User` because libraries group endpoints by what they operate on, not by who calls
them.

`MapOrganizationPrivilegedControlsEndpoints()` attaches a third group, mounted at the same
`/organizations/{organizationId:guid}/billing/subscription` prefix. It shares the organization-scoped chain
(`OrganizationScopedEndpointGroup.MapOrganizationScopedGroup()`, payment processor guard included) and gates the whole group on
`FeatureFlagKeys.PM39883_Pam_Billing_Support`. It maps the Privileged Controls seat change and removal endpoints; the Privileged
Controls purchase endpoint is in the organization-scoped subscription group above, carrying the same flag on the
endpoint itself. Like the other subscription groups, the host maps it on cloud only.

### Authorization

The organization-scoped group authorizes **every** endpoint — the `Application` policy plus
`OrganizationBillingRequirement` — so handlers never repeat the access check.
`OrganizationBillingRequirement` is an `IOrganizationRequirement` from the `OrganizationAuthorization`
library, enforced via `AuthorizeAttribute<OrganizationBillingRequirement>`. It admits organization
Owners and confirmed provider users managing the organization; Admin and Custom are excluded.

Individual endpoints may narrow this baseline further. The `preview`, `plan-change/preview`, and `privileged-controls/purchase` endpoints additionally require
`StandaloneOrganizationOwnerRequirement`, so they admit **only** an Owner of a standalone organization:
an owner of a provider-managed (MSP, reseller, or business unit) organization, and a confirmed provider user, are both
denied. This is deliberately stricter than legacy `ICurrentContext.EditSubscription`, which still admits
a provider user for a provider-managed organization; provider-managed billing is administered through the
provider surface, so none of the organization's users reach these endpoints here.

The Privileged Controls endpoints (`PUT .../privileged-controls` and `DELETE .../privileged-controls`) also require `StandaloneOrganizationOwnerRequirement`.
The Admin Portal rejects Privileged Controls on provider-managed organizations, so this locks out no real customer.

`restart/preview` does not narrow the baseline. It previews the existing restart endpoint
(`POST organizations/{id}/billing/vnext/subscription/restart`), whose `ManageOrganizationBillingRequirement` admits the same
Owners and confirmed provider users, so anyone who can restart can see what restart will charge.

### Endpoints

| Route | Handler | Returns |
| --- | --- | --- |
| `GET .../preview` | `GetOrganizationSubscriptionPreviewHandler` | `SubscriptionPreview` |
| `POST .../plan-change/preview` | `PreviewOrganizationPlanChangeHandler` | `InvoicePreview` |
| `POST .../restart/preview` | `PreviewOrganizationRestartHandler` | `InvoicePreview` |
| `POST /organizations/billing/subscription/purchase/preview` | `PreviewOrganizationSubscriptionPurchaseHandler` | `InvoicePreview` |
| `POST .../privileged-controls/purchase` | `PurchasePrivilegedControlsHandler` | `204 No Content` |
| `PUT .../privileged-controls` | `ChangePrivilegedControlsSeatsHandler` | 204 No Content |
| `DELETE .../privileged-controls` | `RemovePrivilegedControlsHandler` | 204 No Content |

GET endpoints are named `Get…` and POST previews are named `Preview…`, and the same prefix carries
down through the handler, query, and request. The purchase endpoint changes the subscription, so it is
named `Purchase…`. Mutation endpoints and their handlers take their command's name, such
as `ChangePrivilegedControlsSeats` for `IChangePrivilegedControlsSeatsCommand`.

Each handler resolves the organization via `IOrganizationRepository` (404 if missing).
`GetOrganizationSubscriptionPreviewHandler` runs `Bit.Invoicing`'s `IGetSubscriptionPreviewQuery` and
returns the resulting `SubscriptionPreview`. `PreviewOrganizationPlanChangeHandler` runs this library's
`IPreviewOrganizationPlanChangeCommand`, which reads the subscription through `IStripeAdapter`, composes
the plan change, and hands the finished `InvoiceCreatePreviewOptions` to `Bit.Invoicing`'s
`IInvoicePreviewService`. It prorates the change against the live subscription — matching the real
upgrade, which invoices the change immediately — or previews the new plan at full price for a Free org
with no subscription.

### Organization purchase preview

The purchase preview is a `POST` even though it changes nothing. Its request is a nested body, and
it can carry a tax ID, which a query string would expose to access logs, request telemetry, and
proxies. The handler resolves the caller via `IUserService` (401 if none) and runs
`IPreviewOrganizationSubscriptionPurchaseQuery`. The query validates the request before any I/O and
rejects problems with a 400 keyed by the field's path, such as `Purchase.PasswordManager.Seats`.
`tier` and `cadence` are required for every tier, Families included, because a missing enum would
otherwise bind to its zero value. The query then previews a new subscription with automatic tax and
no customer or subscription, so the preview reflects no existing customer balance or discount.

A sponsored Families purchase sends the Families-for-Enterprise sponsored price at quantity 1 in
place of the Families package, plus the Families storage price when storage is requested, because
redemption keeps the storage add-on. It sends no coupons. Standalone Secrets Manager always applies
the `sm-standalone` coupon and ignores the request's coupons, while still billing storage and
service accounts, matching what subscription creation bills. Outside sponsorship, Families bills one
package at quantity 1 regardless of `seats`, matching subscription creation, and Teams and
Enterprise bill their seat price at `seats`. Coupons apply only to Families and are all-or-nothing:
they apply only when `ISubscriptionDiscountService` finds every one eligible for the Families
discount tier, and otherwise they are dropped silently.

Privileged Controls is Enterprise-only and gated by `pm-39883-pam-billing-support`. With the flag
off the `PrivilegedControls` selection is ignored entirely — no line and no error. With it on, the
query rejects Privileged Controls on a non-Enterprise tier, alongside a standalone Secrets Manager
trial, with seats outside 1–100,000, or with more seats than Password Manager — each a 400 keyed to
`Purchase.PrivilegedControls` — and otherwise bills the requested seats at the Privileged Controls
seat price, matching what subscription creation bills.

The Stripe tax ID type is derived with `ITaxService`. If it can't be derived, the query falls back
to the client's code and logs a warning naming only the country and that code, never the tax ID
value. A missing seats line or a plan the pricing service doesn't have is a catalog fault the user
can't fix and returns a 409.

### Organization plan-change preview

Its request is a JSON body: `tier` and `cadence` (the target plan, as their `EnumMember` string values,
e.g. `enterprise`/`monthly`) and a `billingAddress` (`country`, `postalCode`, and an optional tax id).
The address is passed to Stripe via `CustomerDetails` so tax can be estimated without a stored customer —
a Free org has none until it adds a payment method. The tax id sent in the request, or the customer's
on-file tax id when the request omits one, is forwarded so a VAT-registered business is quoted the tax it
will actually be charged. Its Stripe tax-id type is derived from the value with `ITaxService`, falling
back to the submitted code when it can't be derived. A trialing subscription is previewed as a purchase
of the target plan against the organization's customer, with no `subscription` set, so the preview works
whether or not a payment method is on file and returns what the subscriber pays once the trial converts.
The subscription's own coupons are passed explicitly, or the customer's coupon when the subscription has
none. Active and `past_due` subscriptions get the prorated plan-change preview. It returns the resulting
`InvoicePreview` cart.

A missing or unrecognized `tier`/`cadence` fails JSON binding with a 400 before the command runs. The
command validates the rest itself. Caller-fixable problems are **400s**: the `premium` tier, Families on
a monthly cadence, a move to the same tier (including a cadence-only change) unless the subscription is
`trialing`, in which case it is allowed ([the trialing behavior above](#organization-plan-change-preview)), a downgrade, a plan without
Secrets Manager support for an SM-enabled org, an invalid billing address, or a tax location or tax id
Stripe rejects. The same-tier check runs after the subscription lookup and status check, so a same-tier
request on a subscription that can't be previewed gets the 409 below, not a 400. Data or Stripe state the
caller cannot influence is logged with the organization id and surfaced as a **409**: a paid org with no
subscription, a subscription Stripe no longer has, a subscription in a status other than `trialing`,
`active`, or `past_due`, a subscription whose line items don't match the current plan, or a missing
seat count. A missing organization is a **404**. These map from the `BadRequestException`,
`ConflictException`, and `NotFoundException` types in `Bit.ExceptionHandling`.

### Organization restart preview

Previews what restarting a canceled subscription will charge. Its request is a JSON body with only a
`billingAddress` (`country`, `postalCode`, and an optional tax id). Restart takes its plan and quantities
from the canceled subscription, not from user input, so the preview doesn't accept them either. The
command reads the subscription through `ISubscriberService` and resolves the plan and line items with
Core's `IGetOrganizationRestartQuery`, the same query `RestartSubscriptionCommand` uses. That way the
preview can't diverge from what restart creates: the organization's plan (or the enabled plan for the same
tier and cadence when it's disabled), with quantities copied from the canceled subscription.

It previews a new subscription with no `Subscription` (so nothing prorates), no explicit currency (Stripe
uses the customer's), and `classic` billing mode, matching restart's create options. Which tax ids the
preview uses has to match what restart leaves on the customer. Stripe falls back to the customer's on-file
tax ids when `customer_details.tax_ids` is omitted and rejects an empty list, so there are three cases:

- **Families:** restart keeps the customer's tax ids, so the preview ignores the request's tax id and runs
  against the canceled subscription's customer, using the ones on file.
- **Business with no tax id in the request, and tax ids on file:** restart deletes the customer's tax ids,
  so the preview leaves `customer` off and copies what Stripe would have read from it: `tax_exempt` and the
  customer's coupon (as `discounts`). Stripe applies no balance to a preview without a customer, so the
  command applies it with Stripe's rule: `StartingBalance` carries a credit and
  `AmountDue = max(0, Total + balance)`. `tax_exempt` and `discounts` are assigned only on this path,
  because Stripe.net sends either one as an empty value when it is assigned `null`, and Stripe reads an
  empty value as clearing the customer's setting.
- **Every other business request:** the preview runs against the customer and sends the request's tax id
  when there is one, which overrides the ones on file. The customer's balance carries through to the cart.

A missing subscription, or one in any status other than `canceled` or `incomplete_expired`, is a **400** with restart's own message
("Cannot restart a subscription that has not ended."), as are an invalid billing address and a tax
location or tax id Stripe rejects. A plan the pricing service doesn't have, or a canceled subscription with
no Password Manager line item, is a **409**. A missing organization is a **404**.

### Privileged Controls purchase

Its request is a JSON body: `seats` (required) and an optional `maxAutoscaleSeats`. Both must be between 1
and `PlanConstants.MaxPurchasableQuantity`, declared with `[Range]` attributes on the request. `seats` is
nullable with a `[Required]` attribute carrying the same message as its range, so an omitted value reaches
validation instead of failing binding with an empty body. A missing or out-of-range value is rejected with
a 400 before the handler runs. The endpoint's `RequestValidationEndpointFilter`
runs the attributes and throws a `BadRequestException` carrying the model state, so the group's basic
exception handling answers with the same `ErrorResponseModel` body, `validationErrors` keyed by property,
that MVC controllers return for invalid model state. `PurchasePrivilegedControlsHandler` gates the call
to `IAddPrivilegedControlsToExistingSubscriptionCommand`, which does the purchase. The handler checks, in
order: the organization exists (404); it is not on a sales-initiated trial (400, sent to a customer service
representative); its plan is an Enterprise plan that supports Privileged Controls (400); and it has a
subscription (400). The trial check runs first because a trial organization may have no Stripe
subscription, which the later checks would otherwise report. The handler does not check for a payment
method: an invoiced customer may legitimately have none, and a missing one on an automatically charged
subscription fails at the charge, in Stripe, with no extra lookups. Trial detection is
`IIsOnPrivilegedControlsSalesInitiatedTrialQuery`, shared with the seat change and removal endpoints, so the subscription is read
from Stripe under the same conditions and a subscription id Stripe no longer has is the same 409.

The command rejects more seats than Password Manager seats, an autoscale limit below the seat count, and an
autoscale limit above the Password Manager autoscale limit with a `BadRequestException` that passes
through the handler unchanged. A Stripe card error from the charge is mapped by the group's
`StripeCardErrorEndpointFilter`, not by the handler.

### Privileged Controls seat change

`PUT .../privileged-controls` changes the organization's Privileged Controls seats by a number to add or remove, rather
than a new total, and sets the autoscale limit. Its body, `PrivilegedControlsSeatsRequest`, carries `seatAdjustment`
(seats to add, negative to remove; null or omitted leaves the count unchanged) and `maxAutoscaleSeats` (null for no
limit). The handler adds the adjustment to the seats the organization holds when the request arrives, not the count the
client last saw, so a client working from a stale count cannot undo a concurrent autoscale or another owner's change; a
limit-only request sends an adjustment of 0 and never reaches Stripe. The handler adds no other validation of its own:
the command and `PrivilegedControlsSeatChangeSetFactory` own every seat rule and reject the resulting total with their
own messages.

The handler resolves the organization (404), runs `IIsOnPrivilegedControlsSalesInitiatedTrialQuery`, and rejects a
sales-initiated trial with a 400 ("Work with your customer service representative to change your Privileged Controls
seats.") before calling `IChangePrivilegedControlsSeatsCommand`. The query reads the Stripe subscription through
`IStripeAdapter` only when the plan supports Privileged Controls, Privileged Controls is on, and a subscription id
exists. No subscription id counts as a trial; a subscription id Stripe no longer has is logged with the organization
and subscription ids and returned as a 409, the same as the plan-change preview.

**The command does not detect sales-initiated trials.** Admin trial controls save Privileged Controls on with seats but
no Stripe line, so a trial organization passes the command's checks and fails inside Stripe. The guard sits in the
handler rather than the command so the command ships as merged under PM-40116; this handler is its only caller today,
and any new caller must run the trial query first. The cost is one extra Stripe read per call.

| Condition | Status |
| --- | --- |
| `seatAdjustment` not an integer | 400 (binding) |
| Not an Owner of a standalone organization | 403 |
| `PM39883_Pam_Billing_Support` off | 404 |
| Organization not found (an unknown id normally fails authorization first, as 403) | 404 |
| Sales-initiated trial, including no subscription id, or no seats saved with no seat line | 400, trial message above |
| Subscription id no longer in Stripe | 409, logged with the organization and subscription ids |
| Plan not in the pricing service | 404 (pricing client), the same as the subscription response |
| Privileged Controls off, `maxAutoscaleSeats` below the resulting seat total, or `maxAutoscaleSeats` above the Password Manager autoscale limit | 400 (command) |
| Plan without Privileged Controls, fewer than one seat, a resulting total above the Password Manager seat count, or a decrease below occupied seats | 400 (factory) |
| Hand-made subscription schedule attached, with `PM41286_BlockSelfServeOnManualSchedules` on | 400, contact-support message (command on a limit-only change, otherwise subscription update) |
| Subscription not `trialing`, `active`, or `past_due`, or a Stripe input error | 400 (subscription update) |
| Subscription schedule with no updatable phase, or another conflict inside the update | 409 (subscription update) |
| Unmapped Stripe or unexpected error | 500 |

There is no preview: the client shows the full-period price from the plan's `PrivilegedControls.SeatPrice`, and
Stripe prorates the change when it is committed. Success returns 204 and the client reloads the subscription.

### Privileged Controls removal

`DELETE .../privileged-controls` removes Privileged Controls from the organization's subscription. It takes no body.
The handler resolves the organization (404) and returns 204 without doing anything when Privileged Controls is already
off, so a repeated call after a successful removal is a no-op rather than an error. Otherwise it runs in the same order as the seat change: it runs
`IIsOnPrivilegedControlsSalesInitiatedTrialQuery`, and rejects a sales-initiated trial with a 400 ("Work with your
customer service representative to remove Privileged Controls.") before calling `IRemovePrivilegedControlsCommand`.
**The removal command does not detect sales-initiated trials either**, so any new caller must run the trial query first.

The command removes the seat line with `always_invoice`, so the customer is credited immediately. It turns `UsePam`
off and clears `PamSeats` and `MaxAutoscalePamSeats`, and leaves each member's individual access flag as it is. The
trial check costs one extra Stripe read per call, the same as the seat change.

| Condition | Status |
| --- | --- |
| Not an Owner of a standalone organization | 403 |
| `PM39883_Pam_Billing_Support` off | 404 |
| Organization not found (an unknown id normally fails authorization first, as 403) | 404 |
| Sales-initiated trial, including no subscription id | 400, trial message above |
| Subscription id no longer in Stripe | 409, logged with the organization and subscription ids |
| Plan not in the pricing service | 404 (pricing client), the same as the subscription response |
| Privileged Controls already off | 204, nothing changes |
| Privileged Controls on with no seats and a seat line in Stripe | 400 (command) |
| Privileged Controls on for a plan that doesn't support it | 409 (command), logged with the organization id and plan type |
| Hand-made subscription schedule attached, with `PM41286_BlockSelfServeOnManualSchedules` on | 400, contact-support message (subscription update) |
| Subscription not `trialing`, `active`, or `past_due`, or a Stripe input error | 400 (subscription update) |
| Subscription schedule with no updatable phase, or another conflict inside the update | 409 (subscription update) |
| Unmapped Stripe or unexpected error | 500 |

Success returns 204 and the client reloads the subscription.

## Stripe boundary

This library **reads** Stripe data directly through `IStripeAdapter` (fetching the organization's
subscription and its customer's tax ids while building a plan-change preview, and the subscription's
seat lines for the Privileged Controls trial query). That is allowed for now;
the ideal end state is that these Stripe calls happen in a lower-level library instead. Until that
library exists, customer-specific read logic lives here. The final preview call — turning the composed
`InvoiceCreatePreviewOptions` into an `InvoicePreview` — still goes through `Bit.Invoicing`'s
`IInvoicePreviewService`.

## Core debt

This library depends on `Core` as a documented deviation from the rule restricting Libraries from referencing Core, per ADR-0032:

| From Core | Used for |
| --- | --- |
| `Policies.Application` (`Bit.Core.Auth.Identity`) | Requiring the standard user authorization policy on the group |
| `RequirePaymentProcessorEndpointFilter` (`Bit.Core.Billing.Filters`) | Refusing every endpoint in all three groups with a 400 when the deployment has no payment processor |
| `FeatureFlagKeys` (`Bit.Core`) | Gating the Privileged Controls group, the Privileged Controls purchase endpoint, and cloud Privileged Controls seat reservations on `PM39883_Pam_Billing_Support` |
| `BillingExtensions.IsOnPrivilegedControlsSalesInitiatedTrial`, `PrivilegedControlsAutoscaleLimitFits`, `SubscriptionExtensions.HasPrivilegedControlsSeats` (`Bit.Core.Billing.Extensions`) | The trial definition shared with the Api subscription response, the autoscale-limit rule shared with `OrganizationService` and the Admin Portal, and detecting the Stripe Privileged Controls seat line |
| `IOrganizationRepository` (`Bit.Core.Repositories`) | Resolving the organization the preview is for |
| `Organization` (`Bit.Core.AdminConsole.Entities`) | The subscriber passed to the preview query; the entity the Privileged Controls command and factory read and update |
| `CurrentContextOrganization` (`Bit.Core.Context`), `OrganizationUserType` (`Bit.Core.Enums`) | Evaluating the org-billing requirement (Owner vs. confirmed provider user) |
| `IProviderOrganizationRepository` (`Bit.Core.AdminConsole.Repositories`) | The provider-managed-organization check behind `StandaloneOrganizationOwnerRequirement` |
| `IUserService`, `User` (`Bit.Core.Services`, `Bit.Core.Entities`) | Resolving the purchase preview's caller |
| `IStripeAdapter` (`Bit.Core.Billing.Services`) | Reading the organization's subscription (and its customer's tax ids) for the plan-change preview, and its subscription for the Privileged Controls trial query |
| `ISubscriberService` (`Bit.Core.Billing.Services`) | Reading the organization's canceled subscription for the restart preview, and its customer (with tax ids, `tax_exempt`, discount, and balance) for a business restart with no tax id in the request |
| `IGetOrganizationRestartQuery`, `OrganizationRestart` (`Bit.Core.Billing.Subscriptions.Queries`, `Bit.Core.Billing.Subscriptions.Models`) | Resolving the restart preview's plan and line items with the same query restart uses |
| `PlanConstants` (`Bit.Core.Billing.Constants`) | The most of any one purchasable item that can be bought at once, for the purchase preview's checks and the Privileged Controls purchase request's ranges |
| `IPricingClient` (`Bit.Core.Billing.Pricing`), `Plan` (`Bit.Core.Models.StaticStore`) | Resolving the current and target plans' Stripe price ids and seat/flat shape; reading a plan's Privileged Controls support |
| `OrganizationSubscriptionChangeSet` (`Bit.Core.Billing.Organizations.Models`) | Composing the plan change the same way the real upgrade does, then translating it into preview line items; building the Privileged Controls seat change and removing the seat line |
| `IUpdateOrganizationSubscriptionCommand` (`Bit.Core.Billing.Organizations.Commands`), `BillingCommandResult` (`Bit.Core.Billing.Commands`) | Applying each Privileged Controls change (first purchase, seat change, autoscale, removal) to the subscription, and surfacing a failed update's message to the client through `GetValueOrThrowHttpException` |
| `ISubscriptionChangesBlockedQuery` (`Bit.Core.Billing.Subscriptions.Schedules`), `SubscriptionChangesBlockedErrors` (`Bit.Core.Billing.Organizations`) | Refusing a limit-only Privileged Controls seat change when a hand-made schedule is attached; a change that reaches Stripe is refused inside `IUpdateOrganizationSubscriptionCommand` instead |
| `IPrivilegedControlsSeatChangeSetFactory` (`Bit.Core.Billing.Organizations.Helpers`) | The factory contract Core owns so Admin Console can inject it; this library implements it |
| `IAutoscalePrivilegedControlsSeatsCommand` (`Bit.Core.Billing.Organizations.Commands`), `AutoscalePrivilegedControlsSeatsResult` (`Bit.Core.Billing.Organizations.Models`) | The autoscale command contract and its result, which Core owns so hosts and Admin Console can resolve the command; this library implements it |
| `IRevertPrivilegedControlsSeatsCommand` (`Bit.Core.Billing.Organizations.Commands`) | The contract for handing back autoscaled Privileged Controls seats, which Core owns so Admin Console can undo a reservation when the rest of an action fails; this library implements it |
| `IReservePrivilegedControlsSeatsCommand`, `ISendPrivilegedControlsSeatNeededEmailCommand` (`Bit.Core.Billing.Organizations.Commands`), `PrivilegedControlsSeatReservationResult` (`Bit.Core.Billing.Organizations.Models`) | The reserve and seat-needed email command contracts and the reservation result, which Core owns so Admin Console member actions can reserve seats before granting access and email Owners when a joining member is left without one; this library implements them |
| `IValidatePrivilegedControlsSeatReservationQuery` (`Bit.Core.Billing.Organizations.Queries`) | The check-only counterpart of the reserve command, which Core owns so Admin Console member actions can learn whether Privileged Controls seats can be reserved before they buy Password Manager seats; it returns the error a reservation would fail with, or null, and changes nothing; this library implements it |
| `PrivilegedControlsSeatLimitReachedError`, `CannotAutoscalePrivilegedControlsSeatsOnSelfHostError`, `NotEnoughPrivilegedControlsSeatsError`, `PrivilegedControlsSeatExpansionFailedError`, `PrivilegedControlsSeatReservationUnexpectedError` (`Bit.Core.Billing.Organizations`), `PrivilegedControlsSeatsMustNotExceedPasswordManagerSeatsError` (`Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers`), `Error` (`Bit.Core.AdminConsole.Utilities.v2`) | The errors a reservation returns, which Admin Console member actions pass straight to the client |
| `ICountNewPamSeatsRequiredQuery` (`Bit.Core.Billing.Organizations.Queries`) | Checking an organization has the Privileged Controls seats a reservation needs where the seat count is a hard limit: on self-hosted, and on cloud with `PM39883_Pam_Billing_Support` off |
| `IGlobalSettings` (`Bit.Core.Settings`), `CoreHelpers` (`Bit.Core.Utilities`) | Building the Owner email links and preventing auto-linking in email content |
| `IReplaceOrganizationAndUpdateCacheCommand` (`Bit.Core.AdminConsole.OrganizationFeatures.Organizations.Interfaces`) | Saving the organization's Privileged Controls seats and flags after the first purchase, a seat change, an autoscale, a revert, or removal |
| `IOrganizationUserRepository` (`Bit.Core.Repositories`) | Counting the Privileged Controls seats in use before a seat decrease and before an autoscale; finding the Owners to email when the autoscale limit is reached or a joining member needs a seat |
| `IMailer` (`Bit.Core.Platform.Mail.Mailer`), `PrivilegedControlsSeatLimitReachedMail`, `PrivilegedControlsSeatNeededMail` (`Bit.Core.Billing.Models.Mail.Mailer`) | Sending the Owners the Privileged Controls autoscale limit reached email, and the email about a joining member who needs a seat |
| `ISubscriptionDiscountService`, `DiscountTierType` (`Bit.Core.Billing.Services`, `Bit.Core.Billing.Enums`) | Eligibility-checking Families purchase coupons |
| `ITaxService` (`Bit.Core.Billing.Tax.Services`), `StripeConstants.TaxIdType` | Deriving the Stripe tax-id code (and the Spanish-NIF EU-VAT pairing) for `CustomerDetails.TaxIds` |
| `SponsoredPlans`, `PlanSponsorshipType` (`Bit.Core.Billing.Models`, `Bit.Core.Enums`) | The Families-for-Enterprise sponsored price |
| `TaxID` (`Bit.Core.Billing.Payment.Models`) | The organization's on-file tax id and the mapped request tax id |
| `PlanCadenceType`, `PlanType`, `ProductTierType` (`Bit.Core.Billing.Enums`), `StripeConstants.SubscriptionStatus` | Resolving the target plan, gating the previewable subscription statuses, and the restart preview's `canceled` check |
| `StripeConstants` (`Bit.Core.Billing.Constants`) | `classic` billing mode, the `sm-standalone` coupon, `customer_tax_location_invalid`, `tax_id_invalid`, the `es_cif` and `eu_vat` tax ID types, the `card_error` error type |
| `BadRequestException`, `ConflictException` (`Bit.Core.Exceptions`) | Rejected-request responses from the previews and the Privileged Controls purchase, via the group's exception handling |
| `ICreateOrganizationSubscriptionCommand` (`Bit.Core.Billing.Organizations.Commands`), `OrganizationSubscriptionCreation` (`Bit.Core.Billing.Organizations.Models`) | The net-new-subscription purchase contract Core owns so the cloud sign-up command can inject it; this library implements it |
| `CustomerSetup`, `SubscriptionSetup` (`Bit.Core.Billing.Models.Sales`), `TokenizedPaymentSource` (`Bit.Core.Billing.Models`), `TaxInformation` (`Bit.Core.Billing.Tax.Models`) | The customer payment/tax/coupon inputs for creating the subscription |
| `ISubscriberService` (`Bit.Core.Billing.Services`), `IBraintreeGateway` (`Braintree`) | Creating the Stripe customer (Braintree customer for PayPal); the trial's missing-payment-method cancel behavior is derived from `CustomerSetup.IsBillable`, and the cloud region is passed in on the request |
| `GatewayType`, `PaymentMethodType` (`Bit.Core.Enums`) | Linking the created Stripe gateway and switching on the tokenized payment source type |

Depending on `Core` for these is fine for now; this table exists so they're known, not because
they're queued up for extraction.

The net-new-subscription create commands (`CreateOrganizationSubscriptionCommand` and its helpers) carry the
heaviest Core surface here — the full customer-creation path (Braintree, tax, discounts). This mirrors
`OrganizationBillingService.Finalize` in Core, which the cloud sign-up command still uses for non-Privileged-Controls
signups; migrating those callers and retiring the Core duplication is follow-up work.
