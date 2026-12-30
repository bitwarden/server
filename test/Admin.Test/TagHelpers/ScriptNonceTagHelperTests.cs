using Bit.Admin.TagHelpers;
using Bit.Admin.Utilities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Admin.Test.TagHelpers;

public class ScriptNonceTagHelperTests
{
    [Fact]
    public void Process_NonceInRequest_AddsNonceAttribute()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Items[AdminSecurityHeadersMiddleware.CspNonceItemKey] = "abc123";
        var (sut, context, output) = CreateSut(httpContext);

        sut.Process(context, output);

        Assert.Equal("abc123", output.Attributes["nonce"].Value);
    }

    [Fact]
    public void Process_NoNonceInRequest_AddsNothing()
    {
        var (sut, context, output) = CreateSut(new DefaultHttpContext());

        sut.Process(context, output);

        Assert.False(output.Attributes.ContainsName("nonce"));
    }

    private static (ScriptNonceTagHelper, TagHelperContext, TagHelperOutput) CreateSut(HttpContext httpContext)
    {
        var sut = new ScriptNonceTagHelper
        {
            ViewContext = new ViewContext { HttpContext = httpContext },
        };
        var context = new TagHelperContext([], new Dictionary<object, object>(), "id");
        var output = new TagHelperOutput("script", [],
            (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));
        return (sut, context, output);
    }
}
