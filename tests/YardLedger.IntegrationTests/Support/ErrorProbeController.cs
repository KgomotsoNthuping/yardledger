using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using YardLedger.Application.Exceptions;
using YardLedger.Domain.Exceptions;

namespace YardLedger.IntegrationTests.Support;

[ApiController]
[Route("__tests/errors")]
public sealed class ErrorProbeController : ControllerBase
{
    public const string PrivateMarker = "SyntheticTenant_0820000000_123456789_Amount250000";

    [HttpGet("unexpected")]
    public IActionResult Unexpected() => throw new InvalidOperationException(PrivateMarker);

    [HttpGet("not-found")]
    public IActionResult NotFoundResource() => throw new ResourceNotFoundException();

    [HttpGet("conflict")]
    public IActionResult ConflictResource() => throw new ResourceConflictException();

    [HttpGet("domain-validation")]
    public IActionResult InvalidRental() => throw new DomainValidationException(PrivateMarker);

    [HttpGet("domain-conflict")]
    public IActionResult ConflictingRental() => throw new DomainConflictException(PrivateMarker);

    [HttpGet("bad-request/{code:int}")]
    public IActionResult InvalidHttpRequest(int code) => throw new BadHttpRequestException(PrivateMarker, code);

    [HttpGet("query")]
    public IActionResult Query([FromQuery] int count) => Ok(count);

    [HttpPost("validate")]
    public IActionResult ValidateBody([FromBody] ProbeRequest request) => Ok();

    [HttpGet("status/{code:int}")]
    public IActionResult EmptyStatus(int code) => StatusCode(code);

    [HttpGet("detail")]
    public IActionResult ExplicitDetail() => Problem(detail: PrivateMarker);
}

public sealed class ProbeRequest
{
    [Required]
    public string? Name { get; init; }

    [Range(1, long.MaxValue)]
    public long AmountCents { get; init; }
}
