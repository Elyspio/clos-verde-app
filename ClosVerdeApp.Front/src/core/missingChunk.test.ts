import { afterEach, expect, it, vi } from "vite-plus/test";
import { reloadOnMissingChunk } from "./missingChunk";

afterEach(() => {
	vi.useRealTimers();
	vi.unstubAllGlobals();
});

it("reloads the page once a chunk of another version is missing", () => {
	vi.useFakeTimers();
	const reload = vi.fn<() => void>();
	const page = Object.assign(new EventTarget(), { location: { reload } });
	vi.stubGlobal("window", page);
	reloadOnMissingChunk();

	vi.advanceTimersByTime(60_000);
	expect(reload).not.toHaveBeenCalled();

	page.dispatchEvent(new Event("vite:preloadError"));
	vi.advanceTimersByTime(5_000);
	expect(reload).toHaveBeenCalledTimes(1);
});
