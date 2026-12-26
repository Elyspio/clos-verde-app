using Elyspio.Utils.Telemetry;
using Elyspio.Utils.Telemetry.MongoDB.Business;
using MongoDB.Driver;
using MongoDB.Driver.Core.Configuration;

namespace ClosVerdeApp.Api.Adapters.Mongo.Technical;

/// <summary>
///     Manage mongo client
/// </summary>
public static class MongoClientFactory
{
	/// <summary>
	///     The driver waits forever by default: when the node of the primary disappears, operations in progress never end.
	/// </summary>
	private static readonly TimeSpan DefaultSocketTimeout = TimeSpan.FromSeconds(10);

	/// <summary>
	///     Create mongo client with telemetry support
	/// </summary>
	/// <param name="connectionString"></param>
	/// <returns></returns>
	public static (MongoClient Client, MongoUrl Url) Create(string connectionString)
	{
		var mongoUrl = new MongoUrl(connectionString);
		var clientSettings = MongoClientSettings.FromUrl(mongoUrl);
		if (new ConnectionString(connectionString).SocketTimeout is null) clientSettings.SocketTimeout = DefaultSocketTimeout;
		clientSettings.ClusterConfigurator = cb => cb.Subscribe(new MongoDbActivityEventSubscriber());

		return (new MongoClient(clientSettings), mongoUrl);
	}
}