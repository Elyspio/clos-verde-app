using ClosVerdeApp.Api.Abstractions.Models.Entities;

namespace ClosVerdeApp.Api.Abstractions.Exceptions;

/// <summary>The requested period overlaps <paramref name="reservation"/>.</summary>
public sealed class PeriodTakenException(ReservationEntity reservation) : Exception("The period is already booked.")
{
	/// <summary>The reservation in the way.</summary>
	public ReservationEntity Reservation { get; } = reservation;
}
