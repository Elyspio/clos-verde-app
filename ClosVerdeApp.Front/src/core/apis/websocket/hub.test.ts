import * as signalR from "@microsoft/signalr";
import { afterEach, beforeEach, describe, expect, it, vi } from "vite-plus/test";
import { openHub } from "./hub";

vi.mock("@apis/rest/api/clients/api.client", () => ({ baseURL: "https://app.test/" }));
vi.mock("@/core/auth/token", () => ({ getAccessToken: () => "token" }));

/** Longest retry delay of `openHub`. */
const MAX_DELAY = 5_000;

describe("openHub", () => {
	const start = vi.fn<() => Promise<void>>();
	const stop = vi.fn<() => Promise<void>>();
	const onResync = vi.fn<() => void>();
	let lose: () => void;
	let ready: () => void;

	beforeEach(() => {
		vi.useFakeTimers();
		start.mockReset().mockResolvedValue();
		stop.mockReset().mockResolvedValue();
		onResync.mockReset();
		vi.spyOn(signalR.HubConnection.prototype, "start").mockImplementation(start);
		vi.spyOn(signalR.HubConnection.prototype, "stop").mockImplementation(stop);
		vi.spyOn(signalR.HubConnection.prototype, "onclose").mockImplementation((callback) => {
			lose = () => callback(new Error("lost"));
		});
		vi.spyOn(signalR.HubConnection.prototype, "on").mockImplementation((event: string, handler: () => void) => {
			if (event === "Ready") ready = handler;
		});
	});

	afterEach(() => {
		vi.useRealTimers();
		vi.restoreAllMocks();
	});

	it("opens one WebSocket without negotiation, so that any instance can answer", () => {
		const withUrl = vi.spyOn(signalR.HubConnectionBuilder.prototype, "withUrl");

		openHub("messages", () => {}, onResync);

		expect(withUrl).toHaveBeenCalledWith("https://app.test/hubs/messages", expect.objectContaining({ skipNegotiation: true, transport: signalR.HttpTransportType.WebSockets }));
	});

	it("does not reload the data after a normal start", async () => {
		openHub("messages", () => {}, onResync);
		await vi.advanceTimersByTimeAsync(MAX_DELAY);
		ready();

		expect(start).toHaveBeenCalledTimes(1);
		expect(onResync).not.toHaveBeenCalled();
	});

	it("keeps trying when the first start fails, then reloads the data", async () => {
		start.mockRejectedValueOnce(new Error("503")).mockRejectedValueOnce(new Error("503"));

		openHub("messages", () => {}, onResync);
		await vi.advanceTimersByTimeAsync(2 * MAX_DELAY);
		ready();

		expect(start).toHaveBeenCalledTimes(3);
		expect(onResync).toHaveBeenCalledTimes(1);
	});

	it("reconnects after a long outage and reloads the data", async () => {
		openHub("messages", () => {}, onResync);
		await vi.advanceTimersByTimeAsync(0);

		start.mockRejectedValue(new Error("no instance"));
		lose();
		await vi.advanceTimersByTimeAsync(10 * 60_000);
		expect(onResync).not.toHaveBeenCalled();

		start.mockResolvedValue();
		await vi.advanceTimersByTimeAsync(MAX_DELAY);
		ready();
		expect(onResync).toHaveBeenCalledTimes(1);
	});

	it("does not reload the data while the server accepts then closes connections, only once events flow", async () => {
		openHub("messages", () => {}, onResync);
		for (let i = 0; i < 10; i += 1) {
			await vi.advanceTimersByTimeAsync(MAX_DELAY);
			lose();
		}
		await vi.advanceTimersByTimeAsync(MAX_DELAY);
		expect(start).toHaveBeenCalledTimes(11);
		expect(onResync).not.toHaveBeenCalled();

		ready();
		expect(onResync).toHaveBeenCalledTimes(1);
	});

	it("stays closed once closed, even while a retry is pending", async () => {
		const close = openHub("messages", () => {}, onResync);
		await vi.advanceTimersByTimeAsync(0);
		lose();
		close();
		lose();
		await vi.advanceTimersByTimeAsync(10 * MAX_DELAY);

		expect(stop).toHaveBeenCalledTimes(1);
		expect(start).toHaveBeenCalledTimes(1);
		expect(onResync).not.toHaveBeenCalled();
	});
});
