using System.Net;
using MongoDB.Bson;
using Shouldly;
using Xunit;

namespace ClosVerdeApp.Api.Tests.MultiInstance;

/// <summary>Failures that make the MongoDB driver repeat the commit or the whole transaction of a booking.</summary>
public sealed class BookingRetryTests(ClusterFixture cluster) : IClassFixture<ClusterFixture>
{
	[Theory]
	[InlineData("insert", "{ errorCode: 112 }")] // WriteConflict
	[InlineData("aggregate", "{ errorCode: 112 }")] // The search for an overlap
	[InlineData("commitTransaction", "{ errorCode: 251 }")] // NoSuchTransaction: nothing was committed
	[InlineData("commitTransaction", "{ closeConnection: true }")]
	[InlineData("commitTransaction", "{ writeConcernError: { code: 91, errmsg: 'committed, but the primary is shutting down' } }")]
	[InlineData("commitTransaction", "{ blockConnection: true, blockTimeMS: 15000 }")] // Longer than the socket timeout
	public async Task RepeatedAttemptBooksAndAnnouncesOnce(string command, string failure)
	{
		await using var pods = await BookingPods.Start(cluster);
		await using var events = await pods.Listen();
		await pods.Create(0, hour: 0);
		await cluster.Mongo.FailNext(command, BsonDocument.Parse(failure));

		var answer = await pods.Create(0, hour: 2);

		answer.Status.ShouldBe(HttpStatusCode.Created);
		(await pods.Stored(2, 3)).ShouldBe([answer.Id]);
		await events.WaitFor((await pods.Create(0, hour: 4)).Id);
		events.Count(answer.Id).ShouldBe(1);
		events.Total.ShouldBe(3);
	}
}
