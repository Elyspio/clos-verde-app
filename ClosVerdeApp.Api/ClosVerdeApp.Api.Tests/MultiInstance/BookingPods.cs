using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace ClosVerdeApp.Api.Tests.MultiInstance;

public sealed record BookingAnswer(HttpStatusCode Status, string Body)
{
	public Guid Id => JsonDocument.Parse(Body).RootElement.GetProperty("id").GetGuid();
}

/// <summary>Two API processes; client <c>i</c> is another user, on the other process than client <c>i + 1</c>.</summary>
public sealed class BookingPods(ApiInstance first, ApiInstance second, List<HttpClient> clients, string token) : IAsyncDisposable
{
	public const int Clients = 10;

	/// <summary>In the future, on an hour: the periods of a test are counted from here.</summary>
	private static readonly DateTime Origin = DateTime.UtcNow.Date.AddDays(10);

	private static CancellationToken Ct => TestContext.Current.CancellationToken;

	public static async Task<BookingPods> Start(ClusterFixture cluster, string? mongo = null)
	{
		var (first, second) = await cluster.LaunchTwo(mongo ?? cluster.NewDatabase());
		var clients = Enumerable.Range(0, Clients)
			.Select(i => (i % 2 == 0 ? first : second).CreateClient(cluster.Keycloak.CreateToken(Guid.NewGuid(), $"User {i}")))
			.ToList();
		var pods = new BookingPods(first, second, clients, cluster.Keycloak.CreateToken(Guid.NewGuid(), "Listener"));
		// Connections, keys and repositories are ready: the bookings that follow really are simultaneous.
		await Task.WhenAll(clients.Select(client => Stored(client, 0, 1)));
		return pods;
	}

	public Task<BookingAnswer> Create(int client, int hour) =>
		Read(clients[client].PostAsJsonAsync("/api/reservations", Period(hour), Ct));

	public Task<BookingAnswer> Move(int client, Guid id, int hour) =>
		Read(clients[client].PutAsJsonAsync($"/api/reservations/{id}", Period(hour), Ct));

	public Task<List<Guid>> Stored(int fromHour, int toHour) => Stored(clients[0], fromHour, toHour);

	public async Task<HubListener> Listen()
	{
		var events = await second.Listen("reservations", "ReservationChanged", token);
		await events.Ready.WaitAsync(TimeSpan.FromSeconds(10), Ct);
		return events;
	}

	public async ValueTask DisposeAsync()
	{
		clients.ForEach(client => client.Dispose());
		await first.DisposeAsync();
		await second.DisposeAsync();
	}

	private static object Period(int hour) => new { startDate = Origin.AddHours(hour), endDate = Origin.AddHours(hour + 1) };

	private static async Task<List<Guid>> Stored(HttpClient client, int fromHour, int toHour)
	{
		var reservations = await client.GetFromJsonAsync<JsonElement>(
			$"/api/reservations?from={Origin.AddHours(fromHour):O}&to={Origin.AddHours(toHour):O}", Ct);
		return reservations.EnumerateArray().Select(reservation => reservation.GetProperty("id").GetGuid()).ToList();
	}

	private static async Task<BookingAnswer> Read(Task<HttpResponseMessage> request)
	{
		using var response = await request;
		return new BookingAnswer(response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
	}
}
