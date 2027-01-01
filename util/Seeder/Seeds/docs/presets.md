# Preset Catalog

Complete catalog of all seeder presets, organized by purpose. Use `--mangle` to avoid collisions with existing data.

Some of these presets make up the default build list in `.github/workflows/build-seeded-databases.yml` under the`_DEFAULT_PRESETS` variable. Removing one requires updating that list with the same change.

## Cipher generation knobs

These options apply to any preset that uses generated (count-based) ciphers — QA, Scale, and Individual alike. Add them to the `"ciphers"` or `"personalCiphers"` block in the preset JSON. Schema reference: `Seeds/schemas/preset.schema.json`.

| Knob                     | Type    | Default | Description                                                                                                                                   |
| ------------------------ | ------- | ------- | --------------------------------------------------------------------------------------------------------------------------------------------- |
| `repromptEveryNthCipher` | integer | 0       | Set `Reprompt=Password` on every Nth generated cipher. `0` = disabled. Example: `5` flags ciphers at indices 0, 5, 10, … ≈ 20% reprompt rate. |

## Organization blocks

Org presets only. Rejections happen when the preset loads (`Pipeline/PresetValidator.cs`). Schema reference: `Seeds/schemas/preset.schema.json`.

| Block                         | What it seeds                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                              |
| ----------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `organization` collection management settings | `allowAdminAccessToAllCollectionItems`, `limitCollectionCreation`, `limitCollectionDeletion` and `limitItemDeletion`. They work the same on every plan, and they change what members and admins can access. A preset for testing permissions or collection policies should set them, not rely on the defaults. |
| `organization.secretsManager` | Turns on Secrets Manager with seats, and every seeded member gets Secrets Manager access whatever their status. `seats` defaults to the organization's seats, or 2 on the Free plan. `machineAccountLimit` defaults to the plan's base: 50 on Enterprise and Teams annual, 20 on Teams monthly and Teams Starter, 3 on Free. Rejected on Families, on Free with values other than its fixed 2 seats and 3 machine accounts, with more seats than the organization's, with fewer seats than the Invited, Accepted and Confirmed members plus the owner, and with a limit below the plan's base.                                                                                                                                                                                                                                                                                                                                                                                                                                                             |
| `users.statusMix`             | Relative weights for Confirmed, Invited, Accepted and Revoked generated members, at any count. Can't be combined with `realisticStatusMix`. Weights must be 0 or more with at least one above 0.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                           |
| `users.adminCount`            | The first N Confirmed generated members are Admins; the rest are Users. Between 0 and the number of Confirmed members.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                     |
| `policies.enable` / `disable` | One `Policy` row per `PolicyType` name, enabled or disabled. Rows only: no server side effects run. Names may not repeat or appear in both lists. Policies the server requires Single Organization for (requireSso, resetPassword, maximumVaultTimeout and others) need `singleOrg` enabled. `enableAll`/`except` are rejected.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                            |
| `policies.data`               | Policy `Data` JSON keyed by `PolicyType` name, camelCase keys as the server stores them. Clients only run the item transfer when `organizationDataOwnership` has `{"enableIndividualItemsTransfer":true}`.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                 |
| `defaultCollections`          | One "My Items" default collection per Confirmed User or Custom member (none for the Owner or Admins), filled with migrated org items. Needs `organizationDataOwnership` enabled and an enterprise plan. Knobs: `name`, `nonEmptyRate`, `sizes`, `largest`, `deletedRate`, `policyEnabledDaysAgo`, `sizing` (`sampled` by default; `quantile` makes the totals the same for every seed) and `targetActiveItems` (scales the drawn sizes to an exact active total; a target outside the reachable range fails when the step runs, with an error naming the field and printing the range, before anything is committed).                                                                                                                                                                                                                                                                                                                                                                                                                                      |
| `accessShape`                 | Production-shaped groups, collection sizes and grants for reproducing a real org's access paths. Replaces the density group, collection and cipher-assignment algorithms. [access-shape.md](access-shape.md) lists what `PresetValidator` rejects.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                         |
| `secrets`                     | Secrets Manager projects, secrets and machine accounts, encrypted with the organization key. `fixture` names a file in `fixtures/secrets/`, which can also hold machine accounts with access tokens and project grants; without it, `count` (secrets), `projects` and `machineAccounts` generate that many of each, the same for every run of the preset. Generated machine accounts have no access tokens or access policies. Generated secrets follow the kind mix in [Data/README.md](../../Data/README.md#secrets-manager-secrets), about 1 in 20 is in no project, and each run of three projects is one service in production, staging and development. The CLI prints `Projects`, `Secrets` and `MachineAccounts` rows, and one `AccessToken` row per token. Rejected without `organization.secretsManager`, with more than 3 projects on the Free plan, with more machine accounts than the organization's limit, when a fixture lists a project or machine account name twice, when one of its secrets or grants names a project it doesn't list. |
| `secretsManagerGrants`        | Access to the secrets fixture's projects and machine accounts. Each entry names one `user` (email prefix) or `group` from the roster, and one `project` or `machineAccount`. `read` defaults to true and `write` to false. Rejected when an entry names something the fixtures don't list, when it sets `read` to false, and when two different entries cover the same pair.                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                                               |

## Developer

Day-to-day local development: one org with memorable role-based logins, production-shaped collections, and a realistic vault. No attachments, so no Azurite required.

```bash
dotnet run -- preset --name dev.playground
```

| Preset     | Org Fixture | Roster    | Ciphers        | Use Case                                    |
| ---------- | ----------- | --------- | -------------- | ------------------------------------------- |
| playground | dev-org     | dev-roles | dev-playground | Convenient logins over production-like data |

The four role accounts use the roster `email` override (`roster.schema.json`), so the login is the role — password `asdfasdfasdf` unless overridden:

| Login               | Role   | What they see                                                                                   |
| ------------------- | ------ | ----------------------------------------------------------------------------------------------- |
| `owner@bw.example`  | Owner  | Everything — direct Can Manage on every collection                                              |
| `admin@bw.example`  | Admin  | Company-Wide, Break Glass, plus read-only Leadership views (CI & Releases, Vendors & Contracts) |
| `custom@bw.example` | Custom | Company-Wide, CI & Releases (read-only), Finance (read-only, hidden passwords)                  |
| `user@bw.example`   | User   | Company-Wide plus the Engineering collections, with folders and favorites                       |

## Features

Test specific Bitwarden features. Fixture-based data for deterministic results.

```bash
dotnet run -- preset --name features.{name} --mangle
```

| Preset                         | Features Enabled                                                                                                 | Org Fixture        | Roster           | Ciphers          |
| ------------------------------ | ---------------------------------------------------------------------------------------------------------------- | ------------------ | ---------------- | ---------------- |
| sso-enterprise                 | singleOrg and requireSso policies (OIDC SSO config is not seeded by the Seeder yet)                              | verdant-health     | starter-team     | enterprise-basic |
| tde-enterprise                 | singleOrg, requireSso and resetPassword (auto-enroll) policies (OIDC SSO config is not seeded by the Seeder yet) | obsidian-labs      | starter-team     | enterprise-basic |
| local-sso                      | SSO (SAML 2.0, masterPassword) — local-IdP login org                                                             | verdant-health     | enterprise-basic | enterprise-basic |
| key-connector-enterprise       | SSO (SAML 2.0, keyConnector at `http://localhost:5000`) with singleOrg and requireSso policies                   | maple-pine-trading | starter-team     | enterprise-basic |
| policy-enterprise              | 7 enterprise policies with data                                                                                  | pinnacle-designs   | starter-team     | —                |
| default-collections-enterprise | Organization Data Ownership after the migration: default collections, member status mix, pending personal items  | — (inline)         | 80 generated     | 300 generated    |
| secrets-manager-enterprise     | Secrets Manager with 25 seats: 12 projects, 50 secrets and 19 machine accounts                                   | redwood-analytics  | enterprise-basic | enterprise-basic |

`policy-enterprise` has no ciphers — it exists purely for testing policy enforcement.

`tde-enterprise` enables the three policies the server turns on when a trusted-device-encryption SSO config is saved: Single Organization, Require SSO, and Account recovery administration with automatic enrollment.

`key-connector-enterprise` (**Maple & Pine Trading Co**) is a SAML 2.0 SSO org on the bundled SimpleSAMLphp IdP with Key Connector as the member decryption option. The SSO config points at a Key Connector on `http://localhost:5000`, the port that the Aspire AppHost `key-connector` resource and the `KeyConnector` launch profile of the `key-connector` repo both use; start that service before you log in. The preset enables Single Organization and Require SSO, which the server requires for Key Connector. Seeded members keep their master passwords, so a User-role member who logs in through SSO is asked to migrate to Key Connector. The Owner and Admin keep their master passwords, as on the server. Wire the IdP the same way as `local-sso` (below): relay the printed org GUID, and add an `authsources.php` entry for each member you log in as. Seeding needs the `idp` container running, because the Seeder reads the IdP signing certificate from its metadata.

`default-collections-enterprise` (**Massive Dynamic**) is an enterprise org after the Organization Data Ownership policy migrated members' items. 80 members: 70 Confirmed (2 of them Admins), 4 Invited, 2 Accepted, 4 Revoked. Each Confirmed User gets a "My Items" default collection; the Owner and Admins don't, as on the server. Half the collections hold migrated items (the two largest 120 and 60, some trashed), and 14 members still have personal items waiting to migrate (`pendingMigration`). Their "My Items" stays empty, as on the server.

`secrets-manager-enterprise` is `qa.enterprise-basic` with Secrets Manager turned on for every member. It has 19 machine accounts, 22 access tokens and 112 access policies. The owner and admins see everything. `Information Technology` can write to the staging projects and read the production ones, `julian.marsh` can read one project, `liam.foster`, who is in that group, can also write to `release-deploy`, and `emma.donovan` and `caleb.hughes` see nothing. Each printed token works with `bws`; `onboarding-sandbox`'s lists no secrets. Its secrets cover each generated kind, including a 20 KB JSON value, PEM values, keys that differ between production and staging, and secrets in no project. Azurite is needed, as for every preset with the `enterprise-basic` ciphers.

`local-sso` is a clean-slate SAML 2.0 SSO org wired to the bundled SimpleSAMLphp IdP. Each seed generates a **fresh org GUID**, which the CLI prints in an "SSO wiring" block — relay its `IDP_SP_ENTITY_ID` / `IDP_SP_ACS_URL` values into `dev/.env` and restart the IdP (`docker compose --profile idp up -d`). Add `--mangle` to seed multiple SSO orgs without collisions; `--org-name` overrides the org display name and `--owner-email` overrides the owner login email (both compose with `--mangle`). Log in via the IdP as `owner` / `password` → `dana.whitfield@verdant.example` (the roster owner), who owns the department collections so the vault is populated on first login. A single no-mangle seed still matches the default `dana.whitfield@verdant.example` entry in `dev/authsources.php.example`, so only the GUID must be relayed; a mangled seed (or `--owner-email` override) prints its own authsources snippet to paste. Because the `enterprise-basic` cipher fixture carries attachments, Azurite (or a local attachment dir) must be configured to seed it. Wiring: `dev/authsources.php.example`, `dev/.env.example`.

## QA

Known users, groups, collections, and permissions you can point a client to.

```bash
dotnet run -- preset --name qa.{name} --mangle
```

| Preset                            | Org Fixture          | Roster                 | Ciphers                | Use Case                                                       |
| --------------------------------- | -------------------- | ---------------------- | ---------------------- | -------------------------------------------------------------- |
| enterprise-basic                  | redwood-analytics    | enterprise-basic       | enterprise-basic       | Standard enterprise org                                        |
| collection-permissions-enterprise | cobalt-logistics     | collection-permissions | collection-permissions | Permission edge cases                                          |
| dunder-mifflin-enterprise-full    | dunder-mifflin       | dunder-mifflin         | autofill-testing       | Large handcrafted org                                          |
| families-basic                    | adams-family         | family                 | 150 generated          | Families plan with personal vaults + reprompt                  |
| stark-free-basic                  | stark-industries     | 1 generated user       | autofill-testing       | Free plan personal vault                                       |
| zero-knowledge-labs-enterprise    | zero-knowledge-labs  | zero-knowledge-labs    | zero-knowledge-labs    | Full ZKL org with named folders, favorites and Secrets Manager |
| paper-trail-partners-team         | paper-trail-partners | paper-trail-partners   | encryption-modes (34)  | Teams org: encryption modes across a shared vault              |

`families-basic` and `stark-free-basic` mix fixtures with generated data (ciphers and personal ciphers).

`zero-knowledge-labs-enterprise` uses all three assignment types: `collectionAssignments` (ciphers to department collections), `folderAssignments` (per-user folder organization), and `favoriteAssignments` (per-user favorites).

It also has Secrets Manager turned on for every member, with projects, secrets, machine accounts, access tokens and access policies. Twelve services have a production and a staging project, and one `Team *` group owns each service: it can write to staging and read production. Log in as one of these to see each kind of access:

- The owner and admins see everything. Only they see `acquisition-review`, which nobody is granted.
- `yuki.tanaka` reads `vault-api (production)` through `Team Avengers` and can write to it through a direct grant.
- `lucia.moreno` can open the `release-deploy` machine account, but none of its projects.
- `tatiana.romanova` is in a team that owns no service. This member can read `developer-sandbox`, as all of engineering can, and has direct write grants on the `passkey-relay (development)` project and the `passkey-relay-development` machine account.
- `simone.beaumont` is in Sales, which has no grants, and sees nothing.

`qa.paper-trail-partners-team` seeds the same `encryption-modes` fixture as `individual.encryption-modes`, but into a Teams-plan org (**Paper Trail Partners**) whose owner sits in an **All-Access** group, so the owner sees all 34 ciphers. Log in as `trail.owner@papertrail.example`.

## Scale

Production-calibrated presets with density modeling. Realistic relationship patterns (group membership, collection fan-out, permission distribution, cipher assignment) across 5 tiers.

```bash
dotnet run -- preset --name scale.{name} --mangle
```

| Preset                                         | Tier | Archetype                           | Users  | Groups | Collections | Ciphers |
| ---------------------------------------------- | ---- | ----------------------------------- | ------ | ------ | ----------- | ------- |
| xs-central-perk                                | XS   | Family starter                      | 6      | 2      | 10          | 200     |
| sm-balanced-planet-express                     | SM   | Small balanced                      | 50     | 8      | 100         | 750     |
| sm-highperm-bluth-company                      | SM   | Small hierarchical                  | 50     | 4      | 25          | 500     |
| sm-migrated-cyberdyne                          | SM   | Large org shape at 1/10             | 504    | 47     | 600         | 6,090   |
| md-balanced-sterling-cooper                    | MD   | Mid-market balanced                 | 250    | 50     | 500         | 5,000   |
| md-highcollection-umbrella-corp                | MD   | Collection-heavy                    | 200    | 8      | 800         | 3,000   |
| md-migrated-cyberdyne                          | MD   | Large org shape at 1/4              | 1,260  | 116    | 1,500       | 15,225  |
| md-migrated-meridian-clinics                   | MD   | Mid-migration, exact default items  | 400    | 40     | 800         | 4,000   |
| lg-balanced-wayne-enterprises                  | LG   | Large balanced                      | 1,000  | 100    | 2,000       | 10,000  |
| lg-highperm-tyrell-corp                        | LG   | High permission density             | 2,500  | 75     | 2,300       | 17,000  |
| lg-migrated-cyberdyne                          | LG   | Large org shape at 1/2              | 2,520  | 233    | 3,000       | 30,450  |
| lg-migrated-meridian-health                    | LG   | Post-migration, exact default items | 1,500  | 150    | 3,000       | 15,000  |
| xl-highperm-weyland-yutani                     | XL   | Mega corp, many groups              | 5,000  | 500    | 1,200       | 15,000  |
| xl-broad-initech                               | XL   | Mega corp, many collections         | 10,000 | 5      | 12,000      | 15,000  |
| xl-migrated-cyberdyne-premigration             | XL   | Large org, mid-migration            | 5,040  | 465    | 6,000       | 60,900  |
| xl-migrated-cyberdyne                          | XL   | Large org, post-migration           | 5,040  | 465    | 6,000       | 60,900  |
| xl-migrated-cyberdyne-200k-default-collections | XL   | 200k, growth in default collections | 5,040  | 465    | 6,000       | 60,900  |
| xl-migrated-cyberdyne-200k-shared              | XL   | 200k, growth in shared              | 5,040  | 465    | 6,000       | 149,800 |

**Notes:**

- The XS preset uses `families-annually`, which hides the Groups UI even though the seeder creates groups.
- **Cipher types**: Eight presets use `realistic` (60% Login, 14% SecureNote, 11% Card, 9% Identity, 3% SSHKey). `realistic`, `documentationHeavy` and `developerFocused` each give Bank Account, Driver's License and Passport 1%. `allTypes` gives them 5% each, and no shipped preset uses it. The seven `*-migrated-cyberdyne*` presets set production-calibrated weights (95% Login, 4.6% SecureNote). Sterling Cooper and Umbrella Corp set custom weights that give Bank Account, Driver's License and Passport 2% each: Sterling Cooper keeps a realistic mix (57% Login, 14% SecureNote) and Umbrella Corp a documentation-heavy one (38/38 Login/SecureNote). Tyrell Corp uses `developerFocused` (50% Login, 20% SSHKey).
- **Personal ciphers**: Sterling Cooper and Wayne Enterprises use the `realistic` personal cipher shape. Weyland-Yutani uses `lightUsage`. Use `heavyUsage` only for small/mid orgs — at XL scale it produces 300K+ ciphers and will timeout. `pendingMigration` models personal items still waiting for the Organization Data Ownership migration: ~80% of confirmed members have none and a few have over 1,000 (`features.default-collections-enterprise`, `xl-migrated-cyberdyne-premigration` and `md-migrated-meridian-clinics` use it). Personal ciphers take the preset's `density.cipherTypes` mix, or `realistic` when it sets none.
- **Folders**: Wayne Enterprises uses `enterprise` folder distribution. Weyland-Yutani uses `minimal`.
- **Archive & delete**: The eleven density presets set `cipherAssignment.deletedRate` (2-5%, capped at 25) and `archivedRate` (4-8%, capped at 50), tuned to each org's orphan-rate/permission story — tidier orgs (Central Perk) trend lower, locked-down/hierarchical orgs (Bluth Company, Tyrell Corp) and Initech's high-orphan mega-dump trend higher; the Meridian pair copies Wayne Enterprises' rates. Both rates apply to org ciphers (archived-for a round-robin-selected org member); the four presets with personal ciphers enabled (Sterling Cooper, Wayne Enterprises, Weyland-Yutani, Meridian Health Clinics) apply the same rates a second time against their personal-cipher pool, so those four seed archived/deleted items in both places. `xl-migrated-cyberdyne-premigration` does the same with `deletedRate` only (no `archivedRate`), so its personal pool gets deleted items but no archived ones.
- **`md-migrated-cyberdyne`** (1/4) and **`lg-migrated-cyberdyne`** (1/2) scale `xl-migrated-cyberdyne` down the way `sm-migrated-cyberdyne` does at 1/10, keeping team-sized group and collection sizes, for environments where the XL org is too slow to seed or browse: ~254k and ~460k member-item pairs, about 9–10% from non-confirmed members. Groups per confirmed member P50/P90/P99 stay at 1/3/6.
- **`xl-migrated-cyberdyne-premigration`** is the same org earlier in the migration: identical shared collections, groups and grants (same seed, so the same ~976k live pairs), but only ~23% of default collections are non-empty (~37k items) and ~25k personal items are still waiting in members' own vaults (`density.personalCiphers.shape: pendingMigration`: ~780 holders, 3 with over 1,000). Together with `xl-migrated-cyberdyne` and `xl-migrated-cyberdyne-200k-default-collections` it covers before, after and 4x growth of the migration.
- **`xl-migrated-cyberdyne-200k-default-collections`** and **`xl-migrated-cyberdyne-200k-shared`** take the same org to ~200k active org items, two ways. **default-collections** grows only the default collections (about 45% of members non-empty, a tail up to 7,200 items): member-item pairs don't move (~976k) and shared-collection sync is unchanged. It exercises org-wide volume and default collections. **shared** grows shared collections ~2.5× under the same groups and grants (largest collection ~4.5k items): member-item pairs reach ~2.6M. It is the worst case for sync and the member-access report. Each uses its own email domain, so both can share one database with `xl-migrated-cyberdyne`.
- **Cyberdyne database support.** `sm-migrated-cyberdyne`, `md-migrated-cyberdyne` and `xl-migrated-cyberdyne-200k-shared` build on PostgreSQL, MySQL, MariaDB and SQL Server in the seeded-database workflow; the other Cyberdyne presets have only been seeded on SQL Server. Locally they seed in ~10 s (sm, md), ~20 s (lg) and 30–65 s (xl and its variants). The workflow's default preset list leaves them out, but `preset=all` builds every organization and individual preset, these included, on all four databases.
- **`lg-migrated-meridian-health`** and **`md-migrated-meridian-clinics`** are Organization Data Ownership orgs with no `accessShape`. They copy Wayne Enterprises' density shapes and rates (membership, collection fan-out, permissions, cipher assignment, user collections, folders) but not its personal ciphers: Wayne uses `realistic`, LG has none and MD uses `pendingMigration`. LG is post-migration (no personal items) and fixes the default collections at exactly 18,000 active items with `targetActiveItems`. MD is mid-migration: `pendingMigration` personal items keep about 70 members' default collections empty. Both use `defaultCollections.sizing: quantile`, which makes the default-collection totals the same for every seed. The LG target and both size shapes are synthetic, not calibrated to production. Without `accessShape` the loader seeds default collections with a fixed seed of 1, so these presets test the knobs, the exact target and pending members, not seed independence.

For per-preset expected values and verification queries, see [verification.md](verification.md).

## Individual

Individual user accounts with no organization. Useful for testing personal vault features.

```bash
dotnet run -- preset --name individual.{name} --mangle
```

| Preset           | Account Type  | Folders | Ciphers      | Assignments |
| ---------------- | ------------- | ------- | ------------ | ----------- |
| free             | Free          | —       | 0            | —           |
| premium          | Premium (1GB) | —       | 0            | —           |
| blob-migration   | Premium (1GB) | —       | 7 (fixture)  | —           |
| encryption-modes | Premium (1GB) | —       | 34 (fixture) | —           |

`free` and `premium` create accounts with no vault data — useful for testing account setup flows. Cipher count is set to 0 (TBD).

`encryption-modes` seeds 34 ciphers spanning all eight cipher types (login, card, identity, secure note, SSH key, bank account, driver's license, passport), both cipher-encryption modes (user-key and cipher-key), all three attachment schemes (v0/v1/v2), and some archived/deleted items. The same fixture is seeded into an org vault by `qa.paper-trail-partners-team` (see QA above).

**Login emails:** `free` uses `freeuser@individual.example`; `premium` uses `premuser@individual.example`; `blob-migration` uses `blobmigration@individual.example`; `encryption-modes` uses `encryptionmodes@individual.example`.

## Provider

A provider with its admin and client organizations. Provider presets make no Stripe calls, and they fail on a self-hosted instance, where providers cannot exist. The seeded-database workflow builds in self-hosted mode, so `preset=all` leaves them out.

```bash
dotnet run -- preset --name provider.{name} --mangle
```

| Preset | Provider    | Type | Clients                                                                     |
| ------ | ----------- | ---- | --------------------------------------------------------------------------- |
| msp    | Reynholm IT | MSP  | Client 1 (Teams) and Client 2 (Enterprise), 6 seats and 10 vault items each |

**Login emails:** the provider admin is `admin@reynholm.example`, and the client owners are `owner@client1.reynholm.example` and `owner@client2.reynholm.example`.

A provider preset sets only `name`, `domain`, `type` and `clients`, plus the top-level `kdfIterations`. For service users, extra admins or other seat minimums, use the [`provider` command](../../../SeederUtility/README.md#provider---seed-a-managed-service-provider-business-unit-or-reseller).

## Validation

Algorithm verification for seeder development. Not for general use.

```bash
dotnet run -- preset --name validation.{name} --mangle
```

| Preset                             | Tests                                                                        |
| ---------------------------------- | ---------------------------------------------------------------------------- |
| density-modeling-power-law-test    | PowerLaw group membership, fan-out, permissions, orphans                     |
| density-modeling-mega-group-test   | MegaGroup membership, FrontLoaded fan-out, all-group access                  |
| density-modeling-empty-groups-test | EmptyGroupRate exclusion from CollectionGroup                                |
| density-modeling-no-density-test   | Backward compatibility (no density block = original behavior)                |
| secrets-manager-generation-test    | 200 generated secrets of every kind over 12 projects, and 8 machine accounts |

For expected values and verification queries, see [verification.md](verification.md). The expected rows for `secrets-manager-generation-test` are in [regression.md](regression.md).
