using Bit.Api.SecretsManager.Controllers;
using Bit.Core.Context;
using Bit.Core.Exceptions;
using Bit.Core.Settings;
using NSubstitute;
using Xunit;

namespace Bit.Api.Test.SecretsManager.Controllers;

public class SecretsManagerOidcAudienceControllerTests
{
    private static (SecretsManagerOidcAudienceController, ICurrentContext) Make(GlobalSettings settings, bool access)
    {
        var ctx = Substitute.For<ICurrentContext>();
        ctx.AccessSecretsManager(Arg.Any<Guid>()).Returns(access);
        return (new SecretsManagerOidcAudienceController(settings, ctx), ctx);
    }

    [Fact]
    public void Get_ConfiguredAudience_Returned()
    {
        var settings = new GlobalSettings();
        settings.SecretsManagerOidc.Audience = "https://identity.example.com";
        var (sut, _) = Make(settings, true);

        Assert.Equal("https://identity.example.com", sut.Get(Guid.NewGuid()).Audience);
    }

    [Fact]
    public void Get_NoAudienceConfigured_FallsBackToIdentityUrl()
    {
        var settings = new GlobalSettings();
        settings.BaseServiceUri.Identity = "https://identity.example.com";
        var (sut, _) = Make(settings, true);

        Assert.Equal("https://identity.example.com", sut.Get(Guid.NewGuid()).Audience);
    }

    [Fact]
    public void Get_NoSecretsManagerAccess_NotFound()
    {
        var (sut, _) = Make(new GlobalSettings(), false);
        Assert.Throws<NotFoundException>(() => sut.Get(Guid.NewGuid()));
    }

    [Fact]
    public void Get_SelfHosted_NotFound()
    {
        var (sut, _) = Make(new GlobalSettings { SelfHosted = true }, true);
        Assert.Throws<NotFoundException>(() => sut.Get(Guid.NewGuid()));
    }
}
