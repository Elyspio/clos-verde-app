namespace ClosVerdeApp.Api.Web.Technical.Hubs;

/// <summary>
/// Sends realtime events without making the caller wait or fail: MongoDB is the source of truth and
/// clients reload it when they reconnect. An unreachable Redis backplane would otherwise hold every
/// write for several seconds, then turn it into an error although it is already stored.
/// </summary>
internal static class BestEffortBroadcast
{
	/// <summary>Starts <paramref name="send"/> before returning, so successive events keep their order.</summary>
	public static Task Send(ILogger logger, string eventName, Func<Task> send)
	{
		_ = Observe(logger, eventName, send);
		return Task.CompletedTask;
	}

	private static async Task Observe(ILogger logger, string eventName, Func<Task> send)
	{
		try
		{
			await send();
		}
		catch (Exception ex)
		{
			logger.LogWarning(ex, "Could not broadcast {Event}", eventName);
		}
	}
}
