using System.Net.Http.Json;
using System.Text.Json;
using ClosVerdeApp.Api.Abstractions.Common.Extensions;
using ClosVerdeApp.Api.Abstractions.Models.Entities;
using ClosVerdeApp.Api.Abstractions.Models.Entities.Enums;
using ClosVerdeApp.Api.Adapters.Mongo.Repositories;
using ClosVerdeApp.Api.Adapters.Mongo.Repositories.Base;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace ClosVerdeApp.Api.Tests.MultiInstance;

/// <summary>Two API processes behind no session affinity, sharing MongoDB and the Redis backplane.</summary>
public sealed class RealtimeAcrossInstancesTests(ClusterFixture cluster) : IClassFixture<ClusterFixture>
{
	private readonly Guid _userId = Guid.NewGuid();

	private static CancellationToken Ct => TestContext.Current.CancellationToken;

	private string Token => cluster.Keycloak.CreateToken(_userId, "Alice", "admin");

	[Fact]
	public async Task EventsOfOneInstanceReachTheClientsOfTheOther()
	{
		var (first, second) = await cluster.LaunchTwo(cluster.NewDatabase());
		await using var _ = first;
		await using var __ = second;
		using var api = first.CreateClient(Token);

		await using var topics = await second.Listen("messages", "TopicChanged", Token);
		await using var messages = await second.Listen("messages", "MessageChanged", Token);
		await using var receipts = await second.Listen("messages", "ReadReceiptUpdated", Token);
		await using var reservations = await second.Listen("reservations", "ReservationChanged", Token);
		await using var feedback = await second.Listen("feedback", "FeedbackChanged", Token);

		var topicId = await Post(api, "/api/topics", new { name = "Salon" });
		var messageId = await Post(api, $"/api/topics/{topicId}/messages", new { contentHtml = "<p>Bonjour</p>" });
		(await api.PostAsJsonAsync($"/api/topics/{topicId}/read", new { }, Ct)).EnsureSuccessStatusCode();
		var start = DateTime.UtcNow.AddDays(2);
		var reservationId = await Post(api, "/api/reservations", new { startDate = start, endDate = start.AddHours(2) });
		var feedbackId = await Post(api, "/api/feedback", new { category = "Bug", title = "Titre", body = "Corps" });

		await Task.WhenAll(
			topics.WaitFor(topicId),
			messages.WaitFor(messageId),
			receipts.WaitFor(topicId),
			reservations.WaitFor(reservationId),
			feedback.WaitFor(feedbackId));

		messages.Count(messageId).ShouldBe(1);
		reservations.Count(reservationId).ShouldBe(1);
	}

	[Fact]
	public async Task SurvivorTakesOverAfterAPowerCut()
	{
		var mongo = cluster.NewDatabase();
		var (first, second) = await cluster.LaunchTwo(mongo);
		await using var _ = first;
		await using var __ = second;

		await first.Kill();

		await using var reservations = await second.Listen("reservations", "ReservationChanged", Token);
		var repository = new ReservationRepository(ClusterFixture.ConfigurationFor(mongo), NullLogger<BaseRepository<ReservationEntity>>.Instance);
		var now = DateTime.UtcNow;
		var due = await repository.Create(
			new ReservationUserRef { Id = _userId, DisplayName = "Alice" }, now.AddDays(1), now.AddDays(2), null, ReservationStatus.Pending, now.AddMinutes(-1));

		await reservations.WaitFor(due.Id.AsGuid(), TimeSpan.FromSeconds(15));
		(await repository.GetById(due.Id.AsGuid()))!.Validation.Status.ShouldBe(ReservationStatus.Validated);
	}

	internal static async Task<Guid> Post(HttpClient api, string path, object body)
	{
		using var response = await api.PostAsJsonAsync(path, body, Ct);
		response.IsSuccessStatusCode.ShouldBeTrue($"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
		return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
	}
}
