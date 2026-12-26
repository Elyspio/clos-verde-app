using ClosVerdeApp.Api.Abstractions.Interfaces.Services;
using ClosVerdeApp.Api.Abstractions.Models.Transports;
using Microsoft.AspNetCore.SignalR;

namespace ClosVerdeApp.Api.Web.Technical.Hubs;

/// <summary>SignalR-backed implementation of <see cref="IMessageRealtimePublisher"/>.</summary>
public sealed class MessageHubPublisher(IHubContext<MessageHub, IMessageClient> hubContext, ILogger<MessageHubPublisher> logger) : IMessageRealtimePublisher
{
	public Task PublishTopicCreated(Topic topic) =>
		BestEffortBroadcast.Send(logger, nameof(IMessageClient.TopicChanged), () => hubContext.Clients.All.TopicChanged(new TopicChangedEvent { Action = RealtimeChangeAction.Created, TopicId = topic.Id, Topic = topic }));

	public Task PublishTopicUpdated(Topic topic) =>
		BestEffortBroadcast.Send(logger, nameof(IMessageClient.TopicChanged), () => hubContext.Clients.All.TopicChanged(new TopicChangedEvent { Action = RealtimeChangeAction.Updated, TopicId = topic.Id, Topic = topic }));

	public Task PublishTopicDeleted(Guid topicId) =>
		BestEffortBroadcast.Send(logger, nameof(IMessageClient.TopicChanged), () => hubContext.Clients.All.TopicChanged(new TopicChangedEvent { Action = RealtimeChangeAction.Deleted, TopicId = topicId }));

	public Task PublishMessageCreated(Message message) =>
		BestEffortBroadcast.Send(logger, nameof(IMessageClient.MessageChanged), () => hubContext.Clients.All.MessageChanged(new MessageChangedEvent { Action = RealtimeChangeAction.Created, TopicId = message.TopicId, MessageId = message.Id, Message = message }));

	public Task PublishMessageUpdated(Message message) =>
		BestEffortBroadcast.Send(logger, nameof(IMessageClient.MessageChanged), () => hubContext.Clients.All.MessageChanged(new MessageChangedEvent { Action = RealtimeChangeAction.Updated, TopicId = message.TopicId, MessageId = message.Id, Message = message }));

	public Task PublishMessageDeleted(Guid topicId, Guid messageId) =>
		BestEffortBroadcast.Send(logger, nameof(IMessageClient.MessageChanged), () => hubContext.Clients.All.MessageChanged(new MessageChangedEvent { Action = RealtimeChangeAction.Deleted, TopicId = topicId, MessageId = messageId }));

	public Task PublishReadReceiptUpdated(Guid userId, Guid topicId, DateTime lastReadAt) =>
		BestEffortBroadcast.Send(logger, nameof(IMessageClient.ReadReceiptUpdated), () => hubContext.Clients.User(userId.ToString()).ReadReceiptUpdated(topicId, lastReadAt));
}
