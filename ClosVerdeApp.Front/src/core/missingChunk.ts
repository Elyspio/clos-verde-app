/** Long enough for a rolling deployment to move on, short enough to feel automatic. */
const RELOAD_DELAY_MS = 3_000;
const MAX_RELOADS = 2;
/** Without a missing chunk for this long, the page counts as loaded. */
const LOADED_AFTER_MS = 30_000;
const STORAGE_KEY = "clos-verde-app.missing-chunk-reloads";

/**
 * Reloads the page when a lazy chunk cannot be loaded. While two versions run side by side, or in a tab
 * opened before a deployment, the page asks for a chunk that the instance answering does not have.
 * Gives up after a few reloads: the chunk is then really missing.
 */
export function reloadOnMissingChunk() {
	const loaded = setTimeout(() => sessionStorage.removeItem(STORAGE_KEY), LOADED_AFTER_MS);

	window.addEventListener(
		"vite:preloadError",
		() => {
			clearTimeout(loaded);
			const reloads = Number(sessionStorage.getItem(STORAGE_KEY) ?? 0);
			if (reloads >= MAX_RELOADS) return;
			sessionStorage.setItem(STORAGE_KEY, String(reloads + 1));
			setTimeout(() => window.location.reload(), RELOAD_DELAY_MS);
		},
		{ once: true }
	);
}
