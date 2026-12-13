using PartnerPassPlatform.Core;

namespace PartnerPassPlatform.Api;

public sealed class CurrentPartner(IHttpContextAccessor accessor) : ICurrentPartner
{
    public Guid? PartnerId =>
        accessor.HttpContext?.User.Identity?.IsAuthenticated == true &&
        Guid.TryParse(accessor.HttpContext.User.FindFirst("azp")?.Value, out var id) && id != Guid.Empty
            ? id : null;
}
