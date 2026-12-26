using ClosVerdeApp.Api.Abstractions.Interfaces.Services;
using ClosVerdeApp.Api.Abstractions.Models.Transports;

namespace ClosVerdeApp.Api.Web.Technical.Hubs;

/// <summary>SignalR-backed implementation of <see cref="IMessageRealtimePublisher"/>.</summary>
public sealed class MessageHubPublisher(BestEffortBroadcaster<MessageHub, IMessageClient> broadcaster) : IMessageRealtimePublisher
{
	public Task PublishTopicCreated(Topic topic) =>
		broadcaster.Send(nameof(IMessageClient.TopicChanged), clients => clients.All.TopicChanged(new TopicChangedEvent { Action = RealtimeChangeAction.Created, TopicId = topic.Id, Topic = topic }));

	public Task PublishTopicUpdated(Topic topic) =>
		broadcaster.Send(nameof(IMessageClient.TopicChanged), clients => clients.All.TopicChanged(new TopicChangedEvent { Action = RealtimeChangeAction.Updated, TopicId = topic.Id, Topic = topic }));

	public Task PublishTopicDeleted(Guid topicId) =>
		broadcaster.Send(nameof(IMessageClient.TopicChanged), clients => clients.All.TopicChanged(new TopicChangedEvent { Action = RealtimeChangeAction.Deleted, TopicId = topicId }));

	public Task PublishMessageCreated(Message message) =>
		broadcaster.Send(nameof(IMessageClient.MessageChanged), clients => clients.All.MessageChanged(new MessageChangedEvent { Action = RealtimeChangeAction.Created, TopicId = message.TopicId, MessageId = message.Id, Message = message }));

	public Task PublishMessageUpdated(Message message) =>
		broadcaster.Send(nameof(IMessageClient.MessageChanged), clients => clients.All.MessageChanged(new MessageChangedEvent { Action = RealtimeChangeAction.Updated, TopicId = message.TopicId, MessageId = message.Id, Message = message }));

	public Task PublishMessageDeleted(Guid topicId, Guid messageId) =>
		broadcaster.Send(nameof(IMessageClient.MessageChanged), clients => clients.All.MessageChanged(new MessageChangedEvent { Action = RealtimeChangeAction.Deleted, TopicId = topicId, MessageId = messageId }));

	public Task PublishReadReceiptUpdated(Guid userId, Guid topicId, DateTime lastReadAt) =>
		broadcaster.Send(nameof(IMessageClient.ReadReceiptUpdated), clients => clients.User(userId.ToString()).ReadReceiptUpdated(topicId, lastReadAt));
}
