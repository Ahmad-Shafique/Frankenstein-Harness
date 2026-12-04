/**
 * Claude transport seam — the boundary between the M4/1 adapter and the
 * claude-agent-sdk query protocol (A0's MODULE-MANIFEST observation: Claude rides
 * T3's ClaudeDriver via `@anthropic-ai/claude-agent-sdk` `query()`).
 *
 * Two implementations:
 * - `ScriptedClaudeTransport`: deterministic offline stub — the K0 vectors and the
 *   resume/permission scenarios run without auth against scripted streams.
 * - `createClaudeAgentSdkTransport`: the live transport skeleton. Construction
 *   requires the SDK package AND a signed-in account (CLI 2.1.336 observed to sit at
 *   an OAuth browser wall otherwise); it throws a precise prerequisite error so the
 *   unblock is unambiguous. The EVENT SHAPES it must emit are exactly
 *   `DriverEvent` from mapping.ts — shared with the stub by definition.
 *
 * Erasable-only TypeScript; no runtime import of react-native or the SDK here.
 */

import type { DriverEvent } from "./mapping.ts";

/** A running (or resumable) native Claude session. */
export interface ClaudeSessionHandle {
  /** The claude-agent-sdk session UUID — the M4/1 nativeSessionId. */
  readonly nativeSessionId: string;
  /** Config-dir scope: sessions are resumable within the same CLAUDE_CONFIG_DIR. */
  readonly configDir: string;
  readonly ownership: "managed" | "attached_desktop";
  /** Native turn id of the most recent turn (assigned per submit). */
  lastNativeTurnId: string | null;
}

export interface StartSessionOptions {
  readonly configDir: string;
  readonly modelId?: string | null;
}

export interface SubmitTurnOptions {
  readonly session: ClaudeSessionHandle;
  readonly prompt: string;
  readonly modelId?: string | null;
}

/** The minimal protocol surface the M4/1 adapter needs. */
export interface ClaudeTransport {
  readonly name: string;
  /** Spawn a fresh native session (T3-managed lifecycle). */
  startSession(options: StartSessionOptions): ClaudeSessionHandle;
  /** Attach to an existing native session by id (desktop continuity). */
  resumeSession(nativeSessionId: string, options: StartSessionOptions): ClaudeSessionHandle;
  /** Run one turn; resolves to the complete event stream for that turn. Live
   * transports stream incrementally; the adapter consumes both forms. */
  submitTurn(options: SubmitTurnOptions): Promise<DriverEvent[]>;
  /** Interrupt the in-flight turn (capability `interrupt` is available for Claude). */
  interrupt(session: ClaudeSessionHandle): void;
  /** Model catalog for this transport's account/config (M4/1 capabilities area). */
  modelCatalog(): CatalogModels;
}

export interface CatalogModels {
  readonly models: Array<{
    modelId: string;
    displayName: string;
    availability: "available" | "unavailable";
    unavailableReason?: string | null;
    isDefault?: boolean;
    supportsNextTurnSwitch?: boolean;
    requiresFreshSession?: boolean;
  }>;
}

/* ------------------------------------------------------------------ */
/* Scripted offline transport                                          */
/* ------------------------------------------------------------------ */

export interface ScriptedTurn {
  /** Matches a submitted prompt (substring, case-insensitive) — first match wins. */
  readonly matches: string;
  readonly events: DriverEvent[];
}

export interface ScriptedClaudeTransportOptions {
  readonly now?: () => string;
  /** Deterministic session id seed (tests pin these). */
  readonly sessionSeed?: number;
  /** Scripted turn table; the default script covers the vector scenarios. */
  readonly turns?: readonly ScriptedTurn[];
}

const DEFAULT_TURN_SCRIPT: readonly ScriptedTurn[] = [
  {
    matches: "export",
    events: [
      { eventKind: "progress", summary: "Reading invoice directory." },
      {
        eventKind: "tool_call",
        summary: "Write invoices-2026-11.csv",
        decisionId: null,
      },
      { eventKind: "tool_result", summary: "Wrote invoices-2026-11.csv (18,402 bytes)." },
      {
        eventKind: "turn_completed",
        summary: "Billing export finished.",
        completionId: "comp-claude-0001",
      },
    ],
  },
  {
    matches: "push",
    events: [
      {
        eventKind: "approval_requested",
        summary: "Claude Code wants to run `git push` on Studio PC. Approve?",
        decisionId: "dec-claude-0001",
      },
    ],
  },
  {
    matches: "write",
    events: [
      {
        eventKind: "approval_requested",
        summary: "Claude Code wants to write config.yaml. Approve?",
        decisionId: "dec-claude-0002",
      },
    ],
  },
  {
    matches: "resume",
    events: [
      { eventKind: "progress", summary: "Resumed prior transcript." },
      {
        eventKind: "turn_completed",
        summary: "Follow-up finished on the resumed session.",
        completionId: "comp-claude-0002",
      },
    ],
  },
];

let scriptedSessionCounter = 0;

/** Deterministic offline transport. Sessions live per configDir; resume
 * re-attaches any previously created session id in that scope and replays a
 * compact prior transcript as progress events. */
export class ScriptedClaudeTransport implements ClaudeTransport {
  readonly name = "scripted-claude";
  private readonly sessions = new Map<string, ClaudeSessionHandle>();
  private readonly turns: readonly ScriptedTurn[];
  private readonly now: () => string;
  private turnCounter = 0;

  constructor(options: ScriptedClaudeTransportOptions = {}) {
    this.turns = options.turns ?? DEFAULT_TURN_SCRIPT;
    this.now = options.now ?? (() => "2026-12-04T12:00:00.000Z");
    scriptedSessionCounter = options.sessionSeed ?? 0;
  }

  startSession(options: StartSessionOptions): ClaudeSessionHandle {
    scriptedSessionCounter += 1;
    const handle: ClaudeSessionHandle = {
      nativeSessionId: `native-claude-s-${String(scriptedSessionCounter).padStart(4, "0")}`,
      configDir: options.configDir,
      ownership: "managed",
      lastNativeTurnId: null,
    };
    this.sessions.set(handle.nativeSessionId, handle);
    return handle;
  }

  resumeSession(nativeSessionId: string, options: StartSessionOptions): ClaudeSessionHandle {
    const existing = this.sessions.get(nativeSessionId);
    if (existing) {
      return existing;
    }
    // Attach to a session this transport did not create (desktop continuity):
    // recorded under the given scope, ownership attached_desktop.
    const handle: ClaudeSessionHandle = {
      nativeSessionId,
      configDir: options.configDir,
      ownership: "attached_desktop",
      lastNativeTurnId: null,
    };
    this.sessions.set(nativeSessionId, handle);
    return handle;
  }

  async submitTurn(options: SubmitTurnOptions): Promise<DriverEvent[]> {
    this.turnCounter += 1;
    options.session.lastNativeTurnId = `native-claude-t-${String(this.turnCounter).padStart(4, "0")}`;
    const turnId = options.session.lastNativeTurnId;
    const scripted = this.turns.find((entry) =>
      options.prompt.toLowerCase().includes(entry.matches.toLowerCase()),
    );
    const events = scripted?.events ?? [
      {
        eventKind: "turn_completed",
        summary: `Turn completed (${options.prompt.slice(0, 40)}).`,
        completionId: `comp-claude-${String(this.turnCounter).padStart(4, "0")}`,
      },
    ];
    return events.map((event) => ({
      ...event,
      nativeTurnId: event.nativeTurnId ?? turnId,
      recordedAt: event.recordedAt ?? this.now(),
    }));
  }

  interrupt(_session: ClaudeSessionHandle): void {
    // Interrupt is modeled as the caller appending a turn_interrupted event;
    // the stub holds no async work to cancel.
  }

  modelCatalog(): CatalogModels {
    return {
      models: [
        {
          modelId: "claude-sonnet",
          displayName: "Claude Sonnet",
          availability: "available",
          isDefault: true,
          supportsNextTurnSwitch: true,
          requiresFreshSession: false,
        },
        {
          modelId: "claude-opus",
          displayName: "Claude Opus",
          availability: "available",
          supportsNextTurnSwitch: true,
          requiresFreshSession: false,
        },
        {
          modelId: "claude-haiku",
          displayName: "Claude Haiku",
          availability: "available",
          supportsNextTurnSwitch: true,
          requiresFreshSession: false,
        },
      ],
    };
  }
}

/* ------------------------------------------------------------------ */
/* Live transport skeleton                                             */
/* ------------------------------------------------------------------ */

export interface ClaudeAgentSdkTransportOptions {
  readonly configDir: string;
  /** Injectable loader so tests never touch the real module. */
  readonly loadSdk?: () => Promise<unknown>;
}

/**
 * Live transport over `@anthropic-ai/claude-agent-sdk`. Prerequisites are checked
 * up front and surfaced as one precise error (the observed live blocker):
 * 1. the SDK package is not installed on this host, and
 * 2. the Claude Code CLI is not signed in (`claude auth status` → loggedIn false).
 */
export async function createClaudeAgentSdkTransport(
  options: ClaudeAgentSdkTransportOptions,
): Promise<ClaudeTransport> {
  const load = options.loadSdk ?? (async () => {
    try {
      return await import("@anthropic-ai/claude-agent-sdk");
    } catch {
      throw new Error(
        "claude-agent-sdk not installed: run `npm install -g @anthropic-ai/claude-code` and sign in (`claude auth login`) — the SDK rides the CLI's credentials",
      );
    }
  });
  await load(); // throws the prerequisite error before any session exists
  // The query-protocol wiring lands with the live leg (M4-07 unblock):
  // startSession -> query({}); submitTurn -> query messages -> DriverEvent[];
  // permission prompts -> approval_requested decisions; resume -> query(--resume <id>).
  throw new Error(
    "claude-agent-sdk live transport not wired in this attempt: blocked at account sign-in (see docs/evidence/milestone-4/D2/01/attempt-1.md)",
  );
}
