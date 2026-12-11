using Bit.SharedWeb.Swagger;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace SharedWeb.Test;

public class ApplesController : ControllerBase
{
    [HttpGet("apples")]
    public void List() { }

    [HttpGet("apples/{id}")]
    public void Get(int id) { }
}

public class BananasController : ControllerBase
{
    [HttpGet("bananas")]
    public void List() { }
}

public class CherriesController : ControllerBase
{
    [HttpGet("cherries")]
    public void List() { }
}

[Tags("Zucchini")]
public class DatesController : ControllerBase
{
    [HttpGet("dates")]
    public void List() { }
}

public class ControllerOrderDocumentFilterTest
{
    private static readonly Type[] _controllers =
        [typeof(ApplesController), typeof(BananasController), typeof(CherriesController), typeof(DatesController)];

    [Fact]
    public void Apply_ListedControllers_LeadInGivenOrderAndTheRestAreAlphabetical()
    {
        var (swaggerDoc, _) = SwaggerDocUtil.CreateDocFromControllers(
            config => config.DocumentFilter<ControllerOrderDocumentFilter>("v1",
                new[] { typeof(CherriesController), typeof(ApplesController) }),
            _controllers);

        Assert.Equal(["Cherries", "Apples", "Bananas", "Zucchini"], TagNames(swaggerDoc));
        Assert.Equal(["/cherries", "/apples", "/apples/{id}", "/bananas", "/dates"], swaggerDoc.Paths.Keys);
    }

    [Fact]
    public void Apply_ListedControllerWithCustomTag_IsOrderedByController()
    {
        var (swaggerDoc, _) = SwaggerDocUtil.CreateDocFromControllers(
            config => config.DocumentFilter<ControllerOrderDocumentFilter>("v1", new[] { typeof(DatesController) }),
            _controllers);

        Assert.Equal(["Zucchini", "Apples", "Bananas", "Cherries"], TagNames(swaggerDoc));
        Assert.Equal(["/dates", "/apples", "/apples/{id}", "/bananas", "/cherries"], swaggerDoc.Paths.Keys);
    }

    [Fact]
    public void Apply_OtherDocument_LeavesOrderUnchanged()
    {
        var (unfiltered, _) = SwaggerDocUtil.CreateDocFromControllers(_controllers);
        var (swaggerDoc, _) = SwaggerDocUtil.CreateDocFromControllers(
            config => config.DocumentFilter<ControllerOrderDocumentFilter>("other", new[] { typeof(DatesController) }),
            _controllers);

        Assert.Equal(TagNames(unfiltered), TagNames(swaggerDoc));
        Assert.Equal(unfiltered.Paths.Keys, swaggerDoc.Paths.Keys);
    }

    private static List<string?> TagNames(OpenApiDocument swaggerDoc) =>
        swaggerDoc.Tags?.Select(t => t.Name).ToList() ?? [];
}
