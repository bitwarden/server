using System.ComponentModel.DataAnnotations;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Api.Models.Request;

/// <summary>The paging query parameters shared by the governance lists.</summary>
public class GovernancePageRequestModel : IValidatableObject
{
    /// <summary>
    /// How many rows to return, at most <see cref="GovernancePaging.MaxPageSize"/>. Absent is
    /// <see cref="GovernancePaging.DefaultPageSize"/>.
    /// </summary>
    [Range(1, GovernancePaging.MaxPageSize)]
    public int? PageSize { get; set; }

    /// <summary>The previous page's continuation token. Absent starts at the first row.</summary>
    public string? ContinuationToken { get; set; }

    public int EffectivePageSize => PageSize ?? GovernancePaging.DefaultPageSize;

    public virtual IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!GovernancePaging.TryDecode(ContinuationToken, out _))
        {
            yield return new ValidationResult(
                "The continuation token is not one this endpoint issued.", [nameof(ContinuationToken)]);
        }
    }

    /// <summary>The row to start at, from the continuation token. Zero for a first page.</summary>
    public int Offset => GovernancePaging.TryDecode(ContinuationToken, out var offset) ? offset : 0;
}
