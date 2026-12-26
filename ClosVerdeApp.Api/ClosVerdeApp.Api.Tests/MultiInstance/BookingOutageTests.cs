using System.Diagnostics;
using System.Net;
using MongoDB.Bson;
using MongoDB.Driver;
using Shouldly;
using Xunit;

namespace ClosVerdeApp.Api.Tests.MultiInstance;

/// <summary>
/// Bookings sent while the replica set elects another primary: every answer is true, and none is an internal error.
/// A 503 is allowed, since a slow election can last longer than the accepted wait.
/// </summary>
public sealed class BookingDuringAnElectionTests(ClusterFixture cluster, ITestOutputHelper output) : IClassFixture<ClusterFixture>
{
	[Fact]
	public async Task PeriodsAreBookedOnceWithoutInternalError()
	{
		const int periods = 25;
		await using var pods = await BookingPods.Start(cluster);
		var bookings = new List<Task<(int Hour, BookingAnswer Answer)>>();

		for (var hour = 0; hour < periods; hour++)
		{
			if (hour == 3) await cluster.Mongo.FreezePrimary();
			// The same period on both processes.
			for (var i = 0; i < 2; i++) bookings.Add(Book(i + 2 * (hour % 5), hour));
			await Task.Delay(800, TestContext.Current.CancellationToken);
		}
		var answers = await Task.WhenAll(bookings);

		output.WriteLine(string.Join(", ", answers.GroupBy(a => a.Answer.Status).Select(g => $"{g.Key}: {g.Count()}")));
		answers.ShouldAllBe(a => a.Answer.Status == HttpStatusCode.Created || a.Answer.Status == HttpStatusCode.Conflict || a.Answer.Status == HttpStatusCode.ServiceUnavailable);
		var booked = answers.Where(a => a.Answer.Status == HttpStatusCode.Created).ToList();
		booked.Select(a => a.Hour).ShouldBeUnique();
		booked.Count.ShouldBeGreaterThan(periods / 2);
		(await pods.Stored(0, periods)).ShouldBe(booked.Select(a => a.Answer.Id), ignoreOrder: true);

		async Task<(int, BookingAnswer)> Book(int client, int hour) => (hour, await pods.Create(client, hour));
	}
}

/// <summary>The worst moment to lose the primary: the commit is sent, and its answer never comes.</summary>
public sealed class PrimaryLostDuringACommitTests(ClusterFixture cluster, ITestOutputHelper output) : IClassFixture<ClusterFixture>
{
	[Fact]
	public async Task AnswerSaysWhetherTheBookingIsStored()
	{
		await using var pods = await BookingPods.Start(cluster);
		await using var events = await pods.Listen();
		await cluster.Mongo.FailNext("commitTransaction", BsonDocument.Parse("{ blockConnection: true, blockTimeMS: 5000 }"));

		var booking = pods.Create(0, hour: 0);
		await Task.Delay(1000, TestContext.Current.CancellationToken);
		booking.IsCompleted.ShouldBeFalse();
		await cluster.Mongo.FreezePrimary();
		var answer = await booking;

		output.WriteLine($"{answer.Status}: {answer.Body}");
		var stored = await pods.Stored(0, 1);
		if (answer.Status == HttpStatusCode.Created) stored.ShouldBe([answer.Id]);
		else
		{
			answer.Status.ShouldBe(HttpStatusCode.ServiceUnavailable);
			stored.ShouldBeEmpty();
		}
		await events.WaitFor((await pods.Create(0, hour: 2)).Id);
		events.Total.ShouldBe(stored.Count + 1);
	}
}

/// <summary>A process that dies in the middle of a booking keeps the calendar locked until MongoDB drops its transaction.</summary>
public sealed class AbandonedBookingTests(ClusterFixture cluster) : IClassFixture<ClusterFixture>
{
	[Fact]
	public async Task NextBookingIsRefusedBeforeTheProxyGivesUp()
	{
		var url = cluster.NewDatabase();
		await using var pods = await BookingPods.Start(cluster, url);
		using var client = new MongoClient(url);
		using var abandoned = await client.StartSessionAsync(cancellationToken: TestContext.Current.CancellationToken);
		abandoned.StartTransaction();
		await client.GetDatabase(MongoUrl.Create(url).DatabaseName).GetCollection<BsonDocument>("CalendarLock")
			.UpdateOneAsync(abandoned, new BsonDocument("_id", "calendar"), Builders<BsonDocument>.Update.Inc("version", 1L), cancellationToken: TestContext.Current.CancellationToken);

		var elapsed = Stopwatch.StartNew();
		var refused = await pods.Create(0, hour: 0);

		refused.Status.ShouldBe(HttpStatusCode.ServiceUnavailable);
		refused.Body.ShouldContain("réessayez");
		elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(25)); // The public proxy waits for 30 s.

		await abandoned.AbortTransactionAsync(TestContext.Current.CancellationToken);
		(await pods.Stored(0, 1)).ShouldBeEmpty();
		(await pods.Create(0, hour: 0)).Status.ShouldBe(HttpStatusCode.Created);
	}
}
