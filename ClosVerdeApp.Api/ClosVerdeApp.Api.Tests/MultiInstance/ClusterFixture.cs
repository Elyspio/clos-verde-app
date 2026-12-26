using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace ClosVerdeApp.Api.Tests.MultiInstance;

/// <summary>What the pods share: one MongoDB, one Redis and one OIDC authority. Every test works in its own database.</summary>
public sealed class ClusterFixture : IAsyncLifetime
{
	private readonly IContainer _mongo = new ContainerBuilder("mongo:7")
		.WithPortBinding(27017, true)
		.WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Waiting for connections"))
		.Build();

	private readonly IContainer _redis = new ContainerBuilder("redis:8.2")
		.WithPortBinding(6379, true)
		.WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Ready to accept connections"))
		.Build();

	public FakeKeycloak Keycloak { get; } = new();

	/// <summary>
	/// Read once: a paused container does not report its ports. abortConnect=false is common in
	/// deployed connection strings, and must not break the first connection of the backplane. One retry
	/// instead of three only shortens the tests.
	/// </summary>
	private string _redisConnectionString = null!;

	public async ValueTask InitializeAsync()
	{
		await Task.WhenAll(_mongo.StartAsync(), _redis.StartAsync(), Keycloak.StartAsync());
		_redisConnectionString = $"{_redis.Hostname}:{_redis.GetMappedPublicPort(6379)},abortConnect=false,connectRetry=1";
	}

	public async ValueTask DisposeAsync()
	{
		await Keycloak.DisposeAsync();
		await _mongo.DisposeAsync();
		await _redis.DisposeAsync();
	}

	public string NewDatabase() =>
		$"mongodb://{_mongo.Hostname}:{_mongo.GetMappedPublicPort(27017)}/cv_{Guid.NewGuid():N}";

	public static IConfiguration ConfigurationFor(string mongo) => new ConfigurationBuilder()
		.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:MongoDB"] = mongo })
		.Build();

	/// <summary>Freezes Redis with its connections still open, as when its node loses power.</summary>
	public Task PauseRedis() => _redis.PauseAsync();

	public Task ResumeRedis() => _redis.UnpauseAsync();

	public ApiInstance Launch(string mongo) => ApiInstance.Launch(mongo, _redisConnectionString, Keycloak.Authority);

	/// <summary>Two pods started at the same time on the same database.</summary>
	public async Task<(ApiInstance First, ApiInstance Second)> LaunchTwo(string mongo)
	{
		var (first, second) = (Launch(mongo), Launch(mongo));
		await Task.WhenAll(first.WaitUntilHealthy(), second.WaitUntilHealthy());
		return (first, second);
	}
}
