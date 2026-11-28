using Bit.Api.Utilities;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Exceptions;
using Bit.Core.KeyManagement.Telemetry;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Xunit;
using InternalApi = Bit.Core.Models.Api;

namespace Bit.Api.Test.Utilities;

public class ExceptionHandlerFilterAttributeTests
{
    private const string RouteTemplate = "accounts/key-management/rotate-user-account-keys";

    private readonly IKeyManagementFailureTelemetry _keyManagementFailureTelemetry =
        Substitute.For<IKeyManagementFailureTelemetry>();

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

    [Fact]
    public void OnException_WithAccountKeyRotationException_RecordsKeyManagementFailureWithRouteTemplate()
    {
        var exception = new AccountKeyRotationException(AccountKeyRotationFailureReason.MissingCipher, "message");
        var context = CreateExceptionContext(exception);

        _sut.OnException(context);

        _keyManagementFailureTelemetry.Received(1).Record(exception, RouteTemplate);
    }

    [Fact]
    public void OnException_WithAccountKeyRotationException_Returns422WithExceptionMessage()
    {
        var exception = new AccountKeyRotationException(AccountKeyRotationFailureReason.MissingCipher,
            "All existing ciphers must be included in the rotation.");
        var context = CreateExceptionContext(exception);

        _sut.OnException(context);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, context.HttpContext.Response.StatusCode);
        var result = Assert.IsType<ObjectResult>(context.Result);
        var errorResponse = Assert.IsType<InternalApi.ErrorResponseModel>(result.Value);
        Assert.Equal(exception.Message, errorResponse.Message);
    }

    [Fact]
    public void OnException_WithAccountKeyRotationConflictException_Returns409WithExceptionMessage()
    {
        var exception = new AccountKeyRotationConflictException(AccountKeyRotationFailureReason.UserKeyNotCurrent,
            "The user key being rotated is not the current user key. Sync and try again.");
        var context = CreateExceptionContext(exception);

        _sut.OnException(context);

        Assert.Equal(StatusCodes.Status409Conflict, context.HttpContext.Response.StatusCode);
        var result = Assert.IsType<ObjectResult>(context.Result);
        var errorResponse = Assert.IsType<InternalApi.ErrorResponseModel>(result.Value);
        Assert.Equal(exception.Message, errorResponse.Message);
    }

    [Fact]
    public void OnException_WithAccountKeyRotationDataIntegrityException_Returns500WithGenericMessage()
    {
        var exception = new AccountKeyRotationDataIntegrityException(
            AccountKeyRotationFailureReason.MissingStoredSignatureKeyPair, "User does not have a signature key pair.");
        var context = CreateExceptionContext(exception);

        _sut.OnException(context);

        Assert.Equal(StatusCodes.Status500InternalServerError, context.HttpContext.Response.StatusCode);
        var result = Assert.IsType<ObjectResult>(context.Result);
        var errorResponse = Assert.IsType<InternalApi.ErrorResponseModel>(result.Value);
        Assert.Equal("An unhandled server error has occurred.", errorResponse.Message);
    }

    private ExceptionContext CreateExceptionContext(Exception exception)
    {
        var webHostEnvironment = Substitute.For<IWebHostEnvironment>();
        webHostEnvironment.EnvironmentName.Returns(Environments.Production);

        var httpContext = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddLogging()
                .AddSingleton(_keyManagementFailureTelemetry)
                .AddSingleton(webHostEnvironment)
                .BuildServiceProvider(),
        };
        var actionDescriptor = new ActionDescriptor
        {
            AttributeRouteInfo = new AttributeRouteInfo { Template = RouteTemplate },
        };

        return new ExceptionContext(new ActionContext(httpContext, new RouteData(), actionDescriptor), [])
        {
            Exception = exception,
        };
    }
}
