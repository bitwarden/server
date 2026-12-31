using Bit.Core.Billing.Enums;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Services;
using Bit.SeederApi.IntegrationTest.Steps;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Pipeline;

public class PresetValidatorTests
{
    private const string _presetPrefix = "presets.";
    private const string _policyEnterprise = "features.policy-enterprise";
    private const string _ssoEnterprise = "features.sso-enterprise";
    private const string _keyConnectorEnterprise = "features.key-connector-enterprise";
    private const string _sterlingCooper = "scale.md-balanced-sterling-cooper";
    private const string _defaultCollectionsEnterprise = "features.default-collections-enterprise";
    private const string _smCyberdyne = "scale.sm-migrated-cyberdyne";
    private const string _enterpriseBasic = "qa.enterprise-basic";

    private readonly SeedReader _reader = new();

    [Fact]
    public void Policies_EnableAll_Throws()
    {
        var preset = ReadPreset(_policyEnterprise);
        preset = preset with { Policies = preset.Policies! with { EnableAll = true } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _policyEnterprise, _reader));

        Assert.Contains("'policies.enableAll'/'except', which are not supported", ex.Message);
    }

    [Fact]
    public void Policies_UnknownName_Throws()
    {
        var preset = ReadPreset(_policyEnterprise);
        preset = preset with { Policies = preset.Policies! with { Enable = [.. preset.Policies.Enable!, "require2fa"] } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _policyEnterprise, _reader));

        Assert.Contains("unknown policy 'require2fa'", ex.Message);
    }

    [Fact]
    public void Policies_EnabledAndDisabled_Throws()
    {
        var preset = ReadPreset(_policyEnterprise);
        preset = preset with { Policies = preset.Policies! with { Disable = ["masterPassword"] } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _policyEnterprise, _reader));

        Assert.Contains("lists MasterPassword in both 'policies.enable' and 'policies.disable'", ex.Message);
    }

    [Fact]
    public void Policies_RepeatedInOneList_Throws()
    {
        var preset = ReadPreset(_policyEnterprise);
        preset = preset with { Policies = preset.Policies! with { Enable = [.. preset.Policies.Enable!, "MasterPassword"] } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _policyEnterprise, _reader));

        Assert.Contains("lists MasterPassword more than once in 'policies.enable'", ex.Message);
    }

    [Fact]
    public void Policies_DataForUnlistedType_Throws()
    {
        var preset = ReadPreset(_policyEnterprise);
        preset = preset with
        {
            Policies = preset.Policies! with { Enable = preset.Policies.Enable!.Where(n => n != "masterPassword").ToList() }
        };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _policyEnterprise, _reader));

        Assert.Contains("'policies.data' for MasterPassword, which is in neither", ex.Message);
    }

    [Fact]
    public void Policies_RequireSsoWithoutSingleOrg_Throws()
    {
        var preset = ReadPreset(_ssoEnterprise);
        preset = preset with { Policies = preset.Policies! with { Enable = ["requireSso"] } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _ssoEnterprise, _reader));

        Assert.Contains("enables RequireSso without singleOrg", ex.Message);
    }

    [Fact]
    public void Sso_KeyConnectorPreset_Passes()
    {
        var preset = ReadPreset(_keyConnectorEnterprise);

        PresetValidator.Validate(preset, _keyConnectorEnterprise, _reader);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("localhost:5000")]
    [InlineData("ftp://localhost:5000")]
    public void Sso_KeyConnectorWithoutValidUrl_Throws(string? keyConnectorUrl)
    {
        var preset = ReadPreset(_keyConnectorEnterprise);
        preset = preset with { Sso = preset.Sso! with { KeyConnectorUrl = keyConnectorUrl } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _keyConnectorEnterprise, _reader));

        Assert.Contains("without a valid 'sso.keyConnectorUrl'", ex.Message);
    }

    [Fact]
    public void Sso_KeyConnectorUrlWithoutKeyConnector_Throws()
    {
        var preset = ReadPreset(_keyConnectorEnterprise);
        preset = preset with { Sso = preset.Sso! with { EncryptionType = "masterPassword" } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _keyConnectorEnterprise, _reader));

        Assert.Contains("'sso.encryptionType' is not 'keyConnector'", ex.Message);
    }

    [Fact]
    public void Sso_KeyConnectorWithOidc_Throws()
    {
        var preset = ReadPreset(_keyConnectorEnterprise);
        preset = preset with { Sso = preset.Sso! with { Provider = "oidc" } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _keyConnectorEnterprise, _reader));

        Assert.Contains("set 'sso.provider' to 'saml'", ex.Message);
    }

    [Fact]
    public void Sso_KeyConnectorOnTeamsPlan_Throws()
    {
        var preset = ReadPreset(_keyConnectorEnterprise);
        preset = preset with { Organization = preset.Organization! with { PlanType = "teams-annually" } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _keyConnectorEnterprise, _reader));

        Assert.Contains("can't use Key Connector", ex.Message);
    }

    [Theory]
    [InlineData(new[] { "singleOrg" }, "RequireSso")]
    [InlineData(new string[0], "SingleOrg, RequireSso")]
    public void Sso_KeyConnectorWithoutRequiredPolicies_Throws(string[] enable, string missing)
    {
        var preset = ReadPreset(_keyConnectorEnterprise);
        preset = preset with { Policies = preset.Policies! with { Enable = [.. enable] } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _keyConnectorEnterprise, _reader));

        Assert.Contains($"without {missing}", ex.Message);
    }

    [Fact]
    public void Users_StatusMixWithRealisticStatusMix_Throws()
    {
        var preset = ReadPreset(_sterlingCooper);
        preset = preset with { Users = preset.Users! with { StatusMix = new SeedPresetStatusMix { Confirmed = 1 } } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _sterlingCooper, _reader));

        Assert.Contains("sets both 'users.statusMix' and 'users.realisticStatusMix'", ex.Message);
    }

    [Fact]
    public void Users_StatusMixWithoutPositiveWeight_Throws()
    {
        var preset = ReadPreset(_sterlingCooper);
        preset = preset with
        {
            Users = preset.Users! with { RealisticStatusMix = false, StatusMix = new SeedPresetStatusMix() }
        };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _sterlingCooper, _reader));

        Assert.Contains("'users.statusMix' with no positive weight", ex.Message);
    }

    [Fact]
    public void Users_StatusMixWithNegativeWeight_Throws()
    {
        var preset = ReadPreset(_sterlingCooper);
        preset = preset with
        {
            Users = preset.Users! with
            {
                RealisticStatusMix = false,
                StatusMix = new SeedPresetStatusMix { Confirmed = 1, Accepted = -0.5 }
            }
        };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _sterlingCooper, _reader));

        Assert.Contains("'users.statusMix' with a negative weight for accepted", ex.Message);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    public void Users_AdminCountOutsideRange_Throws(int adminCount)
    {
        var preset = ReadPreset(_sterlingCooper);
        preset = preset with { Users = preset.Users! with { Count = 10, AdminCount = adminCount } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _sterlingCooper, _reader));

        Assert.Contains($"'users.adminCount' {adminCount}; it must be between 0 and 'users.count'", ex.Message);
    }

    [Fact]
    public void DefaultCollections_WithoutOrganizationDataOwnership_Throws()
    {
        var preset = ReadPreset(_defaultCollectionsEnterprise);
        preset = preset with { Policies = preset.Policies! with { Enable = ["singleOrg"], Data = null } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _defaultCollectionsEnterprise, _reader));

        Assert.Contains("has 'defaultCollections' but doesn't enable organizationDataOwnership", ex.Message);
    }

    [Fact]
    public void DefaultCollections_NonEnterprisePlan_Throws()
    {
        var preset = ReadPreset(_defaultCollectionsEnterprise);
        preset = preset with { Organization = preset.Organization! with { PlanType = "teams-annually" } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _defaultCollectionsEnterprise, _reader));

        Assert.Contains("has 'defaultCollections' on plan 'teams-annually', which has no My Items", ex.Message);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    public void DefaultCollections_NonEmptyRateOutsideRange_Throws(double nonEmptyRate)
    {
        var preset = ReadPreset(_defaultCollectionsEnterprise);
        preset = preset with { DefaultCollections = preset.DefaultCollections! with { NonEmptyRate = nonEmptyRate } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _defaultCollectionsEnterprise, _reader));

        Assert.Contains("'defaultCollections.nonEmptyRate'", ex.Message);
        Assert.Contains("it must be between 0 and 1", ex.Message);
    }

    [Fact]
    public void DefaultCollections_NegativeDeletedRate_Throws()
    {
        var preset = ReadPreset(_defaultCollectionsEnterprise);
        preset = preset with { DefaultCollections = preset.DefaultCollections! with { DeletedRate = -0.1 } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _defaultCollectionsEnterprise, _reader));

        Assert.Contains("'defaultCollections.deletedRate'", ex.Message);
        Assert.Contains("it must be 0 or more", ex.Message);
    }

    [Fact]
    public void DefaultCollections_UnknownSizing_Throws()
    {
        var preset = ReadPreset(_defaultCollectionsEnterprise);
        preset = preset with { DefaultCollections = preset.DefaultCollections! with { Sizing = "bogus" } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _defaultCollectionsEnterprise, _reader));

        Assert.Contains("'defaultCollections.sizing' 'bogus'", ex.Message);
        Assert.Contains("valid values are Sampled, Quantile", ex.Message);
    }

    [Fact]
    public void DefaultCollections_LargestEntryBelowOne_Throws()
    {
        var preset = ReadPreset(_defaultCollectionsEnterprise);
        preset = preset with { DefaultCollections = preset.DefaultCollections! with { Largest = [120, 0] } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _defaultCollectionsEnterprise, _reader));

        Assert.Contains("'defaultCollections.largest' entries 0; every entry must be at least 1", ex.Message);
    }

    [Fact]
    public void DefaultCollections_SizesWithoutPositiveWeight_Throws()
    {
        var preset = ReadPreset(_defaultCollectionsEnterprise);
        preset = preset with
        {
            DefaultCollections = preset.DefaultCollections! with
            {
                Sizes = [new SeedPresetSizeBucket { Min = 1, Max = 5, Weight = 0 }]
            }
        };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _defaultCollectionsEnterprise, _reader));

        Assert.Contains("'defaultCollections.sizes' with no positive weight", ex.Message);
    }

    [Fact]
    public void AccessShape_GroupsWithoutShapeGroups_Throws()
    {
        var preset = ReadPreset(_sterlingCooper);
        preset = preset with { AccessShape = new SeedPresetAccessShape() };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _sterlingCooper, _reader));

        Assert.Contains("has 'groups' and 'accessShape' but no 'accessShape.groups'", ex.Message);
    }

    [Theory]
    [InlineData("density.membership")]
    [InlineData("density.collectionFanOut")]
    [InlineData("density.directAccessRatio")]
    [InlineData("density.userCollections")]
    [InlineData("density.cipherAssignment.skew")]
    [InlineData("density.cipherAssignment.multiCollectionRate")]
    [InlineData("density.cipherAssignment.maxCollectionsPerCipher")]
    public void AccessShape_WithReplacedDensitySetting_Throws(string setting)
    {
        var preset = ShapedPreset(DensityWith(setting));

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _sterlingCooper, _reader));

        Assert.Contains($"uses 'accessShape', which replaces {setting}.", ex.Message);
    }

    [Fact]
    public void AccessShape_WithRosterAndCollections_Throws()
    {
        var preset = ShapedPreset(new SeedPresetDensity()) with { Roster = new SeedPresetRoster { Fixture = "starter-team" } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _sterlingCooper, _reader));

        Assert.Contains("has 'roster' and 'accessShape' with 'collections'", ex.Message);
    }

    [Fact]
    public void AccessShape_WithCipherTypesAndOrphanRate_Passes()
    {
        var preset = ShapedPreset(new SeedPresetDensity
        {
            CipherTypes = new SeedPresetCipherTypes { Preset = "realistic" },
            CipherAssignment = new SeedPresetCipherAssignment { OrphanRate = 0.08 },
        });

        PresetValidator.Validate(preset, _sterlingCooper, _reader);
    }

    [Theory]
    [InlineData("accessShape.collections")]
    [InlineData("accessShape.groupGrants")]
    [InlineData("accessShape.directGrants")]
    [InlineData("accessShape.inactiveAccessRate")]
    public void AccessShape_CollectionSettingWithoutCollections_Throws(string setting)
    {
        var preset = ReadPreset(_smCyberdyne);
        var shape = preset.AccessShape!;
        var onlySetting = setting switch
        {
            "accessShape.collections" => new SeedPresetAccessShape { Collections = shape.Collections },
            "accessShape.groupGrants" => new SeedPresetAccessShape { GroupGrants = shape.GroupGrants },
            "accessShape.directGrants" => new SeedPresetAccessShape { DirectGrants = shape.DirectGrants },
            "accessShape.inactiveAccessRate" => new SeedPresetAccessShape { InactiveAccessRate = shape.InactiveAccessRate },
            _ => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
        };
        preset = preset with { Collections = null, AccessShape = onlySetting with { Groups = shape.Groups } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _smCyberdyne, _reader));

        Assert.Contains($"has '{setting}' but no 'collections'", ex.Message);
    }

    [Fact]
    public void AccessShape_GroupsOnlyWithoutCollections_Passes()
    {
        var preset = ReadPreset(_smCyberdyne);
        preset = preset with
        {
            Collections = null,
            AccessShape = new SeedPresetAccessShape
            {
                Groups = preset.AccessShape!.Groups,
                Departments = preset.AccessShape.Departments,
            },
        };

        PresetValidator.Validate(preset, _smCyberdyne, _reader);
    }

    [Theory]
    [InlineData("accessShape.groups")]
    [InlineData("accessShape.groupGrants")]
    public void AccessShape_GroupSettingWithoutGroups_Throws(string setting)
    {
        var preset = ReadPreset(_smCyberdyne);
        var shape = setting == "accessShape.groups"
            ? preset.AccessShape! with { GroupGrants = null }
            : preset.AccessShape! with { Groups = null };
        preset = preset with { Groups = null, AccessShape = shape };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _smCyberdyne, _reader));

        Assert.Contains($"has '{setting}' but no 'groups'", ex.Message);
        Assert.Contains("'groups.count'", ex.Message);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, 0)]
    [InlineData("enterprise-basic", 6090)]
    public void AccessShape_CollectionsWithoutGeneratedCiphers_Throws(string? fixture, int? count)
    {
        var preset = ReadPreset(_smCyberdyne);
        preset = preset with { Ciphers = count is null ? null : new SeedPresetCiphers { Fixture = fixture, Count = count.Value } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _smCyberdyne, _reader));

        Assert.Contains("has 'accessShape' with 'collections' but no generated ciphers", ex.Message);
        Assert.Contains("'ciphers.count'", ex.Message);
    }

    [Theory]
    [InlineData("accessShape.collections.sizes")]
    [InlineData("accessShape.groups.sizes")]
    public void AccessShape_EmptySizes_Throws(string setting)
    {
        var preset = ReadPreset(_smCyberdyne);
        var shape = preset.AccessShape!;
        preset = preset with
        {
            AccessShape = setting == "accessShape.collections.sizes"
                ? shape with { Collections = shape.Collections! with { Sizes = [] } }
                : shape with { Groups = shape.Groups! with { Sizes = [] } },
        };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _smCyberdyne, _reader));

        Assert.Contains($"has an empty '{setting}'", ex.Message);
    }

    [Fact]
    public void AccessShape_TotalAssignmentsAboveCipherCapacity_Throws()
    {
        var preset = ReadPreset(_smCyberdyne);
        var shape = preset.AccessShape!;
        preset = preset with { AccessShape = shape with { Collections = shape.Collections! with { MaxCollectionsPerCipher = null } } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _smCyberdyne, _reader));

        // 6,090 ciphers minus (int)(6,090 × 0.28) = 1,705 orphans leaves 4,385, one collection each
        Assert.Contains(
            "'accessShape.collections.totalAssignments' 5240, but 4385 non-orphan ciphers with 'maxCollectionsPerCipher' 1 fill at most 4385",
            ex.Message);
    }

    [Fact]
    public void AccessShape_TotalAssignmentsBelowHotCollections_Throws()
    {
        var preset = ReadPreset(_smCyberdyne);
        var shape = preset.AccessShape!;
        preset = preset with { AccessShape = shape with { Collections = shape.Collections! with { TotalAssignments = 100 } } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _smCyberdyne, _reader));

        Assert.Contains("'accessShape.collections.totalAssignments' 100, below the 359 items in 'accessShape.groupGrants.hotCollections'", ex.Message);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.5)]
    public void AccessShape_LocalityOutsideRange_Throws(double locality)
    {
        var preset = ReadPreset(_smCyberdyne);
        var shape = preset.AccessShape!;
        preset = preset with { AccessShape = shape with { Departments = shape.Departments! with { Locality = locality } } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _smCyberdyne, _reader));

        Assert.Contains("'accessShape.departments.locality'", ex.Message);
        Assert.Contains("it must be between 0 and 1", ex.Message);
    }

    [Fact]
    public void AccessShape_WideGroupMaxMembersBelowOne_Throws()
    {
        var preset = ReadPreset(_smCyberdyne);
        var shape = preset.AccessShape!;
        var grants = shape.GroupGrants!;
        preset = preset with { AccessShape = shape with { GroupGrants = grants with { WideGroups = grants.WideGroups! with { MaxMembers = 0 } } } };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _smCyberdyne, _reader));

        Assert.Contains("'accessShape.groupGrants.wideGroups.maxMembers' 0; it must be at least 1", ex.Message);
    }

    [Fact]
    public void SecretsManager_SeatsAboveRealisticSeatCount_Throws()
    {
        var domain = _reader.Read<SeedOrganization>("organizations.pinnacle-designs").Domain;
        var expectedSeats = PlanFeatures.GenerateRealisticSeatCount(PlanType.EnterpriseAnnually, domain);
        var preset = WithSecretsManager(
            ReadPreset(_policyEnterprise), new SeedPresetSecretsManager { Seats = expectedSeats + 1 });

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _policyEnterprise, _reader));

        Assert.Contains($"organization's {expectedSeats} seats", ex.Message);
    }

    [Fact]
    public void SecretsManager_SeatsBelowRosterMembersAndOwner_Throws()
    {
        var reader = new SeederStepTestHelpers.StubSeedReader()
            .Add("organizations.redwood-analytics", new SeedOrganization { Name = "Redwood Analytics", Domain = "redwood.example" })
            .Add("rosters.enterprise-basic", new SeedRoster
            {
                Users =
                [
                    new SeedRosterUser { FirstName = "Ada", LastName = "Admin", Role = "admin" },
                    new SeedRosterUser { FirstName = "Uma", LastName = "User" }
                ]
            });
        var preset = WithSecretsManager(ReadPreset(_enterpriseBasic), new SeedPresetSecretsManager { Seats = 2 });

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, _enterpriseBasic, reader));

        Assert.Contains("3 members", ex.Message);
    }

    public static TheoryData<SecretsPresetCase> SecretsPresetsThatCannotSeed() =>
    [
        new() { HasSecretsManager = false, Expected = "has 'secrets' but no 'organization.secretsManager'" },
        new() { Expected = "puts secrets in projects it doesn't list: 'DATABASE_URL' in 'billing-api (staging)'" },
        new() { ExtraProject = "billing-api (production)", Expected = "lists 'billing-api (production)' more than once" },
        new() { IsIndividual = true, Expected = "organization-only fields: secrets" }
    ];

    [Theory]
    [MemberData(nameof(SecretsPresetsThatCannotSeed))]
    public void Secrets_PresetThatCannotSeedThem_Throws(SecretsPresetCase presetCase)
    {
        var reader = new SeederStepTestHelpers.StubSeedReader().Add("secrets.vault", new SeedSecretCatalog
        {
            Projects =
            [
                new SeedProject { Name = "billing-api (production)" },
                new SeedProject { Name = presetCase.ExtraProject }
            ],
            Secrets =
            [
                new SeedSecret { Key = "API_KEY", Value = "listed", Project = "billing-api (production)" },
                new SeedSecret { Key = "LOG_LEVEL", Value = "no project" },
                new SeedSecret { Key = "DATABASE_URL", Value = "unlisted", Project = "billing-api (staging)" }
            ]
        });
        var preset = new SeedPreset
        {
            Organization = presetCase.IsIndividual ? null : new SeedPresetOrganization
            {
                Name = "Acme",
                Domain = "acme.example",
                Seats = 10,
                SecretsManager = presetCase.HasSecretsManager ? new SeedPresetSecretsManager() : null
            },
            User = presetCase.IsIndividual
                ? new SeedPresetIndividualUser { Email = "ada@acme.example", Premium = false, MaxStorageGb = 0 }
                : null,
            Secrets = new SeedPresetSecrets { Fixture = "vault" }
        };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, "features.vault", reader));

        Assert.Contains(presetCase.Expected, ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("vault")]
    public void Secrets_FreePlanWithMoreThanThreeProjects_Throws(string? fixture)
    {
        var reader = new SeederStepTestHelpers.StubSeedReader().Add("secrets.vault", new SeedSecretCatalog
        {
            Projects = [.. Enumerable.Range(1, 4).Select(i => new SeedProject { Name = $"project-{i}" })],
            Secrets = []
        });
        var preset = new SeedPreset
        {
            Organization = new SeedPresetOrganization
            {
                Name = "Acme",
                Domain = "acme.example",
                PlanType = "free",
                SecretsManager = new SeedPresetSecretsManager()
            },
            Secrets = new SeedPresetSecrets { Fixture = fixture, Projects = fixture is null ? 4 : 0 }
        };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, "features.vault", reader));

        Assert.Contains("has 4 Secrets Manager projects, but the Free plan allows 3", ex.Message);
    }

    public static TheoryData<MachineAccountsPresetCase> MachineAccountPresetsThatCannotSeed() =>
    [
        new()
        {
            FixtureGrants = [new SeedMachineAccountGrant { Project = "ci-runners", Read = false }],
            Expected = "grants machine account 'ci-deploy' access to project 'ci-runners' without read"
        },
        new()
        {
            PresetGrants =
            [
                new SeedSecretsManagerGrant { Group = "Finance", Project = "ci-runners" },
                new SeedSecretsManagerGrant { Group = "finance", Project = "ci-runners", Write = true }
            ],
            Expected = "has two different grants for group 'Finance' on project 'ci-runners'"
        },
        new()
        {
            FixtureGrants = [new SeedMachineAccountGrant { Project = "ci-runner" }],
            Expected = "has a grant for machine account 'ci-deploy' on project 'ci-runner', but its fixtures list no project 'ci-runner'"
        },
        new()
        {
            PresetGrants = [new SeedSecretsManagerGrant { User = "julian.march", Project = "ci-runners" }],
            Expected = "its fixtures list no user 'julian.march'"
        },
        new()
        {
            PresetGrants = [new SeedSecretsManagerGrant { Group = "Sales", Project = "ci-runners" }],
            Expected = "its fixtures list no group 'Sales'"
        },
        new()
        {
            PresetGrants = [new SeedSecretsManagerGrant { User = "julian.marsh", MachineAccount = "ci-build" }],
            Expected = "its fixtures list no machine account 'ci-build'"
        },
        new()
        {
            PresetGrants = [new SeedSecretsManagerGrant { User = "julian.marsh", Group = "Finance", Project = "ci-runners" }],
            Expected = "entry that names user 'julian.marsh', group 'Finance', project 'ci-runners'"
        },
        new()
        {
            PresetGrants = [new SeedSecretsManagerGrant { User = "julian.marsh" }],
            Expected = "entry that names user 'julian.marsh'."
        },
        new()
        {
            ExtraMachineAccounts = ["ci-deploy"],
            Expected = "lists 'ci-deploy' more than once in 'machineAccounts'"
        },
        new()
        {
            ExtraMachineAccounts = [.. Enumerable.Range(1, 60).Select(i => $"agent-{i}")],
            Expected = "has 61 machine accounts, but the organization's limit is 60"
        },
        new()
        {
            IsIndividual = true,
            PresetGrants = [new SeedSecretsManagerGrant { User = "julian.marsh", Project = "ci-runners" }],
            Expected = "organization-only fields: secretsManagerGrants"
        }
    ];

    [Theory]
    [MemberData(nameof(MachineAccountPresetsThatCannotSeed))]
    public void MachineAccounts_PresetThatCannotSeedThem_Throws(MachineAccountsPresetCase presetCase)
    {
        var reader = new SeederStepTestHelpers.StubSeedReader()
            .Add("rosters.team", new SeedRoster
            {
                Users = [new SeedRosterUser { FirstName = "Julian", LastName = "Marsh" }],
                Groups = [new SeedRosterGroup { Name = "Finance", Members = ["julian.marsh"] }]
            })
            .Add("secrets.vault", new SeedSecretCatalog
            {
                Projects = [new SeedProject { Name = "ci-runners" }],
                Secrets = [],
                MachineAccounts =
                [
                    new SeedMachineAccount { Name = "ci-deploy", Grants = presetCase.FixtureGrants },
                    .. presetCase.ExtraMachineAccounts.Select(name => new SeedMachineAccount { Name = name })
                ]
            });
        var preset = presetCase.IsIndividual
            ? new SeedPreset
            {
                User = new SeedPresetIndividualUser { Email = "ada@acme.example", Premium = false, MaxStorageGb = 0 },
                SecretsManagerGrants = presetCase.PresetGrants
            }
            : new SeedPreset
            {
                Organization = new SeedPresetOrganization
                {
                    Name = "Acme",
                    Domain = "acme.example",
                    Seats = 10,
                    SecretsManager = new SeedPresetSecretsManager { MachineAccountLimit = 60 }
                },
                Roster = new SeedPresetRoster { Fixture = "team" },
                Secrets = new SeedPresetSecrets { Fixture = "vault" },
                SecretsManagerGrants = presetCase.PresetGrants
            };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, "features.vault", reader));

        Assert.StartsWith("Preset 'features.vault' ", ex.Message);
        Assert.Contains(presetCase.Expected, ex.Message);
    }

    [Fact]
    public void MachineAccounts_CountAboveTheLimit_Throws()
    {
        var preset = new SeedPreset
        {
            Organization = new SeedPresetOrganization
            {
                Name = "Acme",
                Domain = "acme.example",
                Seats = 10,
                SecretsManager = new SeedPresetSecretsManager { MachineAccountLimit = 60 }
            },
            Secrets = new SeedPresetSecrets { MachineAccounts = 61 }
        };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, "features.vault", _reader));

        Assert.Contains("asks for 61 machine accounts, but the organization's limit is 60", ex.Message);
    }

    [Fact]
    public void IndividualPreset_WithEveryOrganizationOnlyField_ThrowsNamingEachField()
    {
        var preset = new SeedPreset
        {
            User = new SeedPresetIndividualUser { Email = "ada@acme.example", Premium = false, MaxStorageGb = 0 },
            Policies = new SeedPresetPolicies(),
            Sso = new SeedPresetSso(),
            Roster = new SeedPresetRoster(),
            Users = new SeedPresetUsers(),
            Groups = new SeedPresetGroups(),
            Collections = new SeedPresetCollections(),
            Density = new SeedPresetDensity(),
            AccessShape = new SeedPresetAccessShape(),
            CollectionAssignments = [new SeedCollectionAssignment { Cipher = "Payroll", Collection = "Finance" }],
            Secrets = new SeedPresetSecrets(),
            SecretsManagerGrants = [new SeedSecretsManagerGrant()],
            DefaultCollections = new SeedPresetDefaultCollections(),
            PersonalCiphers = new SeedPresetPersonalCiphers()
        };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, "individual.ada", _reader));

        string[] expected =
        [
            "accessShape", "collectionAssignments", "collections", "defaultCollections", "density", "groups",
            "personalCiphers", "policies", "roster", "secrets", "secretsManagerGrants", "sso", "users"
        ];
        var named = ex.Message.Split("organization-only fields: ")[^1].TrimEnd('.').Split(", ");
        Assert.Equal(expected, named.Order(StringComparer.Ordinal));
    }

    public static TheoryData<ProviderPresetCase> ProviderPresetsWithUnsupportedBlocks() =>
    [
        new()
        {
            Organization = new SeedPresetOrganization { Name = "Acme", Domain = "acme.example" },
            Expected = "but it has 'organization' and 'provider'"
        },
        new()
        {
            User = new SeedPresetIndividualUser { Email = "ada@acme.example", Premium = false, MaxStorageGb = 0 },
            Expected = "but it has 'user' and 'provider'"
        },
        new()
        {
            Density = new SeedPresetDensity(),
            Ciphers = new SeedPresetCiphers { Count = 10 },
            Expected = "but it also has: density, ciphers."
        }
    ];

    [Theory]
    [MemberData(nameof(ProviderPresetsWithUnsupportedBlocks))]
    public void Provider_WithBlockItDoesNotSupport_Throws(ProviderPresetCase presetCase)
    {
        var preset = new SeedPreset
        {
            Provider = new SeedPresetProvider { Name = "Acme MSP", Domain = "acme-msp.example", Type = "msp" },
            Organization = presetCase.Organization,
            User = presetCase.User,
            Density = presetCase.Density,
            Ciphers = presetCase.Ciphers
        };

        var ex = Assert.Throws<InvalidOperationException>(() => PresetValidator.Validate(preset, "provider.acme", _reader));

        Assert.Contains(presetCase.Expected, ex.Message);
    }

    public sealed record ProviderPresetCase
    {
        internal SeedPresetOrganization? Organization { get; init; }
        internal SeedPresetIndividualUser? User { get; init; }
        internal SeedPresetDensity? Density { get; init; }
        internal SeedPresetCiphers? Ciphers { get; init; }
        public required string Expected { get; init; }
    }

    public sealed record MachineAccountsPresetCase
    {
        public bool IsIndividual { get; init; }
        public string[] ExtraMachineAccounts { get; init; } = [];
        internal List<SeedMachineAccountGrant> FixtureGrants { get; init; } = [];
        internal List<SeedSecretsManagerGrant> PresetGrants { get; init; } = [];
        public required string Expected { get; init; }
    }

    public sealed record SecretsPresetCase
    {
        public bool IsIndividual { get; init; }
        public bool HasSecretsManager { get; init; } = true;
        public string ExtraProject { get; init; } = "billing-api (development)";
        public required string Expected { get; init; }
    }

    private static SeedPreset WithSecretsManager(SeedPreset preset, SeedPresetSecretsManager secretsManager) =>
        preset with
        {
            Organization = Assert.IsType<SeedPresetOrganization>(preset.Organization) with { SecretsManager = secretsManager }
        };

    private SeedPreset ShapedPreset(SeedPresetDensity density) =>
        ReadPreset(_sterlingCooper) with
        {
            Density = density,
            AccessShape = new SeedPresetAccessShape { Groups = new SeedPresetShapeGroups() },
        };

    private static SeedPresetDensity DensityWith(string setting) => setting switch
    {
        "density.membership" => new() { Membership = new SeedPresetMembership { Shape = "powerLaw" } },
        "density.collectionFanOut" => new() { CollectionFanOut = new SeedPresetCollectionFanOut { Min = 1, Max = 5 } },
        "density.directAccessRatio" => new() { DirectAccessRatio = 0.5 },
        "density.userCollections" => new() { UserCollections = new SeedPresetUserCollections { Min = 1, Max = 10 } },
        "density.cipherAssignment.skew" => new() { CipherAssignment = new SeedPresetCipherAssignment { Skew = "heavyRight" } },
        "density.cipherAssignment.multiCollectionRate" =>
            new() { CipherAssignment = new SeedPresetCipherAssignment { MultiCollectionRate = 0.2 } },
        "density.cipherAssignment.maxCollectionsPerCipher" =>
            new() { CipherAssignment = new SeedPresetCipherAssignment { MaxCollectionsPerCipher = 3 } },
        _ => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
    };

    private SeedPreset ReadPreset(string presetName) => _reader.Read<SeedPreset>($"{_presetPrefix}{presetName}");
}
