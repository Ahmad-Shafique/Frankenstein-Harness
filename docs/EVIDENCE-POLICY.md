# Evidence policy

Keep repository evidence small, portable and readable from a fresh checkout.

- Commit concise text, Markdown and JSON summaries that record what was checked, the source revision, outcomes, limits and the next step.
- Store full screenshots, traces, recovery bundles, archives and videos as CI artifacts or release attachments. Link to a durable public release or CI artifact when available; local `artifacts/` output is not a repository link.
- Do not commit duplicate binary evidence. Use one canonical path when byte-identical captures establish the same observation.
- Apply the storage rule to new or refreshed evidence. Retain existing unique screenshots while a live acceptance receipt cites them.
- New files under `docs/evidence/` must be no larger than 250,000 bytes unless `eng/evidence-size-allowlist.txt` names the path with a reason. Run `bash eng/check-evidence.sh` before handoff.

The link gate checks repository-local Markdown targets and rejects links into ignored `artifacts/` paths.
