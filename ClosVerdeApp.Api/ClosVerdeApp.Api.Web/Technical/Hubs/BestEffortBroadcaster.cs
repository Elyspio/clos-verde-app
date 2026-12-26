using System.Diagnostics;
using Microsoft.AspNetCore.SignalR;

namespace ClosVerdeApp.Api.Web.Technical.Hubs;

/// <summary>
/// Sends the events of one hub without making the caller wait or fail: MongoDB is the source of truth and
/// clients reload it when they reconnect. An unreachable Redis backplane would otherwise hold every
/// write for several seconds, then turn it into an error although it is already stored.
/// </summary>
public sealed class BestEffortBroadcaster<THub, TClient>(IHubContext<THub, TClient> hub, ILogger<BestEffortBroadcaster<THub, TClient>> logger)
	where THub : Hub<TClient>
	where TClient : class, IRealtimeClient
{
	/// <summary>An event delivered later than this could overwrite newer data on the clients.</summary>
	private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(5);

	private readonly Lock _lock = new();
	private Task? _connection;

	/// <summary>Once Redis is connected, starts <paramref name="send"/> before returning: successive events keep their order.</summary>
	public Task Send(string eventName, Func<IHubClients<TClient>, Task> send)
	{
		_ = Observe(eventName, send);
		return Task.CompletedTask;
	}

	private async Task Observe(string eventName, Func<IHubClients<TClient>, Task> send)
	{
		var raisedAt = Stopwatch.GetTimestamp();
		try
		{
			await Connection().WaitAsync(MaxDelay);
			if (Stopwatch.GetElapsedTime(raisedAt) > MaxDelay) throw new TimeoutException("The event is too old.");
			await send(hub.Clients);
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Could not broadcast {Event}", eventName);
		}
	}

	/// <summary>
	/// SignalR connects to Redis on first use and holds every event until then, however long it takes. A message
	/// to a group without members makes it connect with nothing to deliver. Afterwards StackExchange.Redis
	/// limits the wait itself. Without Redis, this completes at once.
	/// </summary>
	private Task Connection()
	{
		lock (_lock)
		{
			if (_connection is null || _connection.IsFaulted || _connection.IsCanceled)
				_connection = hub.Clients.Group("backplane-probe").Ready();
			return _connection;
		}
	}
}
