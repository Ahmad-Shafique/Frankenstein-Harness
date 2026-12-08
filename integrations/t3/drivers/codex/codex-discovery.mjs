import { access, realpath, stat } from "node:fs/promises";
import { constants as fsConstants } from "node:fs";
import { delimiter, isAbsolute, join, resolve } from "node:path";

async function executable(pathValue, platform) {
  try {
    const info = await stat(pathValue);
    if (!info.isFile()) return null;
    await access(pathValue, platform === "win32" ? fsConstants.F_OK : fsConstants.X_OK);
    return await realpath(pathValue);
  } catch {
    return null;
  }
}

async function findOnPath(command, env, platform) {
  const pathKey = Object.keys(env).find((key) => key.toLowerCase() === "path");
  const pathDelimiter = platform === "win32" ? ";" : delimiter;
  const entries = String(pathKey ? env[pathKey] : "").split(pathDelimiter).filter(Boolean);
  const extensions = platform === "win32"
    ? [...new Set(["", ...(env.PATHEXT ?? ".EXE;.CMD;.BAT").split(";")])]
    : [""];
  for (const directory of entries) {
    for (const extension of extensions) {
      const found = await executable(join(directory, command + extension), platform);
      if (found) return found;
    }
  }
  return null;
}

/** Resolve CODEX_EXE first and then Codex from PATH; never assumes an install folder. */
export async function resolveCodexExecutable(options = {}) {
  const env = options.env ?? process.env;
  const platform = options.platform ?? process.platform;
  const configured = env.CODEX_EXE?.trim();
  const requested = configured || "codex";
  const hasDirectory = isAbsolute(requested) || requested.includes("/") || requested.includes("\\");
  if (!hasDirectory) {
    const found = await findOnPath(requested, env, platform);
    if (found) return found;
  } else {
    const candidates = [resolve(requested)];
    if (platform === "win32" && !/\.[^\\/]+$/.test(requested)) {
      candidates.push(...(env.PATHEXT ?? ".EXE;.CMD;.BAT").split(";")
        .map((extension) => resolve(`${requested}${extension}`)));
    }
    for (const candidate of candidates) {
      const found = await executable(candidate, platform);
      if (found) return found;
    }
  }
  throw new Error(`Codex executable not found (${configured ? "CODEX_EXE" : "PATH"} lookup). Set CODEX_EXE to the CLI executable or add codex to PATH.`);
}
