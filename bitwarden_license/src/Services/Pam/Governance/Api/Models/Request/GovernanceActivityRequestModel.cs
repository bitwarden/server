using System.ComponentModel.DataAnnotations;

namespace Bit.Services.Pam.Governance.Api.Models.Request;

/// <summary>Query parameters of the activity series.</summary>
public class GovernanceActivityRequestModel : GovernanceRangeRequestModel, IValidatableObject
{
    public const string DayBucket = "day";

    /// <summary>The bucket width. Only <c>day</c> is supported, and is the default.</summary>
    public string? Bucket { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Bucket is not null && !string.Equals(Bucket, DayBucket, StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult($"The only supported bucket is '{DayBucket}'.", [nameof(Bucket)]);
        }
    }
}
