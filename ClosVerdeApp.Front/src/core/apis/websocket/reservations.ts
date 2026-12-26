import type { ReservationChangedEvent } from "@apis/rest/api/generated";
import { openHub } from "./hub";

export type ReservationsHubHandlers = {
	onReservationChanged: (event: ReservationChangedEvent) => void;
	onResync: () => void;
};

/** Open the reservations hub. Returns the function that closes it (e.g. on logout or unmount). */
export function openReservationsHub(handlers: ReservationsHubHandlers) {
	return openHub("reservations", (hub) => hub.on("ReservationChanged", handlers.onReservationChanged), handlers.onResync);
}
