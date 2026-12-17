using System.Security.Claims;
using YardLedger.Application.Rentals;

namespace YardLedger.Api.Authentication;

public sealed class LandlordContext(IHttpContextAccessor accessor) : ILandlordContext
{
    public Guid LandlordId => GetLandlordId(accessor.HttpContext?.User);

    internal static Guid GetLandlordId(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true) return Guid.Empty;
        var subjects = user.FindAll("sub").Take(2).ToArray();
        return subjects.Length == 1 && Guid.TryParse(subjects[0].Value, out var id) && id != Guid.Empty
            ? id : Guid.Empty;
    }
}
