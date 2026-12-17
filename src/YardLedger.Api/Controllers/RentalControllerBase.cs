using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace YardLedger.Api.Controllers;

[ApiController]
[Authorize(Policy = "Landlord")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RentalProduces]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
[ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
public abstract class RentalControllerBase : ControllerBase;

public sealed class RentalProducesAttribute()
    : ProducesAttribute("application/json")
{
    public override void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult result &&
            result.Value is ProblemDetails)
        {
            result.ContentTypes.Clear();
            result.ContentTypes.Add("application/problem+json");
            return;
        }

        base.OnResultExecuting(context);
    }
}