using System.Net;
using Shouldly;
using Xunit;

namespace ClosVerdeApp.Api.Tests.MultiInstance;

/// <summary>Bookings sent at the same moment to two API processes: a period belongs to one reservation.</summary>
public sealed class BookingAcrossInstancesTests(ClusterFixture cluster) : IClassFixture<ClusterFixture>
{
	private const int Simultaneous = BookingPods.Clients;

	[Fact]
	public async Task SimultaneousBookingsOfOnePeriodLeaveOne()
	{
		await using var pods = await BookingPods.Start(cluster);
		await using var events = await pods.Listen();

		// The first round also creates the collections.
		for (var round = 0; round < 5; round++)
		{
			var hour = round * 2;
			var answers = await Task.WhenAll(Enumerable.Range(0, Simultaneous).Select(i => pods.Create(i, hour)));

			ShouldHaveOneWinner(answers);
			var stored = await pods.Stored(hour, hour + 1);
			stored.ShouldHaveSingleItem();
			await events.WaitFor(stored[0]);
		}

		(await pods.Stored(0, 24)).Sum(events.Count).ShouldBe(5);
		events.Total.ShouldBe(5);
	}

	[Fact]
	public async Task SimultaneousBookingsOfNeighbouringPeriodsAllPass()
	{
		await using var pods = await BookingPods.Start(cluster);

		var answers = await Task.WhenAll(Enumerable.Range(0, Simultaneous).Select(i => pods.Create(i, hour: i)));

		answers.ShouldAllBe(answer => answer.Status == HttpStatusCode.Created);
		(await pods.Stored(0, Simultaneous)).Count.ShouldBe(Simultaneous);
	}

	[Fact]
	public async Task SimultaneousMovesToOnePeriodLeaveOne()
	{
		await using var pods = await BookingPods.Start(cluster);
		await using var events = await pods.Listen();
		var ids = new List<Guid>();
		for (var i = 0; i < Simultaneous; i++) ids.Add((await pods.Create(i, hour: i)).Id);

		var answers = await Task.WhenAll(ids.Select((id, i) => pods.Move(i, id, hour: 20)));

		ShouldHaveOneWinner(answers);
		var winner = answers.Single(answer => answer.Status == HttpStatusCode.OK).Id;
		(await pods.Stored(20, 21)).ShouldBe([winner]);
		// The others did not move.
		(await pods.Stored(0, Simultaneous)).ShouldBe(ids.Where(id => id != winner), ignoreOrder: true);
		await events.WaitFor((await pods.Create(0, hour: 22)).Id);
		events.Count(winner).ShouldBe(2);
		events.Total.ShouldBe(Simultaneous + 2);
	}

	[Fact]
	public async Task BookingAgainstAMoveLeavesOne()
	{
		await using var pods = await BookingPods.Start(cluster);

		for (var round = 0; round < 5; round++)
		{
			var hour = round * 4;
			var movedId = (await pods.Create(0, hour)).Id;

			var answers = await Task.WhenAll(Enumerable.Range(0, Simultaneous)
				.Select(i => i == 0 ? pods.Move(0, movedId, hour + 2) : pods.Create(i, hour + 2)));

			ShouldHaveOneWinner(answers);
			(await pods.Stored(hour + 2, hour + 3)).ShouldHaveSingleItem();
		}
	}

	[Fact]
	public async Task MovesAndBookingsOfNeighbouringPeriodsAllPass()
	{
		await using var pods = await BookingPods.Start(cluster);
		var moved = new List<Guid>();
		for (var i = 0; i < Simultaneous / 2; i++) moved.Add((await pods.Create(i, hour: i)).Id);

		var answers = await Task.WhenAll(Enumerable.Range(0, Simultaneous)
			.Select(i => i < moved.Count ? pods.Move(i, moved[i], hour: 10 + i) : pods.Create(i, hour: 10 + i)));

		answers.ShouldAllBe(answer => answer.Status == HttpStatusCode.Created || answer.Status == HttpStatusCode.OK);
		(await pods.Stored(10, 10 + Simultaneous)).Count.ShouldBe(Simultaneous);
	}

	private static void ShouldHaveOneWinner(BookingAnswer[] answers)
	{
		answers.Count(answer => answer.Status is HttpStatusCode.Created or HttpStatusCode.OK).ShouldBe(1);
		var refused = answers.Where(answer => answer.Status is not (HttpStatusCode.Created or HttpStatusCode.OK)).ToList();
		refused.ShouldAllBe(answer => answer.Status == HttpStatusCode.Conflict);
		refused.ShouldAllBe(answer => answer.Body.Contains("La place est déjà réservée"));
	}
}
