# Evidence policy

Keep repository evidence small, portable and readable from a fresh checkout.

- Commit concise text, Markdown and JSON summaries that record what was checked, the source revision, outcomes, limits and the next step.
- Consolidate coordinator checkpoints into one indexed `LOG.md` per milestone (for example, `docs/evidence/milestone-4/COORDINATOR/LOG.md`) instead of proliferating individual `attempt-*.md` files.
- Store full screenshots, traces, recovery bundles, archives and videos as CI artifacts or release attachments. Link to a durable public release or CI artifact when available; local `artifacts/` output is not a repository link.
- Do not commit duplicate binary evidence or duplicate media assets across `docs/` and `src/`. Use one canonical path when byte-identical media or captures establish the same observation.
- Apply the storage rule to new, refreshed and existing tracked files. Retain existing unique screenshots while a live acceptance receipt cites them.
- Every tracked or untracked file under `docs/evidence/` and `docs/design/` must be no larger than 250,000 bytes unless `eng/evidence-size-allowlist.txt` names the path with a `# <reason>` (and stale allowlist entries must be removed).
- Raw binary artifact extensions (`.bundle`, `.zip`, `.7z`, `.tar`, `.gz`, `.mp4`, `.mov`, `.webm`, `.dmp`, `.pdb`, `.trace.log`) are disallowed under `docs/evidence/` unless explicitly allowlisted.
- Run `bash eng/check-evidence.sh` and `bash eng/check-links.sh` before handoff.

The link gate checks repository-local Markdown targets and rejects links into ignored `artifacts/` paths.
