using ClosVerdeApp.Api.Abstractions.Interfaces.Services;
using ClosVerdeApp.Api.Abstractions.Models.Transports;

namespace ClosVerdeApp.Api.Web.Technical.Hubs;

/// <summary>
/// SignalR-backed implementation of <see cref="IFeedbackRealtimePublisher"/>. The hub is
/// admin-only, so broadcasting to <c>Clients.All</c> targets exactly the admin connections.
/// </summary>
public sealed class FeedbackHubPublisher(BestEffortBroadcaster<FeedbackHub, IFeedbackClient> broadcaster) : IFeedbackRealtimePublisher
{
	public Task PublishFeedbackCreated(Feedback feedback) =>
		broadcaster.Send(nameof(IFeedbackClient.FeedbackChanged), clients => clients.All.FeedbackChanged(new FeedbackChangedEvent
		{
			Action = RealtimeChangeAction.Created,
			FeedbackId = feedback.Id,
			Feedback = feedback,
		}));

	public Task PublishFeedbackUpdated(Feedback feedback) =>
		broadcaster.Send(nameof(IFeedbackClient.FeedbackChanged), clients => clients.All.FeedbackChanged(new FeedbackChangedEvent
		{
			Action = RealtimeChangeAction.Updated,
			FeedbackId = feedback.Id,
			Feedback = feedback,
		}));
}
