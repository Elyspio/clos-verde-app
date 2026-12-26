import { useQueryClient } from "@tanstack/react-query";
import { useEffect } from "react";
import { openMessagesHub } from "@/core/apis/websocket/messages";
import { openReservationsHub } from "@/core/apis/websocket/reservations";
import { useCurrentUserId } from "@data/client/useCurrentUserId";
import { messagesKeys } from "@data/messages/messages.keys";
import { messagesRealtime } from "@data/messages/messages.realtime";
import { notificationsSideEffects } from "@data/notifications/notifications.sideEffects";
import { reservationsKeys } from "@data/reservations/reservations.keys";
import { reservationsRealtime } from "@data/reservations/reservations.realtime";
import { topicsKeys } from "@data/topics/topics.keys";
import { topicsRealtime } from "@data/topics/topics.realtime";

/**
 * Wires the SignalR hubs to the TanStack Query cache. Call once from an auth-protected layout.
 *
 * Order matters inside onMessageChanged.Created:
 * 1. messagesRealtime.onMessageChanged — the message lands in its topic's paginated cache.
 * 2. messagesRealtime.onUnreadFromCreated — bumps the topic list's unread count (reads focusedTopicId).
 * 3. notificationsSideEffects.maybeNotify — desktop notification (reads focusedTopicId + topics list cache).
 */
export function useRealtimeBridge(enabled: boolean) {
	const qc = useQueryClient();
	const currentUserId = useCurrentUserId();

	useEffect(() => {
		if (!enabled) return;

		const closeMessages = openMessagesHub({
			onTopicChanged: (event) => topicsRealtime.onTopicChanged(qc, event),
			onMessageChanged: (event) => {
				messagesRealtime.onMessageChanged(qc, event);
				if (event.action === "Created" && event.message) {
					messagesRealtime.onUnreadFromCreated(qc, event.message, currentUserId);
					notificationsSideEffects.maybeNotify(qc, event.message, currentUserId);
				}
			},
			onReadReceiptUpdated: (topicId, lastReadAt) => topicsRealtime.onReadReceiptUpdated(qc, { topicId, lastReadAt }),
			onResync: () => {
				void qc.invalidateQueries({ queryKey: topicsKeys.all });
				void qc.invalidateQueries({ queryKey: messagesKeys.all });
			},
		});

		const closeReservations = openReservationsHub({
			onReservationChanged: (event) => {
				reservationsRealtime.onReservationChanged(qc, event);
				if (event.action === "Created") notificationsSideEffects.maybeNotifyReservation(event.reservation, currentUserId);
			},
			onResync: () => void qc.invalidateQueries({ queryKey: reservationsKeys.all }),
		});

		return () => {
			closeMessages();
			closeReservations();
		};
	}, [enabled, qc, currentUserId]);
}
