using System.ComponentModel.DataAnnotations;
using Bit.Services.Pam.Governance.Api.Models.Request;
using Bit.Services.Pam.Governance.Models;
using Xunit;

namespace Bit.Services.Pam.Test.Governance.Api;

public class GovernanceRequestModelTests
{
    private static List<ValidationResult> Validate(object model)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(model, new ValidationContext(model), results, validateAllProperties: true);
        return results;
    }

    [Fact]
    public void Page_Defaults_AreTheDefaultSizeAndTheFirstRow()
    {
        var model = new GovernancePageRequestModel();

        Assert.Empty(Validate(model));
        Assert.Equal(GovernancePaging.DefaultPageSize, model.EffectivePageSize);
        Assert.Equal(0, model.Offset);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(GovernancePaging.MaxPageSize + 1)]
    public void Page_SizeOutsideTheBounds_IsInvalid(int pageSize)
    {
        var errors = Validate(new GovernancePageRequestModel { PageSize = pageSize });

        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(GovernancePageRequestModel.PageSize)));
    }

    [Fact]
    public void Page_TheMaximumSize_IsValid()
    {
        Assert.Empty(Validate(new GovernancePageRequestModel { PageSize = GovernancePaging.MaxPageSize }));
    }

    [Fact]
    public void Page_ForeignToken_IsInvalid()
    {
        var errors = Validate(new GovernancePageRequestModel { ContinuationToken = "not-a-token" });

        Assert.Contains(errors, e => e.MemberNames.Contains(nameof(GovernancePageRequestModel.ContinuationToken)));
    }

    [Fact]
    public void Page_IssuedToken_YieldsItsOffset()
    {
        var model = new GovernancePageRequestModel { ContinuationToken = GovernancePaging.Encode(40) };

        Assert.Empty(Validate(model));
        Assert.Equal(40, model.Offset);
    }

    [Fact]
    public void Coverage_InheritsPagingValidation()
    {
        var errors = Validate(new GovernanceCoverageRequestModel { PageSize = 0 });

        Assert.NotEmpty(errors);
    }
}
