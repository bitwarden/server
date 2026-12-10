namespace Bit.Services.Pam.Models;

/// <summary>
/// The collections a cipher is in, and whether it is gated: in at least one collection, and every one of them gated
/// by an enabled access rule of the organization.
/// </summary>
public sealed record CipherGating(IReadOnlyList<Guid> CollectionIds, bool IsGated);
