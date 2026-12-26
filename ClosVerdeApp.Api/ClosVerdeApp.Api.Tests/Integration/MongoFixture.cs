using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ClosVerdeApp.Api.Tests.Integration;

/// <summary>
/// Spins up a throwaway MongoDB replica set once for the whole test class and exposes an
/// <see cref="IConfiguration"/> wired with its connection string (key <c>ConnectionStrings:MongoDB</c>),
/// matching what <c>MongoContext</c> expects.
/// </summary>
public sealed class MongoFixture : IAsyncLifetime
{
	private readonly MongoReplicaSet _mongo = new(members: 1);

	public IConfiguration Configuration { get; private set; } = null!;

	public async ValueTask InitializeAsync()
	{
		await _mongo.StartAsync();
		Configuration = ConfigurationFor("clos_verde_tests");
	}

	/// <summary>Same server, empty database.</summary>
	public IConfiguration NewDatabase() => ConfigurationFor($"cv_{Guid.NewGuid():N}");

	/// <summary>Empty database, reached with <c>directConnection=true</c>.</summary>
	public IConfiguration NewDatabaseWithDirectConnection() => Configure(_mongo.DirectConnectionString($"cv_{Guid.NewGuid():N}"));

	private IConfiguration ConfigurationFor(string database) => Configure(_mongo.ConnectionString(database));

	private static IConfiguration Configure(string connectionString) => new ConfigurationBuilder()
		.AddInMemoryCollection(new Dictionary<string, string?>
		{
			["ConnectionStrings:MongoDB"] = connectionString,
		})
		.Build();

	public async ValueTask DisposeAsync()
	{
		await _mongo.DisposeAsync();
	}
}
