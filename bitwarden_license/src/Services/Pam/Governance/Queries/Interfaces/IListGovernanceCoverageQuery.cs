using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Queries.Interfaces;

/// <param name="Page">One page of shared collections, most sensitive first.</param>
/// <param name="CredentialAccessIncluded">False when the credential-access half of sensitivity could not be read in
/// full, so the sensitive counts are understated.</param>
public record GovernanceCoveragePage(GovernancePage<CollectionCoverage> Page, bool CredentialAccessIncluded);

public interface IListGovernanceCoverageQuery
{
    /// <param name="ungovernedOnly">Keep only collections no enabled rule lists.</param>
    Task<GovernanceCoveragePage> ListAsync(
        Guid organizationId, DateTime? start, DateTime? end, bool ungovernedOnly, int offset, int pageSize);
}
