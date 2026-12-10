/**
 * Determine whether a navigation target is permitted by the shell security boundary.
 * Mirrors src/Desktop/M4/Host/M4DesktopWindow.cs:513-519:
 * only `http://127.0.0.1:<port>/...` (matching the active LinuxHost origin) and `about:blank` are allowed.
 *
 * @param {string} targetUrl
 * @param {string} allowedOrigin - e.g. "http://127.0.0.1:41234"
 * @returns {boolean}
 */
export function isAllowedNavigation(targetUrl, allowedOrigin) {
  if (typeof targetUrl !== "string" || targetUrl.length === 0) {
    return false;
  }
  if (targetUrl === "about:blank") {
    return true;
  }
  if (typeof allowedOrigin !== "string" || allowedOrigin.length === 0) {
    return false;
  }

  let parsedTarget;
  let parsedAllowed;
  try {
    parsedTarget = new URL(targetUrl);
    parsedAllowed = new URL(allowedOrigin);
  } catch {
    return false;
  }

  if (parsedAllowed.protocol !== "http:" || parsedAllowed.hostname !== "127.0.0.1" || !parsedAllowed.port) {
    return false;
  }

  return parsedTarget.origin === parsedAllowed.origin;
}

/**
 * Always deny `window.open` / new-window requests, matching M4DesktopWindow.cs:519.
 */
export function handleWindowOpen() {
  return { action: "deny" };
}
