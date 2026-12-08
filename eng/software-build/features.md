# Feature directories and agent instructions

## Plan the boundary

Give every feature one stable, short directory under the project's normal source root. Name it for the behavior, such as `src/export/`. Keep the implementation, local tests, fixtures and instructions together where the toolchain allows. Multiple tasks for one feature share its directory and have disjoint write assignments. Keep shared contracts, cross-feature tests, root manifests and migrations under their existing owners.

For a feature spanning clients or packages, choose one primary directory and list the exact companion paths in its guide. On an existing build, reuse a feature directory if present. If the code is scattered, establish a local guide in the primary area and map the existing files. Move code only as part of an authorized change with compatibility checks. Preserve published claims, imports and evidence paths. For planning only, publish the proposed paths and guide text with the runbook.

## Give agents a short path

- Place a concise `AGENTS.md` in the feature directory. Include the entry point, owned and shared paths, invariant or failure case, exact focused check with working directory and expected result, and a direct link to any necessary contract or skill. Put current assignments and progress in the shared ledger.
- Keep project-wide rules at the root. Use the root guide to point straight to the role files and the existing runbook or feature map. Resolve Markdown links relative to their containing file. Preserve the host's instruction precedence, including applicable parent guides.
- Keep each reusable skill in one directory with one `SKILL.md`. Link a shared skill directly. For a repeated feature-specific procedure, put its skill or script beside the feature and link to it locally. Prefer an executable check for anything that can be verified mechanically.
- For hosts using a different entry file, provide a short import or explicit path to the same guide. Claude Code can use `@AGENTS.md` in a sibling `CLAUDE.md`. Preserve any existing host instructions. For agents without discovery, include the actual checkout-relative role and feature paths in the assignment. Use ordinary files so a clone works without symlinks or a global skill install.

### Example

In this repository, put each feature's .NET or TypeScript implementation, tests and `AGENTS.md` beside one another under its owned feature directory. Keep shared registration files with their named owner. Use `dotnet build Harness.sln` for the solution, `dotnet run --project tests/ContractTests -- <selector>` for a focused contract suite, and `bash eng/verify-all.sh` for the combined gate. Browser features can also use their existing Node test entry points.

> The export feature owns the CSV formatter and tests in this directory. An empty export must retain the header and column order. From the repository root run the named ContractTests selector, then `bash eng/verify-all.sh` on the integrated candidate. Confirm the empty-export contract ran and passed. The integration owner owns shared registration and the final user journey.

## Dispatch and resume

The launcher gives each worker its feature guide, [worker instructions](work.md), exact tactical section and predecessor checkpoint. Give a strategist the [review instructions](review.md) and changed features. Give a launcher the [dispatch instructions](launch.md) and shared state pointer. Link large evidence and deeper procedures only when needed.

Record the feature directory and the effective guide paths and revisions in the [task contract](references/coordinator.md#plan-manifest). At startup or transfer, have the recipient resolve the paths in its own checkout, confirm the feature boundary and identify the first check. In Git, compare the guide's blob from `git rev-parse HEAD:src/export/AGENTS.md` with the assigned version and check for local edits. If the guide is being created by this task, supply its agreed content in the assignment and verify the file at handback. For a missing host-local skill, supply the versioned file or the relevant section directly. Reconcile changed rules through plan amendments before continuing affected work.

Review the real entry point and a meaningful failure case. When a recurring correction reveals an unclear boundary, improve the code or types, automate the check and keep only the remaining judgment in the guide. [Pstack feature playbook](https://github.com/cursor/plugins/blob/main/pstack/skills/poteto-mode/playbooks/feature.md) · [Lauren Tan on trusting agents](https://www.youtube.com/watch?v=NjoZoUm85x0)
