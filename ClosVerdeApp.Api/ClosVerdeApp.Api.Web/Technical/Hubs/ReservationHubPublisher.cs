using ClosVerdeApp.Api.Abstractions.Interfaces.Services;
using ClosVerdeApp.Api.Abstractions.Models.Transports;
using Microsoft.AspNetCore.SignalR;

namespace ClosVerdeApp.Api.Web.Technical.Hubs;

public sealed class ReservationHubPublisher(IHubContext<ReservationHub, IReservationClient> hubContext, ILogger<ReservationHubPublisher> logger) : IReservationRealtimePublisher
{
	public Task PublishCreated(Reservation reservation) =>
		BestEffortBroadcast.Send(logger, nameof(IReservationClient.ReservationChanged), () => hubContext.Clients.All.ReservationChanged(new ReservationChangedEvent { Action = RealtimeChangeAction.Created, Reservation = reservation }));

	public Task PublishUpdated(Reservation reservation) =>
		BestEffortBroadcast.Send(logger, nameof(IReservationClient.ReservationChanged), () => hubContext.Clients.All.ReservationChanged(new ReservationChangedEvent { Action = RealtimeChangeAction.Updated, Reservation = reservation }));

	public Task PublishDeleted(Reservation reservation) =>
		BestEffortBroadcast.Send(logger, nameof(IReservationClient.ReservationChanged), () => hubContext.Clients.All.ReservationChanged(new ReservationChangedEvent { Action = RealtimeChangeAction.Deleted, Reservation = reservation }));
}
