using Bit.Api.AdminConsole.Models.Response.Organizations;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.Models.Data.Organizations.OrganizationUsers;
using Bit.Test.Common.AutoFixture.Attributes;
using Xunit;

namespace Bit.Api.Test.AdminConsole.Models.Response;

public class OrganizationUserResetPasswordDetailsResponseModelTests
{
    [Theory, BitAutoData]
    public void Constructor_WithV2UpgradeToken_ReturnsWrappedUserKeys(
        OrganizationUserResetPasswordDetails details, string wrappedUserKey1, string wrappedUserKey2)
    {
        details.V2UpgradeToken = new V2UpgradeTokenData
        {
            WrappedUserKey1 = wrappedUserKey1,
            WrappedUserKey2 = wrappedUserKey2
        }.ToJson();

        var result = new OrganizationUserResetPasswordDetailsResponseModel(details);

        Assert.NotNull(result.V2UpgradeToken);
        Assert.Equal(wrappedUserKey1, result.V2UpgradeToken.WrappedUserKey1);
        Assert.Equal(wrappedUserKey2, result.V2UpgradeToken.WrappedUserKey2);
    }

    [Theory, BitAutoData]
    public void Constructor_WithNullV2UpgradeToken_ReturnsNullV2UpgradeToken(
        OrganizationUserResetPasswordDetails details)
    {
        details.V2UpgradeToken = null;

        var result = new OrganizationUserResetPasswordDetailsResponseModel(details);

        Assert.Null(result.V2UpgradeToken);
    }

    [Theory, BitAutoData]
    public void Constructor_WithMalformedV2UpgradeToken_ReturnsNullV2UpgradeToken(
        OrganizationUserResetPasswordDetails details)
    {
        details.V2UpgradeToken = "not-json";

        var result = new OrganizationUserResetPasswordDetailsResponseModel(details);

        Assert.Null(result.V2UpgradeToken);
    }
}
