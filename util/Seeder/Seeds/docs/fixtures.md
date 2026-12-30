# Writing Fixtures

Hand-crafted JSON fixtures for Bitwarden Seeder test data. Add a `$schema` line for editor validation.

Fixtures are independent building blocks — they never reference each other. The preset is the only layer that composes fixtures together and defines cross-cutting relationships (folder assignments, favorites, etc.). See [architecture.md](architecture.md) for the full picture.

## Organizations

Just a name and domain. Domains must use `.example` (RFC 2606 — guaranteed unresolvable, safe for email pipelines). Plan type and seats are defined in presets, not here.

See: `fixtures/organizations/redwood-analytics.json`

## Rosters

Users, groups, and collections for an org.

- Users have a `firstName`, `lastName`, and `role` (`owner`, `admin`, `user`, `custom`)
- The Seeder derives emails as `firstName.lastName@domain` unless a user overrides it, so `"Family"` + `"Mom"` at domain `acme.example` becomes `family.mom@acme.example` or `family.mom+a1b2c3d4@acme.example` with mangling
- Users can optionally set `"email"` to override the derived address — use it for memorable logins (`dev-roles.json` gives its four role accounts `owner@bw.example`, `admin@bw.example`, …). Group and collection references still resolve by the `firstName.lastName` prefix, so only the stored address changes; two users resolving to the same final email fails the seed by roster name
- Groups reference users by that same email prefix (e.g. `"family.mom"`)
- Collections assign permissions to groups or individual users (`readOnly`, `hidePasswords`, `manage` — all default false)
- Users can optionally declare `"folders": ["Banking", "Work"]` — each name becomes an encrypted Folder entity for that user

See: `starter-team.json` (minimal), `family.json` (groups + collections), `dunder-mifflin.json` (58-user enterprise)

## Ciphers

Vault items. Each item needs a `type` and `name`.

The `type` is one of `login`, `card`, `identity`, `secureNote`, `sshKey`, `bankAccount`, `driversLicense` or `passport`, and each item except `secureNote` carries the block of the same name. A bank account's `accountType` uses the clients' camelCase values, such as `checking` or `moneyMarket`.

See: `fixtures/ciphers/enterprise-basic.json`, `fixtures/ciphers/dev-playground.json` (every type)

## Secrets

Secrets Manager projects, secrets and machine accounts, in plaintext. The Seeder encrypts them with the organization key.

- `projects` lists each project by `name`. Names must be unique, because secrets and grants refer to them by name
- Each secret needs a `key` and a `value`, and can have a `note`
- `project` names the one project a secret is in, which must be listed in `projects`. Leave it out for a secret in no project
- Keys are POSIX variable names such as `DATABASE_URL`. The same key can appear in several projects, as one setting does in two environments
- `machineAccounts` is optional. Each has a unique `name`, and can have `accessTokens` (a `name` each) and `grants`
- A machine account's `grants` name projects from `projects`. `read` defaults to true and must stay true; `write` defaults to false. Grants to members and groups go in the preset's `secretsManagerGrants`, because a secrets fixture doesn't know the roster
- Lengths are limited to what the web vault accepts: 500 characters for a key or a machine account name, 80 for an access token name, 25,000 for a value and 7,000 for a note
- Values must be obviously fake: hosts end in `.example`, tokens end in `EXAMPLE` without a real vendor's prefix, and PEM headers say `FAKE`

A preset that uses a secrets fixture also needs `organization.secretsManager`.

See: `fixtures/secrets/enterprise-basic.json`, `fixtures/secrets/zero-knowledge-labs.json` (large, with values at each length limit)

## Naming Conventions

| Element     | Pattern            | Example               |
| ----------- | ------------------ | --------------------- |
| File names  | kebab-case         | `banking-logins.json` |
| Item names  | Title case, unique | `Chase Bank Login`    |
| User refs   | firstName.lastName | `jane.doe`            |
| Org domains | .example           | `acme.example`        |

## Validation

Your editor validates against `$schema` automatically. Build also catches schema violations:

```bash
dotnet build util/Seeder/Seeder.csproj
```

## Security

- Use fictional names/addresses
- Never commit real passwords or PII
- Never seed production databases
