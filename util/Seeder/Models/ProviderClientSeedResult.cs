namespace Bit.Seeder.Models;

/// <summary>
/// A client organization seeded under a provider, with the login of its owner.
/// </summary>
public record ProviderClientSeedResult(Guid OrganizationId, string? OwnerEmail);
