import * as signalR from "@microsoft/signalr";
import { baseURL } from "@apis/rest/api/clients/api.client";
import { getAccessToken } from "@/core/auth/token";

/** The server pings every 10 s: after two missed pings, its node is considered lost. */
const SERVER_TIMEOUT_MS = 20_000;

/** Between 1 and 5 s, so that the clients of a lost instance do not all come back at once. */
const retryDelay = () => 1_000 + Math.random() * 4_000;

/**
 * Opens a SignalR hub and keeps it open until the returned function is called.
 *
 * - Several API instances run behind the ingress without session affinity. A negotiated connection id
 *   only exists on the instance that issued it, hence a single WebSocket request, without negotiation.
 * - `withAutomaticReconnect` is not used: it does not cover the first start, gives up after 42 s, and
 *   stops for good when the server closes the connection itself, as it does while Redis is unreachable.
 *
 * @param onResync called once events flow again after a failure or a loss: some may have been missed, reload the data.
 *   Waits for the `Ready` message of the hub, since the server accepts connections that it then closes while Redis is down.
 */
export function openHub(path: string, subscribe: (connection: signalR.HubConnection) => void, onResync: () => void): () => void {
	const connection = new signalR.HubConnectionBuilder()
		.withUrl(`${baseURL.replace(/\/$/, "")}/hubs/${path}`, {
			accessTokenFactory: () => getAccessToken() ?? "",
			skipNegotiation: true,
			transport: signalR.HttpTransportType.WebSockets,
		})
		.withServerTimeout(SERVER_TIMEOUT_MS)
		.configureLogging(signalR.LogLevel.Information)
		.build();

	let closed = false;
	let mayHaveMissedEvents = false;
	let retry: ReturnType<typeof setTimeout> | undefined;

	const connect = async () => {
		try {
			await connection.start();
		} catch {
			connectLater();
		}
	};

	const connectLater = () => {
		if (closed) return;
		mayHaveMissedEvents = true;
		retry = setTimeout(() => void connect(), retryDelay());
	};

	subscribe(connection);
	connection.on("Ready", () => {
		if (closed || !mayHaveMissedEvents) return;
		mayHaveMissedEvents = false;
		onResync();
	});
	connection.onclose(connectLater);
	void connect();

	return () => {
		closed = true;
		clearTimeout(retry);
		void connection.stop();
	};
}
