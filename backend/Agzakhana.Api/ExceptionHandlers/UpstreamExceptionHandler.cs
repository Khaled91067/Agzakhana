using Agzakhana.Application.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Agzakhana.Api.ExceptionHandlers;

public sealed class UpstreamExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetailsService;
    private readonly ILogger<UpstreamExceptionHandler> _logger;

    public UpstreamExceptionHandler(
        IProblemDetailsService problemDetailsService,
        ILogger<UpstreamExceptionHandler> logger)
    {
        _problemDetailsService = problemDetailsService;
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not UpstreamServiceException upstreamEx)
        {
            return false;
        }

        _logger.LogError(upstreamEx, "Upstream/AI operation failed for {Path}.", httpContext.Request.Path);

        httpContext.Response.StatusCode = StatusCodes.Status502BadGateway;

        var problemDetails = new ProblemDetails
        {
            Status = StatusCodes.Status502BadGateway,
            Title = "Bad Gateway",
            Detail = upstreamEx.Message,
            Instance = httpContext.Request.Path
        };
        problemDetails.Extensions["message"] = upstreamEx.Message;

        return await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = upstreamEx,
            ProblemDetails = problemDetails
        });
    }
}
