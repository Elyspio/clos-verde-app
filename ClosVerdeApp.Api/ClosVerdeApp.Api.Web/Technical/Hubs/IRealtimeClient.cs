namespace ClosVerdeApp.Api.Web.Technical.Hubs;

/// <summary>What every hub sends, whatever its events.</summary>
public interface IRealtimeClient
{
	/// <summary>
	/// The connection receives events from now on. SignalR completes the handshake before it subscribes to
	/// Redis, so a client cannot tell on its own whether it is connected or about to be refused.
	/// </summary>
	Task Ready();
}
