using YardLedger.Application.Rentals;

namespace YardLedger.Api.Authentication;

public sealed class LandlordContext(IHttpContextAccessor accessor) : ILandlordContext
{
    public Guid LandlordId => Guid.TryParse(accessor.HttpContext?.User.FindFirst("sub")?.Value, out var id)
        ? id : Guid.Empty;
}
