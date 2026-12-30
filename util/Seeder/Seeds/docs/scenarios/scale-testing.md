# Will my code survive at 250 / 1,000 / 5,000+ users?

> "I think this will scale, but I have no way to verify."

## Quick start

Pick the tier that matches your concern:

```bash
# 250 users, 50 groups, 500 collections, 5K ciphers
dotnet run -- preset --name scale.md-balanced-sterling-cooper --mangle

# 1,000 users, 100 groups, 2K collections, 10K ciphers
dotnet run -- preset --name scale.lg-balanced-wayne-enterprises --mangle

# 5,000 users, 500 groups, 1.2K collections, 15K ciphers
dotnet run -- preset --name scale.xl-highperm-weyland-yutani --mangle
```

## What you get

These presets go beyond row counts. They model realistic group sizes (a few large groups, many small ones), varied permission types (readOnly, manage, hidePasswords), unassigned ciphers, and items belonging to multiple collections. The data shape mirrors real enterprise customers.

This is the difference between "25K users with 5 groups" (useless) and "250 users with 50 groups across 500 collections where group sizes vary realistically" (the bug finder).

The owner email is printed in the CLI output — log in with password `asdfasdfasdf`.

## Who this is for

Anyone touching queries, list views, API endpoints, or anything that multiplies across users, groups, and collections.

## Variations

The full scale catalog is in [presets.md](../presets.md#scale). Other shapes worth knowing:

| Shape                                        | Preset                                  | Why                                            |
| -------------------------------------------- | --------------------------------------- | ---------------------------------------------- |
| Collection-heavy (800 collections, 8 groups) | `scale.md-highcollection-umbrella-corp` | Few groups managing many collections              |
| High permission density                      | `scale.lg-highperm-tyrell-corp`         | 2,500 users with heavily skewed permissions       |
| Mega corp, many collections                  | `scale.xl-broad-initech`                | 10K users, 12K collections, most ciphers unassigned |
| Production-shaped large org, post-migration  | `scale.xl-migrated-cyberdyne`           | Access shape calibrated to a large EU org: 5K users, overlapping groups, default collections, ~1M Access Intelligence member-item pairs; see [access-shape.md](../access-shape.md) |
| Same shape at 1/10                           | `scale.sm-migrated-cyberdyne`           | 500 users, ~12k items, ~93k member-item pairs; seeds in seconds |
| Same shape at 1/4 and 1/2                    | `scale.md-migrated-cyberdyne` / `scale.lg-migrated-cyberdyne` | 1.3K / 2.5K users, ~30k / ~61k items, ~254k / ~460k member-item pairs |
| Same org before the migration finished       | `scale.xl-migrated-cyberdyne-premigration` | Same shared access, fewer default collection items, ~25k personal items still to migrate |
| Same org at ~200k items                      | `scale.xl-migrated-cyberdyne-200k-shared` / `scale.xl-migrated-cyberdyne-200k-default-collections` | Worst case for sync and Access Intelligence / growth in default collections only |
| ODO org without access shape, exact default-collection totals | `scale.lg-migrated-meridian-health` / `scale.md-migrated-meridian-clinics` | Exactly 18,000 active default-collection items (LG) / 2,776 with ~70 members still holding personal items (MD), the same on every reseed |
| Logins for many distinct users (load tests)  | Any organization preset above with `--output json` | Prints each user's email, master password hash and decrypted user key as JSON, plus the decrypted organization key, and the organization API key on plans that have one; see [Credentials as JSON](../../../../SeederUtility/README.md#credentials-as-json) |
| Seeding from CI, without the CLI | Any preset above through the SeederApi's `PresetScene` | Seeds over HTTP and returns the same credentials document; see [Seeding a Preset](../../../../SeederApi/README.md#scene-reference) for the request and the [CLI reference](../../../../SeederUtility/README.md) for the options only the CLI has |
