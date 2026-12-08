/**
 * Frankenstein Harness Android theme tokens — the React Native column of
 * `docs/design/milestone-4/workflow/tokens.md` (V0, binding for N1).
 *
 * Every value is the Android mapping of a `--ch-*` semantic token; component code must not
 * contain raw hex values (tokens.md §6). Light/dark is a value swap between the two
 * `Theme` objects below, never a re-design.
 */

export interface ChColors {
  readonly canvas: string; // --ch-canvas
  readonly surface: string; // --ch-surface
  readonly surfaceMuted: string; // --ch-surface-muted
  readonly surfaceSelected: string; // --ch-surface-selected
  readonly surfaceHover: string; // --ch-surface-hover
  readonly bubbleUser: string; // --ch-bubble-user
  readonly text: string; // --ch-text
  readonly textSecondary: string; // --ch-text-secondary
  readonly textMuted: string; // --ch-text-muted
  readonly textOnAccent: string; // --ch-text-on-accent
  readonly accent: string; // --ch-accent (clay: decision, focus, selection — nothing else)
  readonly accentPressed: string; // --ch-accent-pressed
  readonly accentSoft: string; // --ch-accent-soft
  readonly hairline: string; // --ch-hairline
  readonly hairlineStrong: string; // --ch-hairline-strong
  readonly focus: string; // --ch-focus (alias of accent, never gray)
  readonly danger: string; // --ch-danger
  readonly codeBg: string; // --ch-code-bg
  readonly codeText: string; // --ch-code-text
  readonly codeMuted: string; // --ch-code-muted
  readonly diffAddBg: string; // --ch-diff-add-bg
  readonly diffAddFg: string; // --ch-diff-add-fg
  readonly diffDelBg: string; // --ch-diff-del-bg
  readonly diffDelFg: string; // --ch-diff-del-fg
}

export interface ChTheme {
  readonly name: "light" | "dark";
  readonly color: ChColors;
  /** sp scale from tokens.md §2. */
  readonly type: {
    readonly caption: { readonly fontSize: number; readonly lineHeight: number }; // 12/16 sp — reason lines, since-you-last-looked, route lines
    readonly secondary: { readonly fontSize: number; readonly lineHeight: number }; // 14/20 sp — banner text
    readonly body: { readonly fontSize: number; readonly lineHeight: number }; // 16/24 sp — transcript body (default)
    readonly rowTitle: { readonly fontSize: number; readonly lineHeight: number }; // 16/22 sp 600 — row titles, button labels
    readonly title: { readonly fontSize: number; readonly lineHeight: number }; // 20/28 sp 600 — thread title
    readonly display: { readonly fontSize: number; readonly lineHeight: number }; // 24/30 sp serif — completion heading
  };
  /** dp scale from tokens.md §3. */
  readonly layout: {
    readonly margin: number; // 16 dp horizontal margins
    readonly headerHeight: number; // 56–64 dp phone header
    readonly touchTarget: number; // 48 dp minimum interactive target (M4-16)
    readonly modelRowMinHeight: number; // ≥56 dp model rows
    readonly reviewButtonHeight: number; // 52–56 dp review buttons
    readonly gestureClearance: number; // 16 dp + system inset (inset added at call site)
    readonly space1: number; // 4
    readonly space2: number; // 8
    readonly space3: number; // 12
    readonly space4: number; // 16
    readonly space5: number; // 24
    readonly space6: number; // 32
    readonly space7: number; // 48
  };
  readonly radius: {
    readonly row: number; // 8
    readonly control: number; // 10
    readonly bubble: number; // 18
    readonly composer: number; // 28 (pill)
    readonly sheet: number; // 28 (top corners)
  };
  /** fontFamily per tokens.md §2 (resolved at runtime; system defaults on Android). */
  readonly font: {
    readonly sans: string; // system default (Roboto)
    readonly serif: string; // serif (Noto Serif) — short completion/empty-state headings only
    readonly mono: string; // monospace — code, diffs, native IDs
  };
}

export const lightTheme: ChTheme = {
  name: "light",
  color: {
    canvas: "#FAF8F4",
    surface: "#FFFFFF",
    surfaceMuted: "#F1EEE6",
    surfaceSelected: "#ECE7DB",
    surfaceHover: "#F3F0E8",
    bubbleUser: "#EFEAE1",
    text: "#22211F",
    textSecondary: "#6E6B65",
    textMuted: "#98948C",
    textOnAccent: "#FFFFFF",
    accent: "#C15F3C",
    accentPressed: "#A94F30",
    accentSoft: "#F2DDD3",
    hairline: "#E5E1D8",
    hairlineStrong: "#D6D2C8",
    focus: "#C15F3C",
    danger: "#9C3A28",
    codeBg: "#F3F1EA",
    codeText: "#33322F",
    codeMuted: "#8A877F",
    diffAddBg: "#E7F0E3",
    diffAddFg: "#2F6B33",
    diffDelBg: "#F6E4E0",
    diffDelFg: "#A03D2C",
  },
  type: {
    caption: { fontSize: 12, lineHeight: 16 },
    secondary: { fontSize: 14, lineHeight: 20 },
    body: { fontSize: 16, lineHeight: 24 },
    rowTitle: { fontSize: 16, lineHeight: 22 },
    title: { fontSize: 20, lineHeight: 28 },
    display: { fontSize: 24, lineHeight: 30 },
  },
  layout: {
    margin: 16,
    headerHeight: 60,
    touchTarget: 48,
    modelRowMinHeight: 56,
    reviewButtonHeight: 54,
    gestureClearance: 16,
    space1: 4,
    space2: 8,
    space3: 12,
    space4: 16,
    space5: 24,
    space6: 32,
    space7: 48,
  },
  radius: {
    row: 8,
    control: 10,
    bubble: 18,
    composer: 28,
    sheet: 28,
  },
  font: {
    sans: "Roboto",
    serif: "serif",
    mono: "monospace",
  },
};

export const darkTheme: ChTheme = {
  ...lightTheme,
  name: "dark",
  color: {
    canvas: "#252623",
    surface: "#30302E",
    surfaceMuted: "#2B2C28",
    surfaceSelected: "#3B3C36",
    surfaceHover: "#32332E",
    bubbleUser: "#3B3C38",
    text: "#F0EFED",
    textSecondary: "#A9A7A1",
    textMuted: "#7F7D77",
    textOnAccent: "#FFFFFF",
    accent: "#D97757",
    accentPressed: "#C4683F",
    accentSoft: "#46332B",
    hairline: "#3B3C37",
    hairlineStrong: "#4A4B45",
    focus: "#D97757",
    danger: "#E58B76",
    codeBg: "#1D1E1B",
    codeText: "#E4E2DE",
    codeMuted: "#8A8880",
    diffAddBg: "#223528",
    diffAddFg: "#7FC48C",
    diffDelBg: "#3C2622",
    diffDelFg: "#E79B8A",
  },
};

export const themes: Record<"light" | "dark", ChTheme> = {
  light: lightTheme,
  dark: darkTheme,
};

/** Status label/dot pairs from tokens.md §1 (text labels, no extra hues). */
export function statusForAttention(
  reason: "approval_needed" | "question" | "recovery_decision",
  theme: ChTheme,
): { readonly label: string; readonly dot: string; readonly text: string } {
  switch (reason) {
    case "approval_needed":
      return { label: "Approval needed", dot: theme.color.accent, text: theme.color.textSecondary };
    case "question":
      return { label: "Question", dot: theme.color.accent, text: theme.color.textSecondary };
    case "recovery_decision":
      return { label: "Needs a decision", dot: theme.color.accent, text: theme.color.textSecondary };
  }
}

export function statusForGroup(
  group: "needs_attention" | "working" | "settled",
  attentionReason: string | null,
  theme: ChTheme,
): { readonly label: string; readonly dot: string | null; readonly text: string } {
  if (group === "needs_attention") {
    if (attentionReason === "ready_for_review") {
      return { label: "Ready for review", dot: theme.color.accent, text: theme.color.textSecondary };
    }
    return statusForAttention(
      (attentionReason ?? "question") as "approval_needed" | "question" | "recovery_decision",
      theme,
    );
  }
  if (group === "working") {
    return { label: "Working", dot: theme.color.textMuted, text: theme.color.textSecondary };
  }
  return { label: "Settled", dot: theme.color.textMuted, text: theme.color.textMuted };
}
