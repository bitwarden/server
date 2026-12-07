using Bit.Core.Platform.Mail.Mailer;
using Xunit;

namespace Bit.Core.Test.Platform.Mailer;

public class MailCultureTests
{
    [Theory]
    [InlineData("es", new[] { "es" })]
    [InlineData("ES", new[] { "es" })]
    [InlineData("es-ES", new[] { "es-ES", "es" })]
    [InlineData("es-es", new[] { "es-ES", "es" })]
    [InlineData("pt-BR", new[] { "pt-BR", "pt" })]
    [InlineData("zh-Hant-TW", new[] { "zh-Hant-TW", "zh-Hant", "zh" })]
    public void GetCandidates_ReturnsMostSpecificFirst(string culture, string[] expected)
    {
        Assert.Equal(expected, MailCulture.GetCandidates(culture));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("e")]
    [InlineData("es_ES")]
    [InlineData("../es")]
    [InlineData("es/../../x")]
    [InlineData("es.html")]
    [InlineData("es-")]
    public void GetCandidates_ReturnsEmpty_ForMissingOrMalformedCulture(string? culture)
    {
        Assert.Empty(MailCulture.GetCandidates(culture));
    }
}
