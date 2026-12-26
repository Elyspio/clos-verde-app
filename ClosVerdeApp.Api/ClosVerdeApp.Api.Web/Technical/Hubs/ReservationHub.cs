using Microsoft.AspNetCore.Authorization;

namespace ClosVerdeApp.Api.Web.Technical.Hubs;

[Authorize]
public sealed class ReservationHub : RealtimeHub<IReservationClient>
{
}
