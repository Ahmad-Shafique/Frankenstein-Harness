# Milestone 4 visual brief

These planning concepts show the proposed desktop review screen in both themes and the model picker on a phone. The CSV, host and model names illustrate the layout. Production content comes from the selected thread and its connected harness.

## Desktop review

![Same CSV export waiting for review in a light and a dark desktop window](review-light-dark.png)

Give the outgoing prompt a compact, right-aligned bubble. Let the reply begin on the reading column directly on the canvas. Under the result, show the downloadable file, then **Mark reviewed & settle** and **Request changes**. Put copy and secondary actions beside those buttons. Keep the input anchored while the transcript scrolls. The sidebar stays quiet enough that its short reason line, such as **Question** or **Ready for review**, is easy to spot. The selected thread has a filled row as well as a text label.

Use a 240–280 px rail at full desktop size. Give the conversation a 65–78 character reading measure. Use 16 px body text on a 24 px line, a humanist sans for controls and ordinary replies, and a restrained serif for a short completion or empty-state heading. Keep long replies, code and diffs in their reading styles. The twin windows above compress the full-width layout for comparison.

## Phone model picker

[Open the full-size phone concept](model-picker-mobile.png)

Keep the current thread recognizable behind a dimmed scrim. The model sheet identifies the harness and execution device above its searchable list. One checkmark identifies the active model. Opening and dismissing it keeps the draft and returns focus to the invoking control. A model the account cannot use gets a plain-language reason on its row. Use at least a 44 px touch area for the close button, option rows and composer controls.

## Where the graphics came from

| Source frame | Concrete treatment in Custom Harness |
|---|---|
| **Claude Web May 2026 · 247 and 236** | The light screenshot pairs a warm paper canvas with a white composer. The dark screenshot pairs charcoal with a slightly lighter composer. Preserve that surface hierarchy across themes and use a hairline outline. Reserve the clay accent for a decision, focus or selection. |
| **ChatGPT Web Mar 2026 · 043** | Follow the small user bubble, open assistant text and slim line of actions beneath the reply. Use a document outline for the artifact, two overlapping sheets for copy and an ellipsis for overflow. Keep provider identity in the harness selector. |
| **ChatGPT Web Mar 2026 · 139** | On opening Changes, place the conversation beside the diff. Give the file its own header and line numbers, with added/deleted lines distinguished by signs and color. Closing Changes returns the space to the transcript. |
| **Claude iOS Aug 2026 · 021 and 042** | Carry the compact composer actions and the model sheet's grab handle, generous rounded shoulders, dismiss control, row separators and selected checkmark into the narrow layout. Keep model access and the send control within reach when the keyboard opens. |

Sampled directly from the supplied PNGs, the Claude light canvas/composer pair is `#FAF8F4` / `#FFFFFF` and the dark pair is `#252623` / `#30302E`. ChatGPT 043 uses `#FFFFFF` behind the assistant and `#F5F5F5` in the user bubble. The samples are starting points. Use semantic theme colors for text, focus and controls and check those combinations in the packaged UI. A short serif heading and the clay review button are proposed Custom Harness choices.

For icon delivery, use the pinned T3 family's existing file, copy, chevron, plus, arrow-up, stop, check, sun and moon vectors where available. Start at 16–20 px and use consistent stroke and padding. The model sheet and composer controls need accessible names. Display the actual harness's name when identifying the sender.

## Visual acceptance

For **M4-05**, capture the same completed thread in both themes. Check that the result, artifact and two review actions are readable in one glance and that switching themes preserves layout and focus. At phone width, select or dismiss a model and show the preserved draft. Compare empty, running, review and picker states against the frame map in the [strategy](../../MILESTONE-4.md#visual-direction-from-the-supplied-graphics). Save packaged captures with the slice C receipt. These concept illustrations establish direction for that comparison. Qualification comes from the running package.
