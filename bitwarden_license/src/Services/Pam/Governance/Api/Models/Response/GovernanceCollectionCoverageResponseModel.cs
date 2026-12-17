using Bit.HttpExtensions;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Api.Models.Response;

/// <summary>One shared collection's coverage. Ids and counts only; the client resolves the name locally.</summary>
public class GovernanceCollectionCoverageResponseModel : ResponseModel
{
    public GovernanceCollectionCoverageResponseModel(CollectionCoverage coverage)
        : base("governanceCollectionCoverage")
    {
        ArgumentNullException.ThrowIfNull(coverage);

        CollectionId = coverage.CollectionId;
        ItemCount = coverage.ItemCount;
        Governed = coverage.Governed;
        CoveredOnlyByDisabledRule = coverage.CoveredOnlyByDisabledRule;
        SensitiveItemCount = coverage.SensitiveItemCount;
    }

    public Guid CollectionId { get; }

    /// <summary>Live items in the collection.</summary>
    public int ItemCount { get; }

    /// <summary>Listed by an enabled access rule.</summary>
    public bool Governed { get; }

    /// <summary>Not governed, but listed by a disabled rule.</summary>
    public bool CoveredOnlyByDisabledRule { get; }

    public int SensitiveItemCount { get; }
}

/// <summary>The coverage list, with whether the sensitive counts include credential access.</summary>
public class GovernanceCoverageListResponseModel : GovernanceListResponseModel<GovernanceCollectionCoverageResponseModel>
{
    public GovernanceCoverageListResponseModel(
        IEnumerable<GovernanceCollectionCoverageResponseModel> data, int totalCount, string? continuationToken,
        bool credentialAccessIncluded)
        : base(data, totalCount, continuationToken)
    {
        CredentialAccessIncluded = credentialAccessIncluded;
    }

    /// <summary>False when the credential-access half of sensitivity could not be read in full.</summary>
    public bool CredentialAccessIncluded { get; }
}
