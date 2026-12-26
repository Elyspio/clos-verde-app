using ClosVerdeApp.Api.Abstractions.Common.Extensions;
using ClosVerdeApp.Api.Abstractions.Exceptions;
using ClosVerdeApp.Api.Abstractions.Models.Entities;
using ClosVerdeApp.Api.Abstractions.Models.Entities.Enums;
using ClosVerdeApp.Api.Adapters.Mongo.Repositories;
using ClosVerdeApp.Api.Adapters.Mongo.Repositories.Base;
using DotNet.Testcontainers.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace ClosVerdeApp.Api.Tests.Integration;

/// <summary>What counts as a taken period. Simultaneous bookings are covered with two API processes.</summary>
[Collection(MongoCollection.Name)]
public sealed class ReservationRepositoryTests(MongoFixture mongo)
{
	private static readonly DateTime Start = new(2030, 6, 1, 10, 0, 0, DateTimeKind.Utc);

	[Fact]
	public Task PeriodRulesOnAReplicaSet() => PeriodRules(mongo.NewDatabase());

	/// <summary>Local development: no transaction there, but the same rules.</summary>
	[Fact]
	public async Task PeriodRulesOnAStandaloneServer()
	{
		await using var standalone = new ContainerBuilder("mongo:7")
			.WithPortBinding(27017, true)
			.WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Waiting for connections"))
			.Build();
		await standalone.StartAsync(TestContext.Current.CancellationToken);

		await PeriodRules(new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?>
			{
				["ConnectionStrings:MongoDB"] = $"mongodb://{standalone.Hostname}:{standalone.GetMappedPublicPort(27017)}/clos_verde_tests",
			})
			.Build());
	}

	[Fact]
	public async Task MovingADeletedReservationIsNotFound()
	{
		var repository = Repository(mongo.NewDatabase());

		await Should.ThrowAsync<HttpException.NotFound<ReservationEntity>>(
			() => repository.Update(Guid.NewGuid().AsObjectId().AsGuid(), Start, Start.AddHours(1), null, Start));
	}

	private static async Task PeriodRules(IConfiguration configuration)
	{
		var repository = Repository(configuration);
		var first = await Book(0, 2);
		var next = await Book(2, 4);

		(await Should.ThrowAsync<PeriodTakenException>(() => Book(1, 3))).Reservation.Id.ShouldBeOneOf(first.Id, next.Id);
		(await Should.ThrowAsync<PeriodTakenException>(() => Move(next, 1, 4))).Reservation.Id.ShouldBe(first.Id);
		(await repository.GetById(next.Id.AsGuid()))!.StartDate.ShouldBe(Start.AddHours(2));
		(await repository.GetAll()).Count.ShouldBe(2);

		// A reservation does not conflict with its own former period.
		(await Move(next, 3, 5)).StartDate.ShouldBe(Start.AddHours(3));

		// A cancelled reservation leaves its period.
		var objection = new ReservationObjectionEntity { User = new ReservationUserRef { Id = Guid.NewGuid(), DisplayName = "Bob" } };
		(await repository.TrySetObjection(first.Id.AsGuid(), objection)).ShouldBeTrue();
		(await repository.TryAutoCancel(first.Id.AsGuid(), Start)).ShouldBeTrue();
		await Book(0, 2);

		Task<ReservationEntity> Book(int from, int to) => repository.Create(
			new ReservationUserRef { Id = Guid.NewGuid(), DisplayName = "Alice" }, Start.AddHours(from), Start.AddHours(to), null, ReservationStatus.Pending, Start);

		Task<ReservationEntity> Move(ReservationEntity reservation, int from, int to) =>
			repository.Update(reservation.Id.AsGuid(), Start.AddHours(from), Start.AddHours(to), null, Start);
	}

	private static ReservationRepository Repository(IConfiguration configuration) =>
		new(configuration, NullLogger<BaseRepository<ReservationEntity>>.Instance);
}
