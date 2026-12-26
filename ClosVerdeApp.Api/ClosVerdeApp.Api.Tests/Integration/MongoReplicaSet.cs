using System.Net;
using System.Net.Sockets;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using MongoDB.Bson;
using MongoDB.Driver;

namespace ClosVerdeApp.Api.Tests.Integration;

/// <summary>
/// A throwaway MongoDB replica set: transactions need one. All the members run in one container, on ports that are
/// the same inside and outside, so that the addresses they announce are also valid for the tests.
/// </summary>
public sealed class MongoReplicaSet : IAsyncDisposable
{
	private readonly int[] _ports;
	private readonly IContainer _container;

	public MongoReplicaSet(int members)
	{
		_ports = FreePorts(members);
		var mongods = _ports.Select(port =>
			$"mkdir -p /data/{port} && exec mongod --replSet rs --port {port} --dbpath /data/{port} --bind_ip_all --wiredTigerCacheSizeGB 0.25 --setParameter enableTestCommands=1 & echo $! > /data/{port}.pid");
		_container = _ports
			.Aggregate(new ContainerBuilder("mongo:7"), (builder, port) => builder.WithPortBinding(port, port))
			.WithEntrypoint("bash", "-c", $"{string.Join('\n', mongods)}\nwait")
			.WithWaitStrategy(_ports.Aggregate(Wait.ForUnixContainer(), (wait, port) => wait.UntilCommandIsCompleted("mongosh", "--quiet", "--port", $"{port}", "--eval", "1")))
			.Build();
	}

	/// <summary>Same shape as in production: every host, no <c>replicaSet</c> option.</summary>
	public string ConnectionString(string database) =>
		$"mongodb://{string.Join(',', _ports.Select(port => $"127.0.0.1:{port}"))}/{database}";

	/// <summary>The primary alone, without discovery of the other members.</summary>
	public string DirectConnectionString(string database) => $"mongodb://127.0.0.1:{_ports[0]}/{database}?directConnection=true";

	public async Task StartAsync()
	{
		await _container.StartAsync();
		// The first member is preferred, so that no election moves the primary during a test.
		var members = _ports.Select((port, i) => $"{{ _id: {i}, host: '127.0.0.1:{port}', priority: {(i == 0 ? 2 : 1)} }}");
		var initiated = await _container.ExecAsync(["mongosh", "--quiet", "--port", $"{_ports[0]}", "--eval",
			$"rs.initiate({{ _id: 'rs', members: [{string.Join(',', members)}] }}); while (!db.hello().isWritablePrimary) sleep(100);"]);
		if (initiated.ExitCode != 0) throw new InvalidOperationException($"The replica set did not start: {initiated.Stdout}{initiated.Stderr}");
	}

	/// <summary>Makes the primary answer the next command of this name as <paramref name="failure"/> says.</summary>
	public async Task FailNext(string command, BsonDocument failure)
	{
		using var client = new MongoClient(ConnectionString("admin"));
		await client.GetDatabase("admin").RunCommandAsync<BsonDocument>(new BsonDocument
		{
			["configureFailPoint"] = "failCommand",
			["mode"] = new BsonDocument("times", 1),
			["data"] = new BsonDocument("failCommands", new BsonArray { command }).Merge(failure),
		});
	}

	/// <summary>The primary stops answering with its connections still open, as when its node loses power. It does not come back.</summary>
	public async Task FreezePrimary()
	{
		var frozen = await _container.ExecAsync(["bash", "-c", $"pid=$(cat /data/{_ports[0]}.pid); kill -STOP $pid && sleep 0.1 && grep -q '^State:.*T' /proc/$pid/status"]);
		if (frozen.ExitCode != 0) throw new InvalidOperationException($"The primary is not frozen: {frozen.Stderr}");
	}

	public ValueTask DisposeAsync() => _container.DisposeAsync();

	private static int[] FreePorts(int count)
	{
		var listeners = Enumerable.Range(0, count).Select(_ => new TcpListener(IPAddress.Loopback, 0)).ToList();
		listeners.ForEach(listener => listener.Start());
		var ports = listeners.Select(listener => ((IPEndPoint)listener.LocalEndpoint).Port).ToArray();
		listeners.ForEach(listener => listener.Dispose());
		return ports;
	}
}
