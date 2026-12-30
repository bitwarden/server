using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AngleSharp.Dom;
using Bit.Icons.Models;
using Bit.Icons.Services;
using Bit.Icons.Test.Util;
using Microsoft.Extensions.Logging;
using NSubstitute;
using SkiaSharp;
using Xunit;

namespace Bit.Icons.Test.Models;

public class IconLinkTests
{
    private static readonly byte[] _pngSignature = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 };

    private readonly IElement _element;
    private readonly Uri _uri = new("https://icon.test");
    private readonly ILogger<IIconFetchingService> _logger = Substitute.For<ILogger<IIconFetchingService>>();
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IUriService _uriService;
    private readonly string _baseUrlPath = "/";

    public IconLinkTests()
    {
        _element = Substitute.For<IElement>();
        _httpClientFactory = Substitute.For<IHttpClientFactory>();
        _uriService = Substitute.For<IUriService>();
        _uriService.TryGetUri(Arg.Any<Uri>(), out Arg.Any<IconUri>()).Returns(x =>
        {
            x[1] = new IconUri(new Uri("https://icon.test"), IPAddress.Parse("192.0.2.1"));
            return true;
        });
    }

    [Fact]
    public void WithNoHref_IsNotUsable()
    {
        _element.GetAttribute("href").Returns(string.Empty);

        var result = new IconLink(_element, _uri, _baseUrlPath).IsUsable();

        Assert.False(result);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("unusable", false)]
    [InlineData("ico", true)]
    public void WithNoRel_IsUsable(string? extension, bool expectedResult)
    {
        SetAttributeValue("href", $"/favicon.{extension}");

        var result = new IconLink(_element, _uri, _baseUrlPath).IsUsable();

        Assert.Equal(expectedResult, result);
    }

    [Theory]
    [InlineData("icon", true)]
    [InlineData("stylesheet", false)]
    public void WithRel_IsUsable(string rel, bool expectedResult)
    {
        SetAttributeValue("href", "/favicon.ico");
        SetAttributeValue("rel", rel);

        var result = new IconLink(_element, _uri, _baseUrlPath).IsUsable();

        Assert.Equal(expectedResult, result);
    }

    [Fact]
    public async Task FetchAsync_Unvalidated_ReturnsNull()
    {
        var result = await new IconLink(_element, _uri, _baseUrlPath).FetchAsync(_logger, _httpClientFactory, _uriService);

        Assert.Null(result);
    }

    [Fact]
    public async Task FetchAsync_NonImageServedAsPng_ReturnsNull()
    {
        var body = Encoding.ASCII.GetBytes("BW-ICON-RELAY arbitrary non-image body");
        StubResponse(body, "image/png");

        var result = await new IconLink(_uri).FetchAsync(_logger, _httpClientFactory, _uriService);

        Assert.Null(result);
    }

    [Fact]
    public async Task FetchAsync_Jpeg_ReturnsReencodedPng()
    {
        var jpeg = IconSanitizerTests.Encode(IconSanitizerTests.SolidBitmap(16, 16, SKColors.Blue), SKEncodedImageFormat.Jpeg);
        StubResponse(jpeg, "image/jpeg");

        var result = await new IconLink(_uri).FetchAsync(_logger, _httpClientFactory, _uriService);

        Assert.NotNull(result);
        Assert.Equal("image/png", result.Format);
        Assert.Equal(_pngSignature, result.Image.Take(_pngSignature.Length));
    }

    [Fact]
    public async Task FetchAsync_IgnoresUpstreamContentType()
    {
        var png = IconSanitizerTests.Encode(IconSanitizerTests.SolidBitmap(16, 16, SKColors.Red), SKEncodedImageFormat.Png);
        StubResponse(png, "text/html");

        var result = await new IconLink(_uri).FetchAsync(_logger, _httpClientFactory, _uriService);

        Assert.NotNull(result);
        Assert.Equal("image/png", result.Format);
    }

    private void StubResponse(byte[] body, string contentType)
    {
        var content = new ByteArrayContent(body);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        _uriService.TryGetUri(Arg.Any<Uri>(), out Arg.Any<IconUri>()).Returns(x =>
        {
            x[1] = new IconUri(_uri, IPAddress.Parse("8.8.8.8"));
            return true;
        });
        _httpClientFactory.CreateClient("Icons").Returns(new HttpClient(new StubHttpMessageHandler(response)));
    }

    private sealed class StubHttpMessageHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(response);
    }

    private void SetAttributeValue(string attribute, string value)
    {
        var attr = Substitute.For<IAttr>();
        attr.Value.Returns(value);

        _element.Attributes[attribute].Returns(attr);
    }
}
