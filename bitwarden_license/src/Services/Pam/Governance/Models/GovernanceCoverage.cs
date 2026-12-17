namespace Bit.Services.Pam.Governance.Models;

/// <summary>Whether one shared collection is governed, and what it holds.</summary>
public record CollectionCoverage(
    Guid CollectionId,
    int ItemCount,
    bool Governed,
    bool CoveredOnlyByDisabledRule,
    int SensitiveItemCount);

/// <summary>The coverage figures of one organization, computed from one <see cref="GovernanceInventory"/>.</summary>
public record GovernanceCoverage(
    int CollectionsTotal,
    int CollectionsGoverned,
    int CollectionsCoveredOnlyByDisabledRule,
    int ItemsTotal,
    int ItemsGoverned,
    int ItemsSensitive,
    int ItemsSensitiveAndUngoverned,
    int RulesTotal,
    int RulesEnabled,
    int RulesEnabledWithoutCollections,
    IReadOnlyList<CollectionCoverage> Collections);

/// <summary>An item gated through one collection but reachable ungated through another.</summary>
public record GatingGap(
    Guid CipherId,
    IReadOnlyList<Guid> GatedCollectionIds,
    IReadOnlyList<Guid> UngatedCollectionIds,
    IReadOnlyList<Guid> GatingRuleIds);

/// <summary>The sensitive items of an organization, and whether the credential-access half could be read.</summary>
public record GovernanceSensitiveItems(IReadOnlySet<Guid> CipherIds, bool CredentialAccessIncluded);
