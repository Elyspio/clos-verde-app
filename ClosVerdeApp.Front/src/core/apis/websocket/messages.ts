import type { MessageChangedEvent, TopicChangedEvent } from "@apis/rest/api/generated";
import { openHub } from "./hub";

export type MessagesHubHandlers = {
	onTopicChanged: (event: TopicChangedEvent) => void;
	onMessageChanged: (event: MessageChangedEvent) => void;
	onReadReceiptUpdated: (topicId: string, lastReadAt: string) => void;
	onResync: () => void;
};

/** Open the messaging hub. Returns the function that closes it (e.g. on logout or unmount). */
export function openMessagesHub(handlers: MessagesHubHandlers) {
	return openHub(
		"messages",
		(hub) => {
			hub.on("TopicChanged", handlers.onTopicChanged);
			hub.on("MessageChanged", handlers.onMessageChanged);
			hub.on("ReadReceiptUpdated", handlers.onReadReceiptUpdated);
		},
		handlers.onResync
	);
}
