using System.Diagnostics;
using Shouldly;
using Xunit;

namespace ClosVerdeApp.Api.Tests.MultiInstance;

/// <summary>Redis carries realtime events only: losing it must not slow down, fail or stop anything else.</summary>
public sealed class RedisOutageTests(ClusterFixture cluster) : IClassFixture<ClusterFixture>
{
	private string Token => cluster.Keycloak.CreateToken(Guid.NewGuid(), "Alice", "admin");

	[Fact]
	public async Task OutageDegradesRealtimeOnlyAndRealtimeComesBack()
	{
		await using var instance = cluster.Launch(cluster.NewDatabase());
		await instance.WaitUntilHealthy();
		using var api = instance.CreateClient(Token);
		await using var topics = await instance.Listen("messages", "TopicChanged", Token);

		var before = await RealtimeAcrossInstancesTests.Post(api, "/api/topics", new { name = "avant" });
		await topics.WaitFor(before);

		await cluster.PauseRedis();
		try
		{
			var elapsed = Stopwatch.StartNew();
			var topicId = await RealtimeAcrossInstancesTests.Post(api, "/api/topics", new { name = "pendant" });
			await RealtimeAcrossInstancesTests.Post(api, $"/api/topics/{topicId}/messages", new { contentHtml = "<p>pendant</p>" });
			elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(3));
			await instance.WaitUntilHealthy();
		}
		finally
		{
			await cluster.ResumeRedis();
		}

		await RealtimeWorksAgain(instance, api);
	}

	[Fact]
	public async Task InstanceStartedDuringAnOutageGetsRealtimeOnceRedisIsBack()
	{
		await cluster.PauseRedis();
		await using var instance = cluster.Launch(cluster.NewDatabase());
		try
		{
			await instance.WaitUntilHealthy();
			// The backplane cannot subscribe: the hub closes the connection, and the client retries later.
			await using var refused = await instance.Listen("messages", "TopicChanged", Token);
			await refused.Closed.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
			refused.Ready.IsCompleted.ShouldBeFalse();
		}
		finally
		{
			await cluster.ResumeRedis();
		}

		using var api = instance.CreateClient(Token);
		await RealtimeWorksAgain(instance, api);
	}

	[Fact]
	public async Task EventsHeldDuringAnOutageAreNotDeliveredLate()
	{
		var mongo = cluster.NewDatabase();
		await using var connected = cluster.Launch(mongo);
		await connected.WaitUntilHealthy();
		await using var topics = await connected.Listen("messages", "TopicChanged", Token);
		await topics.Ready.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

		await cluster.PauseRedis();
		await using var started = cluster.Launch(mongo);
		using var api = started.CreateClient(Token);
		var held = new List<Guid>();
		try
		{
			await started.WaitUntilHealthy();
			for (var i = 0; i < 3; i++) held.Add(await RealtimeAcrossInstancesTests.Post(api, "/api/topics", new { name = "pendant" }));
			// Longer than the accepted delay, shorter than the connection attempt to Redis (two tries of 5 s).
			await Task.Delay(TimeSpan.FromSeconds(7), TestContext.Current.CancellationToken);
		}
		finally
		{
			await cluster.ResumeRedis();
		}

		await Eventually.True(async () =>
		{
			var id = await RealtimeAcrossInstancesTests.Post(api, "/api/topics", new { name = "après" });
			await Task.Delay(500);
			return topics.Count(id) == 1;
		}, TimeSpan.FromSeconds(40), "new events on the client that stayed connected");
		held.ShouldAllBe(id => topics.Count(id) == 0);
	}

	/// <summary>Same loop as the front: reconnect until the hub answers, then expect events.</summary>
	private async Task RealtimeWorksAgain(ApiInstance instance, HttpClient api)
	{
		var token = Token;
		await Eventually.True(async () =>
		{
			try
			{
				await using var topics = await instance.Listen("messages", "TopicChanged", token);
				var id = await RealtimeAcrossInstancesTests.Post(api, "/api/topics", new { name = "après" });
				await topics.WaitFor(id, TimeSpan.FromSeconds(2));
				topics.Ready.IsCompleted.ShouldBeTrue();
				return true;
			}
			catch (Exception e) when (e is not ShouldAssertException)
			{
				return false;
			}
		}, TimeSpan.FromSeconds(40), "realtime events after the Redis outage");
	}
}
