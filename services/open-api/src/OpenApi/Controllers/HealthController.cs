using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MiniK8s.OpenApi.Contracts.Responses;
using MiniK8s.OpenApi.Services;

namespace MiniK8s.OpenApi.Controllers;

[ApiController]
[DisableRateLimiting]
public sealed class HealthController : ControllerBase
{
    private readonly IReadinessState _readinessState;

    public HealthController(IReadinessState readinessState)
    {
        ArgumentNullException.ThrowIfNull(readinessState);
        _readinessState = readinessState;
    }

    [HttpGet("/healthz")]
    [ProducesResponseType(typeof(HealthStatusResponse), StatusCodes.Status200OK)]
    public ActionResult<HealthStatusResponse> GetLiveness() =>
        Ok(new HealthStatusResponse("healthy"));

    [HttpGet("/readyz")]
    [ProducesResponseType(typeof(HealthStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(HealthStatusResponse), StatusCodes.Status503ServiceUnavailable)]
    public ActionResult<HealthStatusResponse> GetReadiness()
    {
        if (!_readinessState.IsReady)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new HealthStatusResponse("draining"));
        }

        return Ok(new HealthStatusResponse("ready"));
    }
}
