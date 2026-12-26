/** Long enough for a rolling deployment to move on, short enough to feel automatic. */
const RELOAD_DELAY_MS = 3_000;

/**
 * Reloads the page when a lazy chunk cannot be loaded. While two versions run side by side, or in a tab
 * opened before a deployment, the page asks for a chunk that the instance answering does not have.
 */
export function reloadOnMissingChunk() {
	window.addEventListener("vite:preloadError", () => {
		setTimeout(() => window.location.reload(), RELOAD_DELAY_MS);
	});
}
