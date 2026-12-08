import { access, mkdir, mkdtemp, realpath, stat } from "node:fs/promises";
import { constants as fsConstants } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";

const testDir = path.dirname(fileURLToPath(import.meta.url));
export const repositoryRoot = path.resolve(testDir, "../../../../");

function normalized(value, platform = process.platform) {
  const resolved = path.resolve(value);
  return platform === "win32" ? resolved.toLowerCase() : resolved;
}

function contains(parent, child, platform = process.platform) {
  const relative = path.relative(normalized(parent, platform), normalized(child, platform));
  return relative === "" || (!relative.startsWith(`..${path.sep}`) && relative !== ".." && !path.isAbsolute(relative));
}

async function realpathForCreation(requested) {
  const absolute = path.resolve(requested);
  const missing = [];
  let existing = absolute;
  while (true) {
    try {
      await stat(existing);
      const actual = await realpath(existing);
      return path.join(actual, ...missing.reverse());
    } catch (error) {
      if (error?.code !== "ENOENT" && error?.code !== "ENOTDIR") throw error;
      const parent = path.dirname(existing);
      if (parent === existing) throw error;
      missing.push(path.basename(existing));
      existing = parent;
    }
  }
}

function sanitizeSegment(value) {
  const result = String(value).replace(/[^a-zA-Z0-9._-]+/g, "-").replace(/^-+|-+$/g, "");
  if (!result || result === "." || result === "..") throw new Error("Capture suite name must be a plain path segment.");
  return result;
}

function assertSafeCapturePath(repo, destination, platform) {
  const evidence = path.join(repo, "docs", "evidence");
  const artifacts = path.join(repo, "artifacts");
  if (contains(evidence, destination, platform)) {
    throw new Error(`Capture output is blocked under checkout docs/evidence: ${destination}. Set C1_CAPTURE_DIR to an OS-temp directory or ignored artifacts/ directory.`);
  }
  if (contains(repo, destination, platform) && !contains(artifacts, destination, platform)) {
    throw new Error(`Capture output inside the checkout is limited to ignored artifacts/: ${destination}. Set C1_CAPTURE_DIR outside the checkout or under artifacts/.`);
  }
}

export async function createCaptureContext(suiteName, options = {}) {
  const env = options.env ?? process.env;
  const platform = options.platform ?? process.platform;
  const repo = await realpath(options.repositoryRoot ?? repositoryRoot);
  const explicitRoot = env.C1_CAPTURE_DIR?.trim();
  const requestedRoot = explicitRoot || await mkdtemp(path.join(options.tempRoot ?? tmpdir(), "c1-captures-"));
  const resolvedRoot = await realpathForCreation(requestedRoot);
  assertSafeCapturePath(repo, resolvedRoot, platform);

  const suite = sanitizeSegment(suiteName);
  const run = `${Date.now()}-${process.pid}-${Math.random().toString(16).slice(2, 8)}`;
  const directory = path.join(resolvedRoot, `${suite}-${run}`);
  assertSafeCapturePath(repo, await realpathForCreation(directory), platform);
  await mkdir(directory, { recursive: true });
  const canonicalDirectory = await realpath(directory);
  assertSafeCapturePath(repo, canonicalDirectory, platform);
  process.stdout.write(`[captures:${suite}] ${canonicalDirectory}\n`);
  return Object.freeze({ directory: canonicalDirectory, explicit: Boolean(explicitRoot), suite });
}

export async function saveCapture(cdp, context, filename) {
  const safeName = sanitizeSegment(filename);
  if (safeName !== filename || path.basename(filename) !== filename) {
    throw new Error(`Capture filename must be a plain filename: ${filename}`);
  }
  const destination = path.join(context.directory, filename);
  const result = await cdp.send("Page.captureScreenshot", {
    format: "png", fromSurface: true, captureBeyondViewport: false,
  });
  const { writeFile } = await import("node:fs/promises");
  await writeFile(destination, Buffer.from(result.data, "base64"));
  return destination;
}

const BROWSER_NAMES = [
  "chromium", "chromium-browser", "google-chrome", "google-chrome-stable", "chrome",
  "msedge", "microsoft-edge", "chromium.exe", "chrome.exe", "msedge.exe",
];

async function executableFile(candidate, platform) {
  try {
    const info = await stat(candidate);
    if (!info.isFile()) return false;
    await access(candidate, platform === "win32" ? fsConstants.F_OK : fsConstants.X_OK);
    return true;
  } catch { return false; }
}

function pathEntries(env, platform) {
  const key = Object.keys(env).find((name) => name.toLowerCase() === "path");
  const delimiter = platform === "win32" ? ";" : path.delimiter;
  const pathValue = key ? env[key] : "";
  const extensions = platform === "win32"
    ? (env.PATHEXT ?? ".COM;.EXE;.BAT;.CMD").split(";")
    : [""];
  return { entries: String(pathValue).split(delimiter).filter(Boolean), extensions };
}

async function findOnPath(name, env, platform) {
  const { entries, extensions } = pathEntries(env, platform);
  const candidateNames = path.extname(name) || platform !== "win32"
    ? [name]
    : [name, ...extensions.map((extension) => `${name}${extension.toLowerCase()}`)];
  for (const entry of entries) {
    for (const candidateName of candidateNames) {
      const candidate = path.join(entry, candidateName);
      if (await executableFile(candidate, platform)) return path.resolve(candidate);
    }
  }
  return null;
}

function windowsInstallCandidates(env) {
  const roots = [env.ProgramW6432, env.ProgramFiles, env["ProgramFiles(x86)"], env.LOCALAPPDATA]
    .filter((value) => typeof value === "string" && value.trim());
  const locations = [
    ["Microsoft", "Edge", "Application", "msedge.exe"],
    ["Google", "Chrome", "Application", "chrome.exe"],
    ["Chromium", "Application", "chrome.exe"],
  ];
  const candidates = [];
  for (const root of roots) {
    for (const parts of locations) candidates.push(path.join(root, ...parts));
    candidates.push(path.join(root, "Microsoft", "Edge", "Application", "msedge.exe"));
    candidates.push(path.join(root, "Google", "Chrome", "Application", "chrome.exe"));
  }
  return [...new Set(candidates)];
}

export async function resolveBrowserExecutable(options = {}) {
  const env = options.env ?? process.env;
  const platform = options.platform ?? process.platform;
  const explicit = env.C1_BROWSER_PATH?.trim();
  if (explicit) {
    const byPath = await findOnPath(explicit, env, platform);
    const candidate = path.isAbsolute(explicit) || explicit.includes("/") || explicit.includes("\\")
      ? path.resolve(explicit)
      : byPath;
    if (!candidate || !(await executableFile(candidate, platform))) {
      throw new Error(`C1_BROWSER_PATH does not name an executable: ${explicit}. Set it to a Chromium, Chrome, or Edge executable.`);
    }
    return candidate;
  }

  for (const name of BROWSER_NAMES) {
    const candidate = await findOnPath(name, env, platform);
    if (candidate) return candidate;
  }
  if (platform === "win32") {
    for (const candidate of windowsInstallCandidates(env)) {
      if (await executableFile(candidate, platform)) return path.resolve(candidate);
    }
  }
  if (options.required === false) return null;
  throw new Error("Chromium, Chrome, or Edge was not found on PATH. Set C1_BROWSER_PATH to the browser executable.");
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url) && process.argv.includes("--resolve-browser")) {
  try { process.stdout.write(`${await resolveBrowserExecutable()}\n`); }
  catch (error) {
    process.stderr.write(`FAIL ${error.message}\n`);
    process.exitCode = 127;
  }
}
