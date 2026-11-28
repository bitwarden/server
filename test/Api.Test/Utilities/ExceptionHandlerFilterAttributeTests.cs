using Bit.Api.Utilities;
using Bit.Core.Exceptions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Xunit;
using InternalApi = Bit.Core.Models.Api;

namespace Bit.Api.Test.Utilities;

public class ExceptionHandlerFilterAttributeTests
{
    private readonly ExceptionHandlerFilterAttribute _sut = new(publicApi: false);

    [Fact]
    public void OnException_WithUnprocessableEntityException_Returns422WithExceptionMessage()
    {
        var exception = new UnprocessableEntityException("invalid reference");
        var context = CreateExceptionContext(exception);

        _sut.OnException(context);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, context.HttpContext.Response.StatusCode);
        var result = Assert.IsType<ObjectResult>(context.Result);
        var errorResponse = Assert.IsType<InternalApi.ErrorResponseModel>(result.Value);
        Assert.Equal(exception.Message, errorResponse.Message);
    }

    private static ExceptionContext CreateExceptionContext(Exception exception)
    {
        var webHostEnvironment = Substitute.For<IWebHostEnvironment>();
        webHostEnvironment.EnvironmentName.Returns(Environments.Production);

        var httpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddLogging()
                .AddSingleton(webHostEnvironment)
                .BuildServiceProvider(),
        };

        return new ExceptionContext(new ActionContext(httpContext, new RouteData(), new ActionDescriptor()), [])
        {
            Exception = exception,
        };
    }
}
