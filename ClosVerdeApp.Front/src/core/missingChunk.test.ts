import { afterEach, beforeEach, expect, it, vi } from "vite-plus/test";
import { reloadOnMissingChunk } from "./missingChunk";

const reload = vi.fn<() => void>();
let page: EventTarget;

/** What a page load does: a new window, the storage of the same tab. */
function loadPage() {
	page = Object.assign(new EventTarget(), { location: { reload } });
	vi.stubGlobal("window", page);
	reloadOnMissingChunk();
}

const missChunk = () => page.dispatchEvent(new Event("vite:preloadError"));

beforeEach(() => {
	vi.useFakeTimers();
	reload.mockReset();
	const items = new Map<string, string>();
	vi.stubGlobal("sessionStorage", {
		getItem: (key: string) => items.get(key) ?? null,
		setItem: (key: string, value: string) => items.set(key, value),
		removeItem: (key: string) => items.delete(key),
	});
	loadPage();
});

afterEach(() => {
	vi.useRealTimers();
	vi.unstubAllGlobals();
});

it("reloads the page once when several chunks of another version are missing", () => {
	vi.advanceTimersByTime(60_000);
	expect(reload).not.toHaveBeenCalled();

	missChunk();
	missChunk();
	vi.advanceTimersByTime(5_000);
	expect(reload).toHaveBeenCalledTimes(1);
});

it("gives up after two reloads when the chunk stays missing", () => {
	for (let i = 0; i < 5; i += 1) {
		missChunk();
		vi.advanceTimersByTime(5_000);
		loadPage();
	}
	expect(reload).toHaveBeenCalledTimes(2);
});

it("may reload again once a page has loaded properly", () => {
	for (let i = 0; i < 2; i += 1) {
		missChunk();
		vi.advanceTimersByTime(5_000);
		loadPage();
	}
	vi.advanceTimersByTime(60_000);
	missChunk();
	vi.advanceTimersByTime(5_000);
	expect(reload).toHaveBeenCalledTimes(3);
});
