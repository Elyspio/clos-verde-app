using Microsoft.AspNetCore.SignalR;

namespace ClosVerdeApp.Api.Web.Technical.Hubs;

/// <summary>Broadcast hub that tells each client when it is really subscribed.</summary>
public abstract class RealtimeHub<TClient> : Hub<TClient> where TClient : class, IRealtimeClient
{
	/// <summary>Runs after the subscription to Redis, and not at all when that subscription failed.</summary>
	public override Task OnConnectedAsync() => Clients.Caller.Ready();
}
