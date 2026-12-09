# Milestone 4 visual brief

These planning concepts show the proposed desktop review screen in both themes, the Android review screen and the model picker on a phone. The CSV, host and model names illustrate the layout. Production content comes from the selected thread and its connected harness.

## Desktop review

![Milestone 4 design concepts contact sheet: desktop light/dark review, phone model picker, and one-handed Android review](design-concepts-contact-sheet.jpg)

Give the outgoing prompt a compact, right-aligned bubble. Let the reply begin on the reading column directly on the canvas. Under the result, show the downloadable file, then **Mark reviewed & settle** and **Request changes**. Put copy and secondary actions beside those buttons. Keep the input anchored while the transcript scrolls. The sidebar stays quiet enough that its short reason line, such as **Question** or **Ready for review**, is easy to spot. The selected thread has a filled row as well as a text label.

Use a 240–280 px rail at full desktop size. Give the conversation a 65–78 character reading measure. Use 16 px body text on a 24 px line, a humanist sans for controls and ordinary replies, and a restrained serif for a short completion or empty-state heading. Keep long replies, code and diffs in their reading styles. The twin windows above compress the full-width layout for comparison.

## Phone model picker

[See Panel 2 in the contact sheet](design-concepts-contact-sheet.jpg) (archived full-res source in git history `0cfaf88`; see [Full-resolution source concepts](#full-resolution-source-concepts))

Keep the current thread recognizable behind a dimmed scrim. The model sheet identifies the harness and execution device above its searchable list. One checkmark identifies the active model. Opening and dismissing it keeps the draft and returns focus to the invoking control. A model the account cannot use gets a plain-language reason on its row. Use at least 48 dp hit areas on native Android and 44 CSS px on touch web. The visible icon can stay small inside that space. [Android touch targets](https://developer.android.com/develop/ui/compose/accessibility/api-defaults)

## One-handed Android review

[See Panel 3 in the contact sheet](design-concepts-contact-sheet.jpg) (archived full-res source in git history `0cfaf88`; see [Full-resolution source concepts](#full-resolution-source-concepts))

The desktop gives the result and conversation room to sit side by side with navigation. The phone shows one conversation, names its execution device beneath the title and places the first unseen result below a quiet **Since you last looked** divider. The clay primary action, outlined secondary action and reply field sit in the thumb zone above the system gesture area. Reuse the same verbs, type hierarchy, file glyphs and meaning of color on both devices. In dark mode carry over the charcoal canvas, raised composer and legible focus treatment from the paired desktop proof.

| Situation | Interaction to design and check |
|---|---|
| A result arrives while reading | Keep the reader's paragraph in place. Show **Jump to latest** and offer the new result when requested. With reduced motion, update lists without moving or pulsing rows. TalkBack announces a meaningful change, such as “CSV export is ready for review”, once. |
| Reviewing one-handed | Put **Mark reviewed & settle**, **Request changes** and Reply within reach. Move Stop to the separate active-run controls. After settling, offer **Undo** within reach and a persistent recovery action in Settled. Visually distinguish an approval question from ordinary review. |
| Large text or open keyboard | At 200%, let the title, host and question wrap and the action buttons stack. If fixed controls would cover the conversation, allow the actions to scroll with the result. Keep the focused field visible, give code/diffs their own horizontal scroll, and preserve the draft after Back dismisses the keyboard or sheet. |
| Returning from a notification | The locked-phone preview can say simply “A thread needs your attention.” After unlock, open the named host and thread and show its current status. If already handled on desktop, show that disposition. If permission is denied, keep the actionable thread in the inbox. |

## Cross-device design review

Use the same sample task and host across the paired desktop image, Android review and model picker. During implementation capture the first working review flow in light and dark. Compare the hierarchy with the supplied Claude Web, ChatGPT Web and Claude iOS frames below. Check what draws the eye first, whether the file and next action can be found quickly, and whether the active thread and host are recognizable after a device switch. Give busy, empty, approval, disconnected and completed states the same care. Test the narrowest supported width, 200% text, keyboard open, TalkBack and reduced motion.

For the final walkthrough, give an evaluator a goal in their own words, for example “Continue yesterday's export from your phone, ask for one change, then find the finished file on your PC.” Let them find their way. Record where they hesitate, pick the wrong host or action, lose their reading position or cannot tell what finished. Attach the original capture, revised capture and actual repeat result to M4-20. Record any aesthetic feedback separately from whether the task succeeded. The new phone image is a planning reference for composition; check reach, contrast, focus and actual behavior on the devices.

## Where the graphics came from

| Source frame | Concrete treatment in Frankenstein Harness |
|---|---|
| **Claude Web May 2026 · 247 and 236** | The light screenshot pairs a warm paper canvas with a white composer. The dark screenshot pairs charcoal with a slightly lighter composer. Preserve that surface hierarchy across themes and use a hairline outline. Reserve the clay accent for a decision, focus or selection. |
| **ChatGPT Web Mar 2026 · 043** | Follow the small user bubble, open assistant text and slim line of actions beneath the reply. Use a document outline for the artifact, two overlapping sheets for copy and an ellipsis for overflow. Keep provider identity in the harness selector. |
| **ChatGPT Web Mar 2026 · 139** | On opening Changes, place the conversation beside the diff. Give the file its own header and line numbers, with added/deleted lines distinguished by signs and color. Closing Changes returns the space to the transcript. |
| **Claude iOS Aug 2026 · 021 and 042** | Carry the compact composer actions and the model sheet's grab handle, generous rounded shoulders, dismiss control, row separators and selected checkmark into the narrow layout. Keep model access and the send control within reach when the keyboard opens. |

Sampled directly from the supplied PNGs, the Claude light canvas/composer pair is `#FAF8F4` / `#FFFFFF` and the dark pair is `#252623` / `#30302E`. ChatGPT 043 uses `#FFFFFF` behind the assistant and `#F5F5F5` in the user bubble. The samples are starting points. Use semantic theme colors for text, focus and controls and check those combinations in the packaged UI. A short serif heading and the clay review button are proposed Frankenstein Harness choices.

For icon delivery, use the pinned T3 family's existing file, copy, chevron, plus, arrow-up, stop, check, sun and moon vectors where available. Start at 16–20 px and use consistent stroke and padding. The model sheet and composer controls need accessible names. Display the actual harness's name when identifying the sender.

## Visual acceptance

Use the same thread on the design proof and the first working screen. Compare what the eye lands on first, transcript line length, spacing around the result, icon consistency and prominence of the review action in each theme. On the phone, repeat with one hand and with large text. Record the specific mismatch and before/after captures when a change is needed. A functional pass leaves a material visual mismatch open for correction. At final qualification record both the visual result and the observed, uncoached task outcome.

For **M4-05**, capture the same completed thread in both themes. Check that the result, artifact and two review actions are readable in one glance and that switching themes preserves layout and focus. At phone width, select or dismiss a model and show the preserved draft. Compare empty, running, review and picker states against the frame map in the [strategy](../../MILESTONE-4.md#visual-direction-from-the-supplied-graphics). Save packaged captures with the slice C receipt. These concept illustrations establish direction for that comparison. Qualification comes from the running package.

## Full-resolution source concepts

The three multi-megabyte full-resolution PNGs were replaced in Git by the compact [contact sheet](design-concepts-contact-sheet.jpg) to keep repository docs lightweight. Recover any original PNG from Git history (`0cfaf88`) via `git show 0cfaf88:docs/design/milestone-4/<file>`:

| Original filename | Dimensions | Size (bytes) | SHA-256 | Recovery command |
|---|---|---|---|---|
| `review-light-dark.png` | 1536×1024 | 1,595,690 | `1730b7c608158573b909cd639f3460daca2b8106d71255bd1ab14b468e836065` | `git show 0cfaf88:docs/design/milestone-4/review-light-dark.png > review-light-dark.png` |
| `model-picker-mobile.png` | 941×1672 | 1,607,891 | `69f9230e9702edf8d80bb544dbea01fe899e5edc9fe46e889b5056654f2f927a` | `git show 0cfaf88:docs/design/milestone-4/model-picker-mobile.png > model-picker-mobile.png` |
| `android-review.png` | 941×1672 | 1,355,783 | `61a4344d48acebcd50c734f36eaf23113ec9c8cf802c0996317a4ba7950fd585` | `git show 0cfaf88:docs/design/milestone-4/android-review.png > android-review.png` |
