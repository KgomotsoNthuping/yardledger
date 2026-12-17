using Microsoft.AspNetCore.Mvc;
using YardLedger.Api.Contracts;

namespace YardLedger.Api.Controllers;

[ApiController]
[Route("api/v1/status")]
[Tags("Status")]
[Produces("application/json")]
public sealed class StatusController : ControllerBase
{
    [HttpGet(Name = "GetApiStatus")]
    [EndpointSummary("Get the service name and API version")]
    [ProducesResponseType(typeof(ApiStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public ActionResult<ApiStatusResponse> Get() => new ApiStatusResponse("YardLedger", "v1");
}
