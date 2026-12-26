using ClosVerdeApp.Api.Abstractions.Exceptions;
using ClosVerdeApp.Api.Abstractions.Models.Entities;
using ClosVerdeApp.Api.Abstractions.Models.Entities.Enums;

namespace ClosVerdeApp.Api.Abstractions.Interfaces.Repositories;

/// <summary>Persistence for reservations, including conditional updates used by the validation scanner.</summary>
public interface IReservationRepository
{
	Task<List<ReservationEntity>> GetInRange(DateTime from, DateTime to);
	Task<List<ReservationEntity>> GetAll();
	Task<ReservationEntity?> GetById(Guid id);

	/// <summary>Books the period. Of two simultaneous calls for overlapping periods, on any instance, one is refused.</summary>
	/// <exception cref="PeriodTakenException">The period overlaps a reservation that is not cancelled.</exception>
	Task<ReservationEntity> Create(
		ReservationUserRef user,
		DateTime start,
		DateTime end,
		string? note,
		ReservationStatus status,
		DateTime validationDeadline);

	/// <summary>Moves the reservation, with the same guarantee as <see cref="Create"/>.</summary>
	/// <exception cref="PeriodTakenException">The period overlaps another reservation that is not cancelled.</exception>
	Task<ReservationEntity> Update(Guid id, DateTime start, DateTime end, string? note, DateTime newDeadline);
	Task Delete(Guid id);

	Task<List<ReservationEntity>> GetPendingDue(DateTime nowUtc);
	Task<List<ReservationEntity>> GetPendingExpired(DateTime nowUtc);

	/// <summary>Conditionally validates a Pending reservation with no objections whose deadline has passed. Returns true if the update applied.</summary>
	Task<bool> TryAutoValidate(Guid id, DateTime atUtc);

	/// <summary>Force-validate (creator decision). Conditional on Status == Pending. Returns true if applied.</summary>
	Task<bool> TryForceValidate(Guid id, DateTime atUtc);

	/// <summary>Conditionally cancels a Pending reservation whose objection is still open and whose start date has passed (creator never decided). Returns true if applied.</summary>
	Task<bool> TryAutoCancel(Guid id, DateTime atUtc);

	/// <summary>Set the single embedded objection, only if status is still Pending and no objection exists.</summary>
	Task<bool> TrySetObjection(Guid id, ReservationObjectionEntity objection);

	/// <summary>Clear the embedded objection. Used when the creator edits the reservation to clear stale objections.</summary>
	Task ClearObjection(Guid id);

	/// <summary>Set TopicId only if currently null. Returns true on success.</summary>
	Task<bool> TrySetTopicId(Guid id, Guid topicId);
}
