using ClosVerdeApp.Api.Abstractions.Common.Extensions;
using ClosVerdeApp.Api.Abstractions.Interfaces.Repositories;
using ClosVerdeApp.Api.Abstractions.Interfaces.Services;
using ClosVerdeApp.Api.Abstractions.Models.Entities;
using ClosVerdeApp.Api.Abstractions.Models.Entities.Enums;
using ClosVerdeApp.Api.Adapters.Mongo.Injections;
using ClosVerdeApp.Api.Core.Background;
using ClosVerdeApp.Api.Core.Injections;
using ClosVerdeApp.Api.Tests.Integration;
using ClosVerdeApp.Api.Web.Technical.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Xunit;

namespace ClosVerdeApp.Api.Tests.MultiInstance;

/// <summary>
/// Startup and background work of two instances against the same MongoDB. Each service provider
/// stands for one pod: it holds its own singletons and its own MongoDB clients.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class BackgroundWorkAcrossInstancesTests(MongoFixture mongo)
{
	private static CancellationToken Ct => TestContext.Current.CancellationToken;

	[Fact]
	public async Task SimultaneousStartsSeedASingleGlobalTopic()
	{
		var configuration = mongo.NewDatabase();
		await using var first = Pod(configuration);
		await using var second = Pod(configuration);
		// Resolved first: creating the indexes would otherwise shift the two seeds apart.
		var services = Enumerable.Range(0, 20).Select(i => (i % 2 == 0 ? first : second).GetRequiredService<ITopicService>()).ToList();

		await Task.WhenAll(services.Select(service => Task.Run(service.EnsureGlobalSeeded, Ct)));

		(await first.GetRequiredService<ITopicRepository>().GetAll()).Count(t => t.Kind == TopicKind.Global).ShouldBe(1);
	}

	[Fact]
	public async Task ConcurrentScannersCancelAndAnnounceEachReservationOnce()
	{
		const int count = 40;
		var configuration = mongo.NewDatabase();
		await using var first = Pod(configuration);
		await using var second = Pod(configuration);
		var reservations = first.GetRequiredService<IReservationRepository>();
		var topics = first.GetRequiredService<ITopicRepository>();
		var topicIds = new List<Guid>();
		var now = DateTime.UtcNow;
		for (var i = 0; i < count; i++)
		{
			var user = new ReservationUserRef { Id = Guid.NewGuid(), DisplayName = $"User {i}" };
			var reservation = await reservations.Create(user, now.AddHours(-1), now.AddHours(1), null, ReservationStatus.Pending, now.AddHours(-1));
			await reservations.TrySetObjection(reservation.Id.AsGuid(), new ReservationObjectionEntity { User = user });
			var topic = await topics.Create(TopicKind.Reservation, $"Salon {i}", null, null, reservation.Id.AsGuid());
			await reservations.TrySetTopicId(reservation.Id.AsGuid(), topic.Id.AsGuid());
			topicIds.Add(topic.Id.AsGuid());
		}

		var scanners = new[] { first, second }.Select(pod => ActivatorUtilities.CreateInstance<ReservationValidationScanner>(pod)).ToList();
		await Task.WhenAll(scanners.Select(scanner => Task.Run(() => scanner.StartAsync(Ct), Ct)));
		await Eventually.True(async () => (await reservations.GetPendingExpired(now)).Count == 0, TimeSpan.FromSeconds(20), "every reservation cancelled");
		// Waits for the pass in progress, as a SIGTERM does.
		await Task.WhenAll(scanners.Select(scanner => scanner.StopAsync(Ct)));

		var messages = first.GetRequiredService<IMessageRepository>();
		foreach (var topicId in topicIds)
			(await messages.GetByTopic(topicId, null, 10)).Count.ShouldBe(1);
	}

	private static ServiceProvider Pod(Microsoft.Extensions.Configuration.IConfiguration configuration)
	{
		var services = new ServiceCollection();
		services.AddSingleton(configuration);
		services.AddLogging();
		services.AddMemoryCache();
		services.AddSingleton<IHostApplicationLifetime, StubLifetime>();
		services.AddSingleton<ClosVerdeApp.Api.Abstractions.Interfaces.Adapters.IKeycloakAdminClient, StubKeycloakAdminClient>();
		new CoreModule().Load(services, configuration);
		new MongoAdapterModule().Load(services, configuration);
		services.AddAppSignalR(configuration);
		return services.BuildServiceProvider();
	}

	private sealed class StubLifetime : IHostApplicationLifetime
	{
		public CancellationToken ApplicationStarted => CancellationToken.None;
		public CancellationToken ApplicationStopping => CancellationToken.None;
		public CancellationToken ApplicationStopped => CancellationToken.None;
		public void StopApplication() { }
	}

	private sealed class StubKeycloakAdminClient : ClosVerdeApp.Api.Abstractions.Interfaces.Adapters.IKeycloakAdminClient
	{
		public Task<List<ClosVerdeApp.Api.Abstractions.Models.Transports.DirectoryUser>> ListUsersAsync(CancellationToken cancellationToken = default) =>
			Task.FromResult(new List<ClosVerdeApp.Api.Abstractions.Models.Transports.DirectoryUser>());
	}
}
