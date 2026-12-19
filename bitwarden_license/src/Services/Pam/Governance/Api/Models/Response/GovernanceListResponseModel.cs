using Bit.HttpExtensions;

namespace Bit.Services.Pam.Governance.Api.Models.Response;

/// <summary>A page of a governance list, with the size of the whole list.</summary>
public class GovernanceListResponseModel<T> : ListResponseModel<T> where T : ResponseModel
{
    public GovernanceListResponseModel(IEnumerable<T> data, int totalCount, string? continuationToken)
        : base(data, continuationToken)
    {
        TotalCount = totalCount;
    }

    public int TotalCount { get; }
}
