using Grpc.Core;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using MiniK8s.OpenApi.Exceptions;
using MiniK8s.OpenApi.Logging;

namespace MiniK8s.OpenApi.Middleware;

// Pattern: Chain of Responsibility (IExceptionHandler) — translates validation and gRPC faults into RFC 7807 ProblemDetails.
public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private const int Status499ClientClosedRequest = 499;
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is RequestValidationException validationEx)
        {
            var validationProblem = new ValidationProblemDetails(
                new Dictionary<string, string[]>(validationEx.Errors, StringComparer.Ordinal))
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Validation failed",
                Detail = validationEx.Message,
                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
                Instance = httpContext.Request.Path
            };
            validationProblem.Extensions["traceId"] = httpContext.TraceIdentifier;

            httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
            await httpContext.Response.WriteAsJsonAsync(
                validationProblem,
                options: null,
                contentType: "application/problem+json",
                cancellationToken: cancellationToken);
            return true;
        }

        var (statusCode, title, detail, type) = MapException(exception, httpContext);

        if (exception is RpcException rpcEx)
        {
            _logger.LogGrpcCallFailed(rpcEx.StatusCode, statusCode, httpContext.TraceIdentifier);
            if (statusCode == StatusCodes.Status429TooManyRequests && !httpContext.Response.Headers.ContainsKey("Retry-After"))
            {
                httpContext.Response.Headers.RetryAfter = "1";
            }
        }
        else if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            _logger.LogUnhandledException(
                exception,
                httpContext.Request.Method,
                httpContext.Request.Path.Value ?? string.Empty,
                httpContext.TraceIdentifier);
        }

        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Type = type,
            Instance = httpContext.Request.Path
        };
        problemDetails.Extensions["traceId"] = httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(
            problemDetails,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);

        return true;
    }

    private static (int StatusCode, string Title, string Detail, string Type) MapException(
        Exception exception,
        HttpContext httpContext)
    {
        if (exception is RpcException rpcEx)
        {
            return MapRpcException(
                rpcEx,
                httpContext.RequestAborted.IsCancellationRequested,
                httpContext.Request.Path);
        }

        if (exception is TimeoutException)
        {
            return (
                StatusCodes.Status504GatewayTimeout,
                "Gateway timeout",
                "The upstream order service did not respond before the deadline.",
                "https://tools.ietf.org/html/rfc9110#section-15.6.5");
        }

        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            return (
                Status499ClientClosedRequest,
                "Client closed request",
                "The request was cancelled by the client.",
                "https://httpstatuses.com/499");
        }

        return (
            StatusCodes.Status500InternalServerError,
            "Internal server error",
            "An unexpected error occurred while processing the request.",
            "https://tools.ietf.org/html/rfc9110#section-15.6.1");
    }

    private static (int StatusCode, string Title, string Detail, string Type) MapRpcException(
        RpcException rpcEx,
        bool clientAborted,
        PathString requestPath)
    {
        var detail = string.IsNullOrWhiteSpace(rpcEx.Status.Detail)
            ? rpcEx.StatusCode.ToString()
            : rpcEx.Status.Detail;

        return rpcEx.StatusCode switch
        {
            StatusCode.InvalidArgument => (
                StatusCodes.Status400BadRequest,
                "Bad request",
                detail,
                "https://tools.ietf.org/html/rfc9110#section-15.5.1"),
            StatusCode.NotFound => (
                StatusCodes.Status404NotFound,
                "Not found",
                detail,
                "https://tools.ietf.org/html/rfc9110#section-15.5.5"),
            // Invoice endpoints report disabled/unready invoice blobs as FailedPrecondition -> 404 ProblemDetails.
            StatusCode.FailedPrecondition when requestPath.Value?.EndsWith("/invoice", StringComparison.OrdinalIgnoreCase) == true => (
                StatusCodes.Status404NotFound,
                "Not found",
                detail,
                "https://tools.ietf.org/html/rfc9110#section-15.5.5"),
            StatusCode.Aborted or StatusCode.AlreadyExists or StatusCode.FailedPrecondition => (
                StatusCodes.Status409Conflict,
                "Conflict",
                detail,
                "https://tools.ietf.org/html/rfc9110#section-15.5.10"),
            StatusCode.ResourceExhausted => (
                StatusCodes.Status429TooManyRequests,
                "Too many requests",
                detail,
                "https://tools.ietf.org/html/rfc6585#section-4"),
            StatusCode.DeadlineExceeded => (
                StatusCodes.Status504GatewayTimeout,
                "Gateway timeout",
                detail,
                "https://tools.ietf.org/html/rfc9110#section-15.6.5"),
            StatusCode.Unavailable => (
                StatusCodes.Status503ServiceUnavailable,
                "Service unavailable",
                detail,
                "https://tools.ietf.org/html/rfc9110#section-15.6.4"),
            StatusCode.Cancelled when clientAborted => (
                Status499ClientClosedRequest,
                "Client closed request",
                "The request was cancelled by the client.",
                "https://httpstatuses.com/499"),
            StatusCode.Cancelled => (
                StatusCodes.Status503ServiceUnavailable,
                "Service unavailable",
                detail,
                "https://tools.ietf.org/html/rfc9110#section-15.6.4"),
            _ => (
                StatusCodes.Status502BadGateway,
                "Bad gateway",
                "Downstream order service returned an unexpected error.",
                "https://tools.ietf.org/html/rfc9110#section-15.6.3")
        };
    }
}
