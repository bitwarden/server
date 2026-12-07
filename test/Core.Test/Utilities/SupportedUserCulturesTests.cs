using Bit.Core.Utilities;
using Xunit;

namespace Bit.Core.Test.Utilities;

public class SupportedUserCulturesTests
{
    [Theory]
    [InlineData("es", "es")]
    [InlineData("ES", "es")]
    [InlineData("es-ES", "es")]
    [InlineData("es_ES", "es")]
    [InlineData("es-419", "es")]
    [InlineData(" es ", "es")]
    [InlineData("pt-br", "pt-BR")]
    [InlineData("pt_BR", "pt-BR")]
    [InlineData("pt-PT", "pt-PT")]
    [InlineData("zh-tw", "zh-TW")]
    [InlineData("en-US", "en")]
    [InlineData("en-GB", "en-GB")]
    [InlineData("fil", "fil")]
    public void TryNormalize_ReturnsSupportedCulture(string value, string expected)
    {
        Assert.True(SupportedUserCultures.TryNormalize(value, out var culture));
        Assert.Equal(expected, culture);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("xx")]
    [InlineData("pt")]
    [InlineData("zh")]
    [InlineData("-es")]
    [InlineData("../es")]
    [InlineData("es.html")]
    [InlineData("a-very-long-value-that-is-not-a-culture-at-all")]
    public void TryNormalize_RejectsUnsupportedOrMalformedValues(string? value)
    {
        Assert.False(SupportedUserCultures.TryNormalize(value, out var culture));
        Assert.Null(culture);
    }

    [Fact]
    public void All_FitsInUserCultureColumn()
    {
        // [User].[Culture] is NVARCHAR(10).
        Assert.All(SupportedUserCultures.All, culture => Assert.True(culture.Length <= 10));
    }

    [Fact]
    public void FirstSupported_ReturnsFirstSupportedLanguageInOrder()
    {
        Assert.Equal("fr", SupportedUserCultures.FirstSupported(["xx-YY", null, "fr-CA", "es"]));
        Assert.Null(SupportedUserCultures.FirstSupported(["xx", "yy"]));
    }
}
