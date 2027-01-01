# SeederApi

A web API for dynamically seeding and querying test data in the Bitwarden database during development and testing.

## Overview

The SeederApi provides HTTP endpoints to execute [Seeder](../Seeder/README.md) scenes and queries, enabling automated test data
generation and retrieval through a RESTful interface. This is particularly useful for integration testing, local
development workflows, and automated test environments.

## Architecture

- **`SeedController`** (`/seed`): runs scenes and deletes seeded data
- **`QueryController`** (`/query`): runs read-only queries
- **`InfoController`** (`/alive`): health check
- **`SceneExecutor`** and **`QueryExecutor`**: find a scene or query by name and run it
- **`DestroySceneCommand`**: deletes the data tracked under a play ID
- **`DeleteOldPlayDataJob`**: runs every 15 minutes and deletes play data older than one day

## How To Use

### Starting the API

```bash
cd util/SeederApi
dotnet run
```

The API starts on `http://localhost:5047`. To run it in self-hosted mode on `http://localhost:5048`, use `dotnet run --launch-profile SeederApi-SelfHost`.

### Authentication

Every `/seed` and `/query` request needs Basic authentication. Without a configured account, the SeederApi returns HTTP 401.

Add an account under `seederSettings.accounts` in `dev/secrets.json`, as `dev/secrets.json.example` shows, then run `setup_secrets.ps1` from `dev/` to copy it to user secrets. The examples below read the account from `SEEDER_USER` and `SEEDER_PASSWORD`:

```bash
export SEEDER_USER='<your SeederApi username>'
export SEEDER_PASSWORD='<your SeederApi password>'
```

### Seeding Data

Send a POST request to `/seed` with a scene template name and optional arguments. Include the `X-Play-Id` header to
track the seeded data for later cleanup. Set `password` to a master password of at least 8 characters. Always use an `example.com` email address, a domain that RFC 2606 reserves for examples.

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -H "X-Play-Id: test-run-123" \
  -d '{
    "template": "SingleUserScene",
    "arguments": {
      "email": "test@example.com",
      "password": "REPLACE_ME"
    }
  }'
```

**Response:**

```json
{
  "mangleMap": {
    "test@example.com": "test+1854b016@example.com"
  },
  "result": {
    "userId": "42bcf05d-7ad0-4e27-8b53-b3b700acc664",
    "kdf": "PBKDF2_SHA256",
    "kdfIterations": 5000,
    "decryptedKeyB64": "<the user's decrypted key>",
    "apiKey": "<the user's API key>"
  }
}
```

The `result` contains the data returned by the scene, shortened here. `mangleMap` maps each original value, such as an email address, to its mangled one.
Use the `X-Play-Id` header value to later destroy the seeded data.

### Preset Seed Times

`POST /seed` responds after the whole preset is in the database, so set the client timeout for the preset you seed. These times are from a 14-core development machine with a local SQL Server:

| Presets                               | Time per request |
| ------------------------------------- | ---------------- |
| `qa.enterprise-basic`                 | 0.4 s            |
| `qa.dunder-mifflin-enterprise-full`   | 0.6 s            |
| `scale.md-balanced-sterling-cooper`   | 3 s              |
| Slowest `scale.xl` preset measured    | 42 s             |

- Two `scale.xl` seeds at once took up to 55 s each. The SeederApi doesn't limit concurrent seeds, and each one uses every core while it generates keys and encrypts.
- The first request to a new process takes one to two seconds longer.
- The SeederApi spends its first 5 to 6 seconds generating the SSH keys that seeded ciphers use. A `scale` seed sent during that time waits for the keys it needs: `scale.md-balanced-sterling-cooper` took 9 s.
- Every preset measured finished within 100 seconds, the default timeout of .NET's `HttpClient`. Allow more for a remote database or a busy machine. A client that times out doesn't stop the seed.

### Querying Data

Send a POST request to `/query` to execute read-only queries:

```bash
curl -X POST http://localhost:5047/query \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -d '{
    "template": "EmergencyAccessInviteQuery",
    "arguments": {
      "email": "test@example.com"
    }
  }'
```

**Response:**

```json
{
  "urls": ["/accept-emergency?..."]
}
```

### Destroying Seeded Data

#### Delete by Play ID

Use the same play ID value you provided in the `X-Play-Id` header:

```bash
curl -X DELETE http://localhost:5047/seed/test-run-123 \
  -u "$SEEDER_USER:$SEEDER_PASSWORD"
```

#### Delete Multiple by Play IDs

```bash
curl -X DELETE http://localhost:5047/seed/batch \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -d '["test-run-123", "test-run-456"]'
```

#### Delete Old Seeded Data

Deletes seeded data tagged with a play ID older than the provided date. Date is optional and defaults to 1 day prior to the current time of the request.

```bash
curl -X DELETE http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -d '"2026-03-23T10:45:47.0690009-10:00"'
```

#### PlayData is ephemeral

A scheduled job runs every fifteen minutes that deletes data tagged with a play ID older than 1 day. Any data you want to persist for an extended period of time must not be tagged with a play ID.

### Health Checks

```bash
# Check if API is alive
curl http://localhost:5047/alive

# Get API version
curl http://localhost:5047/version
```

## Creating Scenes and Queries

Scenes and queries are defined in the [Seeder](../Seeder/README.md) project. The SeederApi automatically discovers and registers all
classes implementing the scene and query interfaces.

## Configuration

The SeederApi uses the standard Bitwarden configuration system:

- `appsettings.json` - Base configuration
- `appsettings.Development.json` - Development overrides
- User secrets, ID `bitwarden-seeder-api` - Local secrets (database connection strings, etc.). `dev/setup_secrets.ps1` copies them from `dev/secrets.json`.

### Required Settings

The SeederApi requires the following configuration:

- **Accounts** - At least one username and password under `seederSettings.accounts`; see [Authentication](#authentication)
- **Database Connection** - Connection string to the Bitwarden database
- **Global Settings** - Standard Bitwarden `GlobalSettings` configuration
- **Distributed Cache** - Required for queries that read codes from the persistent distributed cache (e.g.
  `UserEmailTokenCodeQuery`, which reads email 2FA / user-verification OTP codes). The SeederApi must share the
  **same cache backend** as the server (Identity/Api) that generated the code.

#### Shared Distributed Cache

Code-reading queries look up the code in the persistent keyed `IDistributedCache`, so they only succeed when
the SeederApi and the code-generating server point at the same backend. Configure a shared backend under
`globalSettings.distributedCache`:

```json
"globalSettings": {
  "distributedCache": {
    "redis": { "connectionString": "<same Redis connection as Identity/Api>" }
  }
}
```

Cosmos DB (`distributedCache.cosmos.connectionString`) or, for self-hosted deployments, the SQL Server
`dbo.Cache` table are the other shared-backend options.

> [!IMPORTANT]
> Without a shared backend, SeederApi falls back to an in-memory cache that is local to the process, so
> code-reading queries return `Found: false` even though the code was generated elsewhere. See
> `AddDistributedCache` in `src/SharedWeb/Utilities/ServiceCollectionExtensions.cs` for the backend selection
> logic.

## Play ID Tracking

Certain entities such as Users and Organizations are tracked when created by a request including a PlayId. This enables
entities to be deleted after using the PlayId.

### The X-Play-Id Header

**Important:** All seed requests should include the `X-Play-Id` header:

```bash
-H "X-Play-Id: your-unique-identifier"
```

The play ID can be any string of up to 256 characters that uniquely identifies your test run or session.

### How Play ID Tracking Works

When `globalSettings:testPlayIdTrackingEnabled` is on, as it is in the SeederApi's `appsettings.json`, [`PlayIdMiddleware`](../../src/SharedWeb/Utilities/PlayIdMiddleware.cs) reads the `X-Play-Id` header and sets the play ID in `PlayIdService` for the request. The server then adds a row to the `PlayItem` table for each user, organization and provider that the request creates.

The [delete endpoints](#destroying-seeded-data) use those rows to delete the play's users, organizations and providers, and the rows that cascade from them. Attachment blobs, Stripe customers and migration cohorts stay.

Tracking isn't limited to `/seed`. Api, Identity, Events and Scim track any request that sends the header when the setting is on for them, so a play can also include a user who signed up or an organization that was created during an integration test.

`PresetScene` tracks the organization, or the provider and its client organizations, and every user of the preset it seeds, including Invited and Staged members. Deleting the play removes their database rows, but the preset's attachment blobs stay in attachment storage.

Without the `X-Play-Id` header, entities will not be tracked and cannot be cleaned up using the delete endpoints.

## Security Considerations

> [!WARNING]
> The SeederApi is intended for **development and testing environments only**. Never deploy this API to production
> environments.

Scene responses can hold credentials and decrypted keys. For example, `SingleUserScene` returns `decryptedKeyB64`, and `SingleOrganizationScene` returns `organizationKeyB64`. Send every request over a Secure Channel, and don't log response bodies.

The `PresetScene` response holds the master password hash and decrypted user key of every seeded user, the decrypted organization key, the decrypted provider key and client organization keys, the organization API key, and every seeded Secrets Manager access token.

## Scene Reference

This section doesn't cover every scene. For the rest, see the `Request` class of each scene in [`util/Seeder/Scenes`](../Seeder/Scenes).

<details>
<summary>Seeding a Preset</summary>

`PresetScene` seeds one of the [presets](../Seeder/Seeds/docs/presets.md) that the CLI's `preset` command seeds. The request accepts:

- `presetName` (required): the preset's name, for example `qa.enterprise-basic`.
- `password`: the master password of every seeded user. Defaults to `asdfasdfasdf`.
- `mangle`: defaults to true, which makes the seeded emails unique, so the preset can be seeded again. With false, a preset can be seeded once per database. A repeat returns HTTP 400 and inserts no rows, but a preset with attachments has already uploaded its blobs by then.
- `kdfIterations`: PBKDF2 iteration count, from 5,000 to 2,000,000. Defaults to the preset's own value, or 5,000 when it has none.

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -H "X-Play-Id: test-run-123" \
  -d '{
    "template": "PresetScene",
    "arguments": {
      "presetName": "qa.enterprise-basic"
    }
  }'
```

The result contains `credentials`. An organization preset also returns `organizationId`, `ownerEmail`, `usersCount`, `groupsCount`, `collectionsCount` and `ciphersCount`; an individual preset returns `userId`, `ownerEmail`, `ciphersCount` and `foldersCount`; a provider preset returns `providerId`. The provider admin is the user in `credentials.users` whose `status` is null. `credentials` is the document described in [Credentials as JSON](../SeederUtility/README.md#credentials-as-json).

The scene has no equivalent of the CLI's Stripe billing options, `--no-data-protection`, `--org-name` or `--owner-email`.

</details>

<details>
<summary>Seeding a Parameterized Organization</summary>

`SingleOrganizationScene` seeds an organization on a chosen plan and links an existing user as a confirmed owner
(seed the owner first via `SingleUserScene` and pass its `userId` as `ownerUserId`).

Beyond `planType` and `seats`, the request accepts:

- `overrides`: optional capability/collection-management flags applied **on top of** the plan defaults. Any flag left
  unset keeps the plan default. This includes `useSecretsManager`: to seed an SM-off Enterprise org, send
  `overrides.useSecretsManager: false` together with `enableSecretsManager: false`. If both
  `enableSecretsManager: true` and `overrides.useSecretsManager: false` are sent, Secrets Manager stays on. Seat
  provisioning (`smSeats` / `smServiceAccounts`) applies only when `enableSecretsManager: true`.
- `gateway`, `gatewayCustomerId`, `gatewaySubscriptionId` — billing gateway identity, so the seeded org resembles a
  real billed org.

Enum fields (`planType`, `gateway`) must be sent as their **numeric value**. In the example
below, `planType: 0` is `Free` and `gateway: 0` is `Stripe`.

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -H "X-Play-Id: test-run-123" \
  -d '{
    "template": "SingleOrganizationScene",
    "arguments": {
      "ownerUserId": "42bcf05d-7ad0-4e27-8b53-b3b700acc664",
      "planType": 0,
      "name": "Acme",
      "domain": "acme.example",
      "seats": 5,
      "overrides": {
        "useSso": true,
        "useGroups": true
      },
      "gateway": 0,
      "gatewayCustomerId": "cus_123",
      "gatewaySubscriptionId": "sub_456"
    }
  }'
```

</details>

<details>
<summary>Setting an Organization Policy</summary>

`OrganizationPolicyScene` turns one policy of an existing organization on or off. It does not check `UsePolicies`, so you
can seed policies on an organization whose plan no longer has them. If you want your policy to take effect, make sure
you've seeded an enterprise organization with `UsePolicies` on.

| Argument         | Required | Notes                                                                                        |
| ---------------- | -------- | -------------------------------------------------------------------------------------------- |
| `organizationId` | Yes      | The organization, for example `organizationId` from `SingleOrganizationScene`.               |
| `type`           | Yes      | The **numeric value** of the `PolicyType`. In the example below, `3` is `SingleOrg`.         |
| `enabled`        | Yes      | `true` turns the policy on, `false` turns it off.                                            |
| `policySettings` | No       | The policy's additional settings (if any), with camelCase keys. For example: `{ "autoEnrollEnabled": true }`.     |

If the organization already has the policy, the scene replaces it. Leaving out `policySettings` clears the additional
settings.

A policy that needs Single Organization is rejected until `SingleOrg` is on, and `SingleOrg` can't be turned off while
such a policy is on.

> [!NOTE]
> The scene writes the policy row only. Apart from the Single Organization dependency, it does not apply the server's
> policy rules or side effects, so the caller sets up any other state the policy needs.

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -H "X-Play-Id: test-run-123" \
  -d '{
    "template": "OrganizationPolicyScene",
    "arguments": {
      "organizationId": "42bcf05d-7ad0-4e27-8b53-b3b700acc664",
      "type": 3,
      "enabled": true
    }
  }'
```

</details>

<details>
<summary>Seeding a User</summary>

`SingleUserScene` seeds a standalone user. Beyond `email` and `password`, the request accepts:

- `premium` — when true, marks the account premium (enables 1 GB storage and sets a premium expiration).
- `emailVerified`: marks the email as verified. `premium` does this too.
- `selfHosted`: with `premium`, also writes the user's premium license file. A cloud SeederApi rejects the two together.
- `gateway`, `gatewayCustomerId`, `gatewaySubscriptionId` — billing gateway identity, so the seeded user resembles a
  real premium cloud user linked to a Stripe (or other gateway) customer/subscription.
- `kdfIterations`: PBKDF2 iteration count, from 5,000 to 2,000,000. Defaults to 5,000 for fast seeding; use 600,000
  for production-realistic logins.
- `enrollInEmail2Fa` — when true, enrolls the user in email two-factor authentication, delivered to the (mangled)
  account email.
- `enrollInAuthenticator2Fa`: enrolls the user in authenticator app two-factor authentication. The response includes `authenticatorKey`.
- `enrollInYubiKey2Fa`: enrolls the user in YubiKey two-factor authentication. The response includes `yubiKeyId`. Without `premium`, the YubiKey is stored and listed but can't be used to log in, like a user whose premium has lapsed.
- `corruptPrivateKey` — when true, stores an undecryptable private key. The web Data Recovery tool only flags it
  when the user also has at least one personal cipher (seed one with `UserLoginCipherScene`).
- `accountAgeDays` — backdates the account's creation date by this many days. Defaults to 0 (created now). Accounts
  under 24 hours old skip new device verification, so set 1 or more to test it.

Enrolling in any two-factor method also returns `twoFactorRecoveryCode`, so the recovery login flow can be tested.

Enum fields (`gateway`) must be sent as their **numeric value**. In the example below, `gateway: 0` is `Stripe`.

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -H "X-Play-Id: test-run-123" \
  -d '{
    "template": "SingleUserScene",
    "arguments": {
      "email": "premium@example.com",
      "password": "REPLACE_ME",
      "premium": true,
      "gateway": 0,
      "gatewayCustomerId": "cus_123",
      "gatewaySubscriptionId": "sub_456"
    }
  }'
```

</details>

<details>
<summary>Changing an Existing User's KDF Settings</summary>

`UserKdfChangeScene` changes the PBKDF2 iterations of a user that already exists, the way a client does with the
change-KDF endpoint. The same user key is re-wrapped under a master key derived with the new settings and the stored
master password hash is replaced, so the vault stays readable and the password still logs in.

The usual use is after a client's first login: put the account back on weak settings so the next unlock (master
password, PIN, or login with device) exercises the client's KDF upgrade. Clients treat PBKDF2 below 600,000 iterations
as too weak; the response's `needsKdfUpdate` says whether the new settings fall in that range.

| Argument         | Required      | Notes                                                                 |
| ---------------- | ------------- | --------------------------------------------------------------------- |
| `userId`         | Yes           | The user to change, for example `userId` from `SingleUserScene`.      |
| `password`       | Yes           | The user's current master password. A wrong password fails the scene. |
| `kdfIterations`  | Yes           | PBKDF2 iterations, 5,000 to 2,000,000.                                |

Like the change-KDF endpoint, the scene keeps the security stamp, so a logged-in client stays logged in. It sends no
push notification, so the client sees the new settings after its next sync (or on its next login).

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -H "X-Play-Id: test-run-123" \
  -d '{
    "template": "UserKdfChangeScene",
    "arguments": {
      "userId": "<userId from SingleUserScene>",
      "password": "REPLACE_ME",
      "kdfIterations": 5000
    }
  }'
```

The response contains `userId`, `kdfIterations`, and `needsKdfUpdate`. The scene
creates no rows; destroying the play that seeded the user deletes it.

</details>

<details id="seeding-a-reverse-premium-trial">
<summary>Seeding a Reverse Premium Trial</summary>

`UserReversePremiumTrialScene` moves an existing user into a chosen reverse Premium trial state, or on to another
one. Seed the user with `SingleUserScene` first. The trial columns are insert-only in the server, so the scene writes
them directly, and it stamps the user's revision dates so a signed-in client re-syncs. It does not touch the
`pm-35254-reverse-premium-trial` feature flag: a trial grants Premium only while the flag is on and the end date has
not passed.

| Argument                     | Effect                                                                                                                                                                        |
| ---------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `trialDaysLeft`              | Trial group, end date = now + N days, creation date = end date − 30 days. 0 or less is a trial that ended that many days ago.                                                 |
| `reversePremiumTrialEndDate` | The end date, as an ISO 8601 timestamp, read as UTC when it has no offset. Wins over `trialDaysLeft`. Valid only with the Trial group.                                                                       |
| `reversePremiumTrialGroup`   | `0` Ineligible, `1` Control, `2` Trial. With `trialDaysLeft` it must be Trial. Omit it for an account that was never evaluated. Trial needs an end date; Control and Ineligible clear it. |
| `accountAgeDays`             | The creation date, N days ago. Wins over the date `trialDaysLeft` derives.                                                                                                    |
| `clearReversePremiumTrial`   | `true` returns the account to never evaluated: group and end date become null, creation date is unchanged. Wins over the other trial values. |

The scene also takes `userId`, and leaves every value you do not send as it is. A Trial group without an end date,
or an end date without the Trial group, returns HTTP 400.

Create a user, give it 5 days left, then move the same account to an ended trial:

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -H "X-Play-Id: test-run-123" \
  -d '{
    "template": "SingleUserScene",
    "arguments": {
      "email": "trial@example.com",
      "password": "REPLACE_ME"
    }
  }'

curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -H "X-Play-Id: test-run-123" \
  -d '{
    "template": "UserReversePremiumTrialScene",
    "arguments": {
      "userId": "<userId from SingleUserScene>",
      "trialDaysLeft": 5
    }
  }'

curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -H "X-Play-Id: test-run-123" \
  -d '{
    "template": "UserReversePremiumTrialScene",
    "arguments": {
      "userId": "<userId from SingleUserScene>",
      "trialDaysLeft": -2
    }
  }'
```

The response contains the effective `creationDate`, `reversePremiumTrialGroup` and `reversePremiumTrialEndDate`.

</details>

<details>
<summary>Seeding a PAM Access Rule</summary>

`OrganizationAccessRuleScene` creates a PAM access rule in an existing organization and makes it govern the given
collections (seed them with `OrganizationCollectionScene`). The response contains `accessRuleId`.

To see seeded rules in the web vault, the organization must have `usePam: true` (pass `overrides.usePam: true` to
`SingleOrganizationScene`; it defaults to false) and the viewing user must be an organization admin. In the example
below, `planType: 20` is `EnterpriseAnnually`.

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -d '{
    "template": "SingleOrganizationScene",
    "arguments": {
      "ownerUserId": "<userId>",
      "planType": 20,
      "name": "Acme",
      "domain": "acme.example",
      "seats": 5,
      "overrides": {
        "usePam": true
      }
    }
  }'
```

Rule request fields:

- `organizationId`, `name` (required). Names must be unique within the organization; the database's unique index
  rejects a duplicate.
- `collectionIds`: collections the rule governs; each must belong to the organization and must not already be governed
  by another access rule (a collection belongs to at most one rule).
- `ipAllowlistCidrs`: adds an `ip_allowlist` condition with these CIDRs. An invalid CIDR or an empty list is rejected;
  omit the field for no IP condition.
- `requireHumanApproval`: adds a `human_approval` condition. With neither condition, requests auto-approve.
- `description`, `enabled` (default true), `singleActiveLease`, `defaultLeaseDurationSeconds`,
  `maxLeaseDurationSeconds`, `allowsExtensions`, `maxExtensionDurationSeconds` (required and positive when
  `allowsExtensions` is true).

Duration fields are in seconds. The web vault edit form only offers these presets:

- `defaultLeaseDurationSeconds`, `maxLeaseDurationSeconds`: 900, 1800, 3600, 14400, 28800, 86400, 172800, 604800,
  2592000
- `maxExtensionDurationSeconds`: 1800, 3600, 7200, 14400, 28800

Any other value is accepted by the seeder, but the edit form displays it snapped to the nearest preset and overwrites it
if an admin saves the rule there.

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -d '{
    "template": "OrganizationAccessRuleScene",
    "arguments": {
      "organizationId": "<organizationId>",
      "name": "Office network only",
      "collectionIds": ["<collectionId>"],
      "ipAllowlistCidrs": ["10.0.0.0/8"],
      "requireHumanApproval": true
    }
  }'
```

</details>

<details>
<summary>Seeding a PAM Access Request</summary>

Two scenes seed an access request for a member on a cipher and leave it in one lifecycle state, one per approval path.
Use the one that matches the collection's access rule; the scene does not check the rule's conditions.

| Scene                                         | Rule                         | `sceneExitState` values                                            |
| --------------------------------------------- | ---------------------------- | ------------------------------------------------------------------ |
| `OrganizationHumanApprovalAccessRequestScene` | `requireHumanApproval: true` | `Pending`, `Approved`, `Denied`, `Cancelled`, `Started`, `Revoked` |
| `OrganizationAutoApprovedAccessRequestScene`  | No `requireHumanApproval`    | `Approved`, `Cancelled`, `Started`, `Revoked`                      |

Both write through the same guarded repository calls the server uses, so the rows match what the web vault would
create. The response contains `accessRequestId`, plus `accessLeaseId` for `Started` and `Revoked`.

| `sceneExitState` | Result                                       |
| ---------------- | -------------------------------------------- |
| `Pending`        | Waiting for an approver                      |
| `Approved`       | Approved, not started                        |
| `Denied`         | Denied by the approver                       |
| `Cancelled`      | Withdrawn by the requester before it started |
| `Started`        | Approved and started, with an active lease   |
| `Revoked`        | Started, then the approver revoked the lease |

Seed these first:

1. `SingleOrganizationScene` with `overrides.usePam: true`.
2. `OrganizationUserScene` for the requester, `Confirmed`.
3. `OrganizationCollectionScene` that gives the requester's `organizationUserId` access, and the approver `manage`.
4. `OrganizationAccessRuleScene` that governs the collection.
5. `OrganizationLoginCipherScene` with the collection in `collectionIds`.

Request fields:

- `organizationId`, `collectionId`, `cipherId`, `requesterUserId`, `sceneExitState` (required). The collection must
  belong to the organization and be governed by an access rule, and the requester must be a member.
- `approverUserId`: an organization member who approves, denies or revokes. Required for every human-approval state
  except `Pending` and `Cancelled`, and for `Revoked` on the auto-approved scene. To act on the request in the web
  vault, the approver must be able to manage the collection.
- `reason`: the requester's reason. The human-approval scene uses a placeholder when it is omitted.
- `decisionComment`: the approver's comment, or the revoke reason for `Revoked`. `Denied` gets a placeholder.
- `durationSeconds` (default 3600). The human-approval scene also takes `startsInSeconds` (default 0); a positive
  value seeds a future window.

The scenes validate with the shared Seeder guards (organization, collection, cipher, membership) and do not re-check
what the server would (PAM enabled, the rule's maximum duration, collection access, the approver's role), so the
caller sets those up.

A requester can hold only one open or approved request, or one live lease, per cipher. To seed several states for one
requester, use one cipher per state.

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -d '{
    "template": "OrganizationHumanApprovalAccessRequestScene",
    "arguments": {
      "organizationId": "<organizationId>",
      "collectionId": "<collectionId>",
      "cipherId": "<cipherId>",
      "requesterUserId": "<memberUserId>",
      "approverUserId": "<ownerUserId>",
      "sceneExitState": "Started",
      "reason": "Investigating an incident"
    }
  }'
```

</details>

<details>
<summary>Seeding PAM Credential Rotation</summary>

These scenes seed the Credential rotation pages without the web vault. Seed a target system, then a managed credential
on it. For an access connector, use `OrganizationAccessConnectorScene` (see "Seeding PAM Access Connector State").

| Scene                                    | Creates                                                       |
| ---------------------------------------- | ------------------------------------------------------------- |
| `OrganizationAutomaticTargetSystemScene` | An active automatic target system                             |
| `OrganizationManualTargetSystemScene`    | An active manual target system                                |
| `OrganizationManagedCredentialScene`     | An enabled managed credential with no schedule, never rotated |

Seed these first:

1. `SingleOrganizationScene` with `overrides.usePam: true`.
2. `OrganizationLoginCipherScene` for each credential to rotate.

Request fields:

- Target system: `organizationId`, `name`. The response contains `targetSystemId`.
- Managed credential: `organizationId`, `cipherId`, `targetSystemId`. Use an organization cipher with no managed
  credential yet, and a target system in the same organization. The response contains `rotationConfigId`.

> [!NOTE]
> Only the web vault can seal a target system's settings (kind, password policy, ending sessions) and a credential's
> account, so the scenes store a placeholder. The web vault lists the rows, flags the target systems as failing their
> integrity check, and lets you delete them, block a delete, and mark a manual credential as rotated. It refuses to
> create a managed credential on a seeded target system, and can't show whether a seeded target can end sessions.

The scenes validate with the shared Seeder guards (organization, cipher) and do not re-check what the server would, so
the caller sets the rest up.

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -d '{
    "template": "OrganizationManagedCredentialScene",
    "arguments": {
      "organizationId": "<organizationId>",
      "cipherId": "<cipherId>",
      "targetSystemId": "<targetSystemId>"
    }
  }'
```

</details>

<details>
<summary>Seeding an Organization Invite Link</summary>

`OrganizationInviteLinkScene` creates an invite link for an existing organization and returns the full, working
invite URL, including the `?key=` secret. The sealed invite and its secret come from the same SDK code the clients use,
so a new user whose email is in an allowed domain can open the URL and reach account creation for the organization.

The organization must be able to use invite links (Enterprise plans can by default; otherwise pass
`overrides.useInviteLinks: true` to `SingleOrganizationScene`) and must not already have a link. Pass the
`organizationKeyB64` that `SingleOrganizationScene` returned.

Request fields:

- `organizationId`, `organizationKeyB64`, `allowedDomains` (required). Domains are lowercased and trimmed, and blank
  entries are dropped, as the server does; at least one must remain.
- `supportsConfirmation` (default false). The server does not support auto-confirmation through a link yet.

The response contains `inviteLinkId`, `code`, `inviteUrlFragment` (`#/join/{organizationId}/{code}?key={secret}`) and
`inviteUrl` (the fragment on `globalSettings.baseServiceUri.vault`). Use the fragment when your web vault address
differs from the SeederApi's configured one. The secret is a credential: it exists only in the response and is never
stored on the server, so do not log it.

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -d '{
    "template": "OrganizationInviteLinkScene",
    "arguments": {
      "organizationId": "<organizationId>",
      "organizationKeyB64": "<organizationKeyB64>",
      "allowedDomains": ["acme.example"]
    }
  }'
```

The web vault only shows the join page when the `pm-32497-generate-invite-link` feature flag is on.

</details>

<details>
<summary>Creating Real Stripe Billing for a Seeded Organization or User</summary>

By default the SeederApi makes no Stripe calls. The `gateway*` fields above link identifiers the caller created
itself. Two opt-in scenes instead create the Stripe customer and subscription in the shared test account, the same
way the CLI's `--stripe-billing` does. Seed the organization or user first, then post its ID to the billing scene.

Each scene refuses an organization or user that already has a gateway ID, so it bills once. The organization scene
also refuses a provider-managed client, which its provider bills. The arguments mirror the CLI flags; see the
[card and address catalogs](../SeederUtility/README.md#cards) for the valid names.

| Scene                            | Argument                                 | Effect                                                              |
| -------------------------------- | ---------------------------------------- | ------------------------------------------------------------------- |
| `OrganizationStripeBillingScene` | `organizationId` (required)              | Organization to bill. Not a Free plan; no gateway ID set.           |
|                                  | `skipTrial` (default `false`)            | Subscription starts `active` and charges the test card immediately. |
|                                  | `trialDays` (default `30`)               | Trial length, 1–30. Not valid with `skipTrial`.                     |
|                                  | `card`, `address` (default `visa`, `us`) | Test card and billing address.                                      |
| `UserStripeBillingScene`         | `userId` (required)                      | User to bill as premium. No gateway ID set.                         |
|                                  | `card`, `address` (default `visa`, `us`) | Test card and billing address. An address with a tax ID is refused. |

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -H "X-Play-Id: test-run-123" \
  -d '{
    "template": "OrganizationStripeBillingScene",
    "arguments": {
      "organizationId": "<organizationId from SingleOrganizationScene>",
      "trialDays": 7,
      "card": "mastercard",
      "address": "de-vat"
    }
  }'
```

**Response:**

```json
{
  "mangleMap": {},
  "result": {
    "organizationId": "0f5a3c3e-6d1b-4a7e-9b8e-b3b700acc664",
    "gatewayCustomerId": "cus_QxYz123",
    "gatewaySubscriptionId": "sub_1PqRs456"
  }
}
```

```bash
curl -X POST http://localhost:5047/seed \
  -u "$SEEDER_USER:$SEEDER_PASSWORD" \
  -H "Content-Type: application/json" \
  -H "X-Play-Id: test-run-123" \
  -d '{
    "template": "UserStripeBillingScene",
    "arguments": {
      "userId": "<userId from SingleUserScene>"
    }
  }'
```

**Response:**

```json
{
  "mangleMap": {},
  "result": {
    "userId": "42bcf05d-7ad0-4e27-8b53-b3b700acc664",
    "gatewayCustomerId": "cus_QxYz789",
    "gatewaySubscriptionId": "sub_1PqRs012",
    "premiumExpirationDate": "2027-10-20T14:03:11Z"
  }
}
```

**Prerequisites.** The same three checks as the [CLI](../SeederUtility/README.md#prerequisites) run before any
Stripe call: a `sk_test_` key at `globalSettings:stripe:apiKey` in the `bitwarden-seeder-api` user secrets,
`globalSettings:pricingUri` (shipped in `appsettings.Development.json`), and `globalSettings:selfHosted` false.

**Caveats.** `DELETE /seed/{playId}` removes database rows only; the Stripe customer and subscription stay until
Stripe's test-mode auto-cancel, about 90 days. The shared account has rate limits, so bill only what a test needs.
When Stripe fails part-way, the error's `details` names any customer already created; cancel it in Stripe. A user
can then be billed again. An organization keeps that customer ID, so the scene refuses it; seed a fresh organization
instead.

</details>

<details>
<summary>Seeding Cipher Attachments</summary>

`CipherAttachmentScene` attaches encrypted files to an existing cipher of any type, personal or organization-owned.
Seed the cipher with a cipher scene (for example `UserLoginCipherScene` or `OrganizationSecureNoteCipherScene`)
first, then post its `cipherId` here.

| Argument             | Required                       | Notes                                                                    |
| -------------------- | ------------------------------ | ------------------------------------------------------------------------ |
| `cipherId`           | Yes                            | Cipher to attach the files to.                                           |
| `userKey`            | For a personal cipher          | The owner's `decryptedKeyB64` from `SingleUserScene`.                    |
| `organizationKey`    | For an organization cipher     | The `organizationKeyB64` from `SingleOrganizationScene`.                 |
| `attachments`        | Yes, at least one              | Each item has `file` (a bundled sample), optional `fileName` and optional `attachmentVersion`. |

`file` names one of the samples in [`Seeder/Seeds/attachments`](../Seeder/Seeds/attachments), such as
`mock-seeder-data-recovery-codes-1.txt` or `mock-seeder-data-expense-report-3.pdf`. `fileName` is the name the vault
shows and defaults to `file`. `attachmentVersion` (`v0`, `v1` or `v2`) defaults to `v2` when the cipher was seeded
with `useCipherKey`, otherwise `v1`. `v0` and `v1` are only allowed on a cipher without a cipher key, and `v2` only on
one with.

The Seeder API writes the blobs to the same store as the Api (`globalSettings:attachment`), so the Api must use the
same `connectionString` or `baseDirectory`. A `baseDirectory` must be an absolute path: each app resolves a relative
one against its own working directory, so the Api would not find the files. Without a store configured, the scene
fails rather than record attachments with no file behind them.

On Azure storage the scene uploads to the private `attachments-v2` container, as clients do, and records the
attachment as unvalidated first. The Api's Event Grid hook then validates it, if one is set up.

The scene rejects a key that does not decrypt the cipher, and reads and encrypts every file before writing any, so a
rejected request stores nothing.

```json
{
    "template": "CipherAttachmentScene",
    "arguments": {
        "cipherId": "<cipherId from UserLoginCipherScene>",
        "userKey": "<decryptedKeyB64 from SingleUserScene>",
        "attachments": [
            { "file": "mock-seeder-data-recovery-codes-1.txt", "fileName": "recovery-codes.txt" },
            { "file": "mock-seeder-data-expense-report-3.pdf" }
        ]
    }
}
```

The response contains `cipherId` and, for each attachment, its `attachmentId`, `fileName`, and encrypted `size`.
Destroying the play deletes the cipher rows with their owner; the blobs stay in attachment storage.

</details>

<details>
<summary>Seeding PAM Access Connector State</summary>

The `OrganizationAccessConnectorScene`, `PamTargetSystemScene`, `PamTargetSystemSealScene`,
`PamAccessConnectorTargetAssignmentScene`, `PamRotationConfigScene`, `PamRotationConfigUpdateScene`, and
`PamRotationJobScene` scenes (and the `PamRotationJobStateQuery`, `PamAccessConnectorStateQuery`, and
`OrganizationCipherQuery` queries) seed and inspect PAM rotation state. The seeded organization needs `usePam`
(set it through `overrides`). Seeding does not need the Api, but an access connector under test talks to the Api's
access connector routes, which only exist when the Api runs with feature flag `pm-42354-rotation-daemon` on.
Destroying the play also deletes the access connectors' `ApiKey` rows.

</details>

<details>
<summary>Cloud-only and Self-hosted-only Scenes</summary>

Scenes refuse to seed data that cannot exist on the instance type the Seeder API runs as
(`globalSettings:selfHosted`). A refused request returns HTTP 400 and writes nothing.

| Scene                                                      | Rejected on a self-hosted Seeder API                       |
| ---------------------------------------------------------- | ---------------------------------------------------------- |
| `SingleProviderScene`, `ProviderUserScene`                 | Always: providers are cloud-only                           |
| `PresetScene`                                              | When the preset is a provider preset                       |
| `MigrationCohortExportScene`                               | Always: plan migration cohorts are cloud-only              |
| `SingleOrganizationScene`, `SingleUserScene`               | When `gatewayCustomerId` or `gatewaySubscriptionId` is set |
| `OrganizationStripeBillingScene`, `UserStripeBillingScene` | Always: Stripe billing requires cloud mode                 |

In the other direction, `SingleUserScene` with `selfHosted: true` and `premium: true` is rejected on a cloud Seeder
API, because a self-hosted premium license can only be written on a self-hosted instance.

</details>
