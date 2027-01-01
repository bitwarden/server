# Bitwarden Database Seeder

A class library for generating and inserting properly encrypted test data into Bitwarden databases.

## Domain Taxonomy

### Cipher Encryption States

| Term           | Description                                          | Stored in DB? |
| -------------- | ---------------------------------------------------- | ------------- |
| **CipherView** | Plaintext/decrypted form. Human-readable data.       | Never         |
| **Cipher**     | Encrypted form. All sensitive fields are EncStrings. | Yes           |

The "View" suffix always denotes plaintext. No suffix means encrypted.

### Encryption Schemes

Seeded ciphers and attachments reproduce Bitwarden's historical encryption schemes across two independent axes, so clients exercise every decrypt branch. Fixtures select them with `cipherEncryption` and `attachmentVersion`.

| Axis              | Fixture key         | Values                            | Meaning                                                                                                          |
| ----------------- | ------------------- | --------------------------------- | ---------------------------------------------------------------------------------------------------------------- |
| Cipher encryption | `cipherEncryption`  | `userKey` (default) · `cipherKey` | `Cipher.Key` null, fields under the vault key · per-cipher key wrapped by the vault key                          |
| Attachment scheme | `attachmentVersion` | `v0` · `v1` · `v2`                | no attachment key (bytes+name under vault key) · attachment key wrapped by vault key · wrapped by the cipher key |

**Invariant:** a cipher and its attachments use the same strategy — a `v2` attachment requires a `cipherKey` host; `v0`/`v1` require a `userKey` host.

Generated ciphers (not fixtures) mix both cipher encryption values: the `CipherComposer.ItemKeysPer100` share of the items of each type (see [Data/README.md](Data/README.md#calibrated-login-rates)) get a `cipherKey`, the rest stay `userKey`.

> **Not the same as account "Encryption V1/V2".** The attachment `v0/v1/v2` axis is about attachment key wrapping. Everything the seeder emits is Encryption-V1 (AES-256-CBC-HMAC, type-2 EncString) — there is no XChaCha20/COSE (Encryption V2) path. See the [cryptography guide](https://contributing.bitwarden.com/architecture/cryptography/crypto-guide).

### Data Structure Differences

**SDK Structure (nested):**

```json
{ "name": "2.x...", "login": { "username": "2.y...", "password": "2.z..." } }
```

**Server Structure (flat, stored in Cipher.Data):**

```json
{ "Name": "2.x...", "Username": "2.y...", "Password": "2.z..." }
```

The seeder transforms SDK output to server format before database insertion.

### Project Structure

The Seeder is organized around six core patterns, each with a specific responsibility:

#### Pipeline

**Purpose:** Composable architecture for fixture-based and generated seeding.

**When to use:** New bulk operations, especially with presets. Provides ultimate flexibility.

**Flow**: Preset JSON or options → RecipeOrchestrator → PresetLoader (presets only) → RecipeBuilder → steps (sync or async) → RecipeExecutor → SeederContext → BulkCommitter → post-commit steps

Provider presets don't use the Pipeline. `ProviderRecipe` reads them.

BulkCopy bypasses the repository decorators that record `PlayItem` rows, so `BulkCommitter` writes those rows itself when a play ID is set.

**Why this architecture wins**:

- **Infrastructure as Code**: JSON presets define complete scenarios
- **Mix & Match**: Fixtures + generation in one preset
- **Extensible**: Add entity types via new step implementations

**Step order**: steps run in the order the builder registers them.

- **Organization presets**: `OrganizationPresetRegistrations.InStepOrder` orders the blocks, and the builder calls inside each `Register` order the steps in a block. `PresetLoader` adds the Stripe step last.
- **Individual presets**: `PresetLoader` sets the order.
- **The `organization` and `individual` commands**: `RecipeOrchestrator` sets the order.

**Files**: `Pipeline/` folder

#### Factories

**Purpose:** Create individual domain entities with cryptographically correct encrypted data.

**When to use:** Need to create ONE entity (user, cipher, collection) with proper encryption.

**Key characteristics:**

- Create ONE entity per method call
- Handle encryption/transformation internally
- Stateless (except for SDK service dependency)
- Do NOT interact with database directly

**Naming:** `{Entity}Seeder` with `Create()` methods

**Pipeline cipher path:** Each cipher factory accepts a single `CipherSeed` parameter. `CipherSeed.FromSeedItem()` converts a deserialized `SeedVaultItem` into a `CipherSeed` for the pipeline path.

#### Recipes

**Purpose:** Orchestrate cohesive bulk operations using BulkCopy for performance.

**When to use:** Need to create MANY related entities as one cohesive operation.

**Key characteristics:**

- Orchestrate multiple entity creations as a cohesive operation
- Use BulkCopy for performance optimization
- Interact with database directly
- Compose Factories for individual entity creation
- **SHALL have one public entry-point name** that executes the complete recipe: `Seed()` if synchronous, `SeedAsync()` if it returns a Task. Overload it for a different input, as `OrganizationRecipe` does for a preset name and for options. Everything else stays private
- Pipeline-backed Recipes (`OrganizationRecipe`, `IndividualUserRecipe`) take one `SeederDependencies` and create entities through `RecipeOrchestrator` steps. The direct-to-database Recipes take a `DatabaseContext` and the services they need
- `ProviderRecipe` seeds its clients through `OrganizationRecipe`. It saves the provider and its members through repositories instead of BulkCopy, because they are only a few rows

**Naming:** `{DomainConcept}Recipe`, with `Seed()` when synchronous or `SeedAsync()` when async. Sharing the `SeedAsync()` name with Scenes is fine — the type suffix distinguishes the patterns.

#### Models

**Purpose:** DTOs that transform plaintext cipher data into encrypted form for database storage.

**When to use:** Need to convert `CipherViewDto` to `EncryptedCipherDto` during the encryption pipeline.

**Key characteristics:**

- Pure data structures (DTOs)
- No business logic
- Handle serialization/deserialization (camelCase ↔ PascalCase)
- Mark encryptable fields with `[EncryptProperty]` attribute

#### Scenes

**Purpose:** Create complete, isolated test scenarios for integration tests.

**When to use:** Need a complete test scenario with proper ID mangling for test isolation.

**Key characteristics:**

- Complete, realistic test scenarios with ID mangling for isolation
- Receive mangling service via DI — returns a map of original→mangled values for assertions
- CAN modify database state
- `PresetScene` seeds a preset over HTTP. It creates its own mangling service, because its request decides whether to mangle

**Naming:** `{Scenario}Scene` with a `SeedAsync()` method

#### Queries

**Purpose:** Read-only data retrieval for test assertions and verification.

**When to use:** Need to READ existing seeded data for verification or follow-up operations.

**Key characteristics:**

- Read-only (no database modifications)
- Return typed data for test assertions

**Naming:** `{DataToRetrieve}Query` with an `Execute()` method

#### Data

**Purpose:** Reusable, realistic test data collections that provide the foundation for cipher generation.

**When to use:** Need realistic data for cipher content (company names, passwords, usernames).

**Key characteristics:**

- Static readonly arrays and classes
- Deterministic (seeded randomness for reproducibility)
- `GeographicRegion` sets the name locale for login usernames, the card brands, identity names, titles, addresses, country code and SSN format, and the locales and issuing countries of bank accounts, driver's licenses and passports
- Enums provide the public API

See `Data/README.md` for Generators and Distributions details.

#### Services

**Purpose:** Injectable services that provide cross-cutting functionality via dependency injection.

Context-aware string mangling for test isolation. Adds a unique id to emails as a plus-address tag (`user+a1b2c3d4@domain`) and to other strings as a prefix (`a1b2c3d4-name`) for collision-free test data. Mail to a mangled email reaches the original mailbox at providers that support plus addressing. Enabled via `--mangle` CLI flag (SeederUtility) or application settings (SeederApi).

## Rust SDK Integration

The seeder uses FFI calls to the Rust SDK for cryptographically correct encryption:

```
SeedVaultItem → CipherSeed.FromSeedItem() → {Type}CipherSeeder.Create() → CipherViewDto
CipherViewDto → encrypt_fields, or encrypt_fields_with_cipher_key for an item with its own key → EncryptedCipherDto → Server Format
```

`[EncryptProperty]` attributes choose the fields to encrypt. `Factories/CipherEncryption.cs` and `Models/EncryptedCipherDtoExtensions.cs` hold the code every path shares.

This ensures seeded data can be decrypted and displayed in the actual Bitwarden clients.
