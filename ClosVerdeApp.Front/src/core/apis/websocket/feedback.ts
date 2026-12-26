import type { FeedbackChangedEvent } from "@apis/rest/api/generated";
import { openHub } from "./hub";

export type FeedbackHubHandlers = {
	onFeedbackChanged: (event: FeedbackChangedEvent) => void;
	onResync: () => void;
};

/** Open the admin-only feedback hub. Returns the function that closes it (e.g. on logout, role change, or unmount). */
export function openFeedbackHub(handlers: FeedbackHubHandlers) {
	return openHub("feedback", (hub) => hub.on("FeedbackChanged", handlers.onFeedbackChanged), handlers.onResync);
}
