using System.Diagnostics;
using System.Net;
using Elyspio.Utils.Telemetry;
using ClosVerdeApp.Api.Abstractions.Common.Extensions;
using ClosVerdeApp.Api.Abstractions.Common.Helpers;
using ClosVerdeApp.Api.Abstractions.Exceptions;
using ClosVerdeApp.Api.Abstractions.Interfaces.Repositories;
using ClosVerdeApp.Api.Abstractions.Models.Entities;
using ClosVerdeApp.Api.Abstractions.Models.Entities.Enums;
using ClosVerdeApp.Api.Adapters.Mongo.Repositories.Base;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Servers;
using MongoDB.Driver.Linq;

namespace ClosVerdeApp.Api.Adapters.Mongo.Repositories;

internal class ReservationRepository : BaseRepository<ReservationEntity>, IReservationRepository
{
	private static readonly TransactionOptions CalendarTransaction = new(ReadConcern.Snapshot, ReadPreference.Primary, WriteConcern.WMajority);

	/// <summary>No attempt starts later than this: the public proxy gives up after 30 s, and the user would not know that the booking was stored.</summary>
	private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(20);

	/// <summary>The only document of its collection: every write that takes a period modifies it.</summary>
	private static readonly BsonDocument CalendarLockId = new("_id", "calendar");

	public ReservationRepository(IConfiguration configuration, ILogger<BaseRepository<ReservationEntity>> logger) : base(configuration, logger)
	{
		CreateIndexIfMissing(["startDate", "endDate"]);
		CreateIndexIfMissing(["user.id"]);
		CreateIndexIfMissing(["validation.status"]);
		CreateIndexIfMissing(["validation.status", "validation.deadline"]);

		// Created here: the first bookings would otherwise compete to create the collection.
		CalendarLock.UpdateOne(CalendarLockId, Builders<BsonDocument>.Update.SetOnInsert("version", 0L), new UpdateOptions { IsUpsert = true });
		if (IsStandalone)
			logger.LogWarning("MongoDB is not a replica set: two simultaneous bookings of one period can both be accepted. Use this for local development only");
	}

	public async Task<List<ReservationEntity>> GetInRange(DateTime from, DateTime to)
	{
		using var trace = Logger.Trace($"{Log.F(from)} {Log.F(to)}");

		return await EntityCollection.AsQueryable()
			.Where(r => r.EndDate > from && r.StartDate < to && r.Validation.Status != ReservationStatus.Cancelled)
			.ToListAsync();
	}

	public async Task<List<ReservationEntity>> GetAll()
	{
		using var trace = Logger.Trace();
		return await EntityCollection.AsQueryable()
			.Where(r => r.Validation.Status != ReservationStatus.Cancelled)
			.ToListAsync();
	}

	public async Task<ReservationEntity?> GetById(Guid id)
	{
		using var trace = Logger.Trace($"{Log.F(id)}");

		var oid = id.AsObjectId();
		return await EntityCollection.AsQueryable().FirstOrDefaultAsync(r => r.Id == oid);
	}

	public async Task<ReservationEntity> Create(
		ReservationUserRef user,
		DateTime start,
		DateTime end,
		string? note,
		ReservationStatus status,
		DateTime validationDeadline)
	{
		using var trace = Logger.Trace($"{Log.F(user.Id)} {Log.F(start)} {Log.F(end)}");

		var nowUtc = DateTime.UtcNow;
		var entity = new ReservationEntity
		{
			User = user,
			StartDate = start,
			EndDate = end,
			Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
			Validation = new ReservationValidation
			{
				Status = status,
				Deadline = validationDeadline,
				ValidatedAt = status == ReservationStatus.Validated ? nowUtc : null,
			},
			Objection = null,
		};

		return await WriteIfPeriodIsFree(start, end, null, async session =>
		{
			await EntityCollection.InsertOneAsync(session, entity);
			return entity;
		});
	}

	public async Task<ReservationEntity> Update(Guid id, DateTime start, DateTime end, string? note, DateTime newDeadline)
	{
		using var trace = Logger.Trace($"{Log.F(id)} {Log.F(start)} {Log.F(end)}");

		var oid = id.AsObjectId();
		var update = Builders<ReservationEntity>.Update
			.Set(r => r.StartDate, start)
			.Set(r => r.EndDate, end)
			.Set(r => r.Note, string.IsNullOrWhiteSpace(note) ? null : note.Trim())
			.Set(r => r.Validation.Deadline, newDeadline);

		var updated = await WriteIfPeriodIsFree(start, end, oid, session => EntityCollection.FindOneAndUpdateAsync<ReservationEntity>(
			session, r => r.Id == oid, update, new FindOneAndUpdateOptions<ReservationEntity> { ReturnDocument = ReturnDocument.After }));
		return updated ?? throw new HttpException.NotFound<ReservationEntity>(id);
	}

	public async Task Delete(Guid id)
	{
		using var trace = Logger.Trace($"{Log.F(id)}");

		var oid = id.AsObjectId();
		await EntityCollection.DeleteOneAsync(r => r.Id == oid);
	}

	public async Task<List<ReservationEntity>> GetPendingDue(DateTime nowUtc)
	{
		using var trace = Logger.Trace($"{Log.F(nowUtc)}");
		return await EntityCollection.AsQueryable()
			.Where(r => r.Validation.Status == ReservationStatus.Pending
						&& r.Objection == null
						&& r.Validation.Deadline <= nowUtc)
			.ToListAsync();
	}

	public async Task<List<ReservationEntity>> GetPendingExpired(DateTime nowUtc)
	{
		using var trace = Logger.Trace($"{Log.F(nowUtc)}");
		return await EntityCollection.AsQueryable()
			.Where(r => r.Validation.Status == ReservationStatus.Pending
						&& r.Objection != null
						&& r.StartDate <= nowUtc)
			.ToListAsync();
	}

	public async Task<bool> TryAutoValidate(Guid id, DateTime atUtc)
	{
		var oid = id.AsObjectId();
		var filter = Builders<ReservationEntity>.Filter.And(
			Builders<ReservationEntity>.Filter.Eq(r => r.Id, oid),
			Builders<ReservationEntity>.Filter.Eq(r => r.Validation.Status, ReservationStatus.Pending),
			Builders<ReservationEntity>.Filter.Eq(r => r.Objection, null),
			Builders<ReservationEntity>.Filter.Lte(r => r.Validation.Deadline, atUtc));

		var update = Builders<ReservationEntity>.Update
			.Set(r => r.Validation.Status, ReservationStatus.Validated)
			.Set(r => r.Validation.ValidatedAt, atUtc);

		var res = await EntityCollection.UpdateOneAsync(filter, update);
		return res.ModifiedCount == 1;
	}

	public async Task<bool> TryForceValidate(Guid id, DateTime atUtc)
	{
		var oid = id.AsObjectId();
		var filter = Builders<ReservationEntity>.Filter.And(
			Builders<ReservationEntity>.Filter.Eq(r => r.Id, oid),
			Builders<ReservationEntity>.Filter.Eq(r => r.Validation.Status, ReservationStatus.Pending));

		var update = Builders<ReservationEntity>.Update
			.Set(r => r.Validation.Status, ReservationStatus.Validated)
			.Set(r => r.Validation.ValidatedAt, atUtc);

		var res = await EntityCollection.UpdateOneAsync(filter, update);
		return res.ModifiedCount == 1;
	}

	public async Task<bool> TryAutoCancel(Guid id, DateTime atUtc)
	{
		var oid = id.AsObjectId();
		var filter = Builders<ReservationEntity>.Filter.And(
			Builders<ReservationEntity>.Filter.Eq(r => r.Id, oid),
			Builders<ReservationEntity>.Filter.Eq(r => r.Validation.Status, ReservationStatus.Pending),
			// Same conditions as GetPendingExpired: the reservation may have been moved since it was read.
			Builders<ReservationEntity>.Filter.Ne(r => r.Objection, null),
			Builders<ReservationEntity>.Filter.Lte(r => r.StartDate, atUtc));

		var update = Builders<ReservationEntity>.Update
			.Set(r => r.Validation.Status, ReservationStatus.Cancelled)
			.Set(r => r.Validation.CancelledAt, atUtc);

		var res = await EntityCollection.UpdateOneAsync(filter, update);
		return res.ModifiedCount == 1;
	}

	public async Task<bool> TrySetObjection(Guid id, ReservationObjectionEntity objection)
	{
		var oid = id.AsObjectId();
		var filter = Builders<ReservationEntity>.Filter.And(
			Builders<ReservationEntity>.Filter.Eq(r => r.Id, oid),
			Builders<ReservationEntity>.Filter.Eq(r => r.Validation.Status, ReservationStatus.Pending),
			Builders<ReservationEntity>.Filter.Eq(r => r.Objection, null));

		var update = Builders<ReservationEntity>.Update.Set(r => r.Objection, objection);

		var res = await EntityCollection.UpdateOneAsync(filter, update);
		return res.ModifiedCount == 1;
	}

	public async Task ClearObjection(Guid id)
	{
		var oid = id.AsObjectId();
		var update = Builders<ReservationEntity>.Update.Set(r => r.Objection, null);
		await EntityCollection.UpdateOneAsync(r => r.Id == oid, update);
	}

	public async Task<bool> TrySetTopicId(Guid id, Guid topicId)
	{
		var oid = id.AsObjectId();
		var filter = Builders<ReservationEntity>.Filter.And(
			Builders<ReservationEntity>.Filter.Eq(r => r.Id, oid),
			Builders<ReservationEntity>.Filter.Eq(r => r.TopicId, (Guid?)null));

		var update = Builders<ReservationEntity>.Update.Set(r => r.TopicId, topicId);
		var res = await EntityCollection.UpdateOneAsync(filter, update);
		return res.ModifiedCount == 1;
	}

	private IMongoCollection<BsonDocument> CalendarLock => EntityCollection.Database.GetCollection<BsonDocument>("CalendarLock");

	/// <summary>
	/// Not the type of the cluster, which is also Standalone for a member of a replica set reached with <c>directConnection=true</c>.
	/// </summary>
	private bool IsStandalone => EntityCollection.Database.Client.Cluster.Description.Servers.Any(server => server.Type == ServerType.Standalone);

	/// <summary>
	/// Checks the period and writes in one transaction. Two transactions that overlap in time conflict on the calendar
	/// lock, whatever the instance: the driver runs the second one again, and it then sees the reservation of the first.
	/// <paramref name="write"/> can therefore run several times, and must do nothing but write to MongoDB.
	/// </summary>
	/// <exception cref="PeriodTakenException">Nothing was written.</exception>
	/// <exception cref="HttpException">503: the calendar stayed locked or MongoDB had no primary, and nothing was written.</exception>
	private async Task<T> WriteIfPeriodIsFree<T>(DateTime start, DateTime end, ObjectId? excludedId, Func<IClientSessionHandle, Task<T>> write)
	{
		var waited = Stopwatch.StartNew();
		using var session = await EntityCollection.Database.Client.StartSessionAsync();
		return IsStandalone
			? await CheckThenWrite()
			: await session.WithTransactionAsync((_, _) => Attempt(), CalendarTransaction);

		async Task<T> Attempt()
		{
			// An attempt only starts again when the previous one stored nothing.
			if (waited.Elapsed > MaxWait)
				throw new HttpException(HttpStatusCode.ServiceUnavailable, "Le calendrier est momentanément indisponible : rien n'a été enregistré, réessayez dans une minute.");

			try
			{
				return await CheckThenWrite();
			}
			catch (MongoException e) when (e is MongoConnectionPoolPausedException or MongoConnectionException)
			{
				// The primary is lost, and the commit has not started. The driver does not repeat the transaction by itself in every case.
				e.AddErrorLabel("TransientTransactionError");
				throw;
			}
		}

		async Task<T> CheckThenWrite()
		{
			await CalendarLock.UpdateOneAsync(session, CalendarLockId, Builders<BsonDocument>.Update.Inc("version", 1L), new UpdateOptions { IsUpsert = true });

			var conflict = await EntityCollection.AsQueryable(session)
				.Where(r => r.StartDate < end
							&& r.EndDate > start
							&& r.Validation.Status != ReservationStatus.Cancelled
							&& (excludedId == null || r.Id != excludedId))
				.FirstOrDefaultAsync();
			if (conflict is not null) throw new PeriodTakenException(conflict);

			return await write(session);
		}
	}
}
