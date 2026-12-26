using System.Reflection;
using ClosVerdeApp.Api.Abstractions.Common.Extensions;
using ClosVerdeApp.Api.Abstractions.Interfaces.Repositories;
using ClosVerdeApp.Api.Abstractions.Interfaces.Services;
using ClosVerdeApp.Api.Abstractions.Models.Configuration;
using ClosVerdeApp.Api.Abstractions.Models.Entities;
using ClosVerdeApp.Api.Abstractions.Models.Entities.Enums;
using ClosVerdeApp.Api.Adapters.Mongo.Injections;
using ClosVerdeApp.Api.Core.Background;
using ClosVerdeApp.Api.Core.Injections;
using ClosVerdeApp.Api.Tests.Integration;
using ClosVerdeApp.Api.Web.Technical.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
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
			var reservation = await reservations.Create(user, now.AddMinutes(-i - 1), now.AddMinutes(-i), null, ReservationStatus.Pending, now.AddHours(-1));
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

	[Fact]
	public async Task ReservationChangedAfterTheScanReadItIsNotCancelled()
	{
		await using var pod = Pod(mongo.NewDatabase());
		var reservations = pod.GetRequiredService<IReservationRepository>();
		var now = DateTime.UtcNow;
		var moved = await CreateExpired(1);
		var cleared = await CreateExpired(2);
		var expired = await CreateExpired(3);

		await reservations.Update(moved, now.AddDays(1), now.AddDays(2), null, now.AddHours(1));
		await reservations.ClearObjection(cleared);

		(await reservations.TryAutoCancel(moved, now)).ShouldBeFalse();
		(await reservations.TryAutoCancel(cleared, now)).ShouldBeFalse();
		(await reservations.TryAutoCancel(expired, now)).ShouldBeTrue();

		async Task<Guid> CreateExpired(int hoursAgo)
		{
			var user = new ReservationUserRef { Id = Guid.NewGuid(), DisplayName = "Alice" };
			var id = (await reservations.Create(user, now.AddHours(-hoursAgo), now.AddHours(1 - hoursAgo), null, ReservationStatus.Pending, now.AddHours(-1))).Id.AsGuid();
			(await reservations.TrySetObjection(id, new ReservationObjectionEntity { User = user })).ShouldBeTrue();
			return id;
		}
	}

	[Fact]
	public async Task ScannerGoesOnAfterAPassThatNeverEnds()
	{
		await using var pod = Pod(mongo.NewDatabase());
		var reservations = pod.GetRequiredService<IReservationRepository>();
		var now = DateTime.UtcNow;
		var due = await reservations.Create(
			new ReservationUserRef { Id = Guid.NewGuid(), DisplayName = "Alice" }, now.AddDays(1), now.AddDays(2), null, ReservationStatus.Pending, now.AddMinutes(-1));
		var scanner = new ReservationValidationScanner(
			FirstScanHangs.Wrap(reservations),
			pod.GetRequiredService<IReservationRealtimePublisher>(),
			pod.GetRequiredService<IMessageService>(),
			new ScanEveryFiveSeconds(),
			NullLogger<ReservationValidationScanner>.Instance) { PassTimeout = TimeSpan.FromSeconds(1) };

		await scanner.StartAsync(Ct);
		await Eventually.True(
			async () => (await reservations.GetById(due.Id.AsGuid()))!.Validation.Status == ReservationStatus.Validated,
			TimeSpan.FromSeconds(15), "reservation validated by the second pass");
		await scanner.StopAsync(Ct);
	}

	/// <summary>The first read never answers, as when the node of the MongoDB primary disappears.</summary>
	private class FirstScanHangs : DispatchProxy
	{
		private IReservationRepository _inner = null!;
		private int _scans;

		public static IReservationRepository Wrap(IReservationRepository inner)
		{
			var proxy = Create<IReservationRepository, FirstScanHangs>();
			((FirstScanHangs)(object)proxy)._inner = inner;
			return proxy;
		}

		protected override object? Invoke(MethodInfo? method, object?[]? args) =>
			method!.Name == nameof(IReservationRepository.GetPendingDue) && Interlocked.Increment(ref _scans) == 1
				? new TaskCompletionSource<List<ReservationEntity>>().Task
				: method.Invoke(_inner, args);
	}

	private sealed class ScanEveryFiveSeconds : IOptionsMonitor<ReservationOptions>
	{
		public ReservationOptions CurrentValue { get; } = new() { ScannerInterval = TimeSpan.FromSeconds(5) };
		public ReservationOptions Get(string? name) => CurrentValue;
		public IDisposable? OnChange(Action<ReservationOptions, string?> listener) => null;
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
