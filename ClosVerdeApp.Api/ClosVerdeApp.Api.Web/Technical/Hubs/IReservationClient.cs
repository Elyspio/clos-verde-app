using ClosVerdeApp.Api.Abstractions.Models.Transports;

namespace ClosVerdeApp.Api.Web.Technical.Hubs;

public interface IReservationClient : IRealtimeClient
{
	Task ReservationChanged(ReservationChangedEvent change);
}
