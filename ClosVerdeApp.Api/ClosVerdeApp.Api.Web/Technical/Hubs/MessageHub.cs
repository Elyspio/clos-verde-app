using Microsoft.AspNetCore.Authorization;

namespace ClosVerdeApp.Api.Web.Technical.Hubs;

/// <summary>SignalR hub mapped at <c>/hubs/messages</c>. Pure broadcast hub, no inbound methods.</summary>
[Authorize]
public sealed class MessageHub : RealtimeHub<IMessageClient>
{
}
