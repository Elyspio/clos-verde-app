using ClosVerdeApp.Api.Abstractions.Interfaces.Services;
using ClosVerdeApp.Api.Abstractions.Models.Transports;

namespace ClosVerdeApp.Api.Web.Technical.Hubs;

public sealed class ReservationHubPublisher(BestEffortBroadcaster<ReservationHub, IReservationClient> broadcaster) : IReservationRealtimePublisher
{
	public Task PublishCreated(Reservation reservation) =>
		broadcaster.Send(nameof(IReservationClient.ReservationChanged), clients => clients.All.ReservationChanged(new ReservationChangedEvent { Action = RealtimeChangeAction.Created, Reservation = reservation }));

	public Task PublishUpdated(Reservation reservation) =>
		broadcaster.Send(nameof(IReservationClient.ReservationChanged), clients => clients.All.ReservationChanged(new ReservationChangedEvent { Action = RealtimeChangeAction.Updated, Reservation = reservation }));

	public Task PublishDeleted(Reservation reservation) =>
		broadcaster.Send(nameof(IReservationClient.ReservationChanged), clients => clients.All.ReservationChanged(new ReservationChangedEvent { Action = RealtimeChangeAction.Deleted, Reservation = reservation }));
}
