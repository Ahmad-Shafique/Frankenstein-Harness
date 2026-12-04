# T3 upstream pin and acquisition (Milestone 4, card A0)

Record of the pinned T3 Code upstream source used by every M4 card, how the
read-only vendor checkout was acquired, how to verify it, and the refresh
policy. Card A0 owns this record; N0 inspects the same SHA independently and
must not re-pin.

## Pin

| Fact | Value |
|---|---|
| Upstream repository | https://github.com/pingdotgg/t3code |
| Pinned commit | `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb` |
| Pin subject | `fix(speech): keep literal paths when linking an existing voice model (#47814)` |
| Pin date (upstream) | 3 December 2026 (M4-plan-r5) |
| Released version at pin | 0.1.13 (`apps/web/package.json`, `apps/server/package.json`) |
| Local vendor checkout | `F:\Harnesses\vendor\t3code` (read-only, detached HEAD, shallow) |
| Plan references | [MILESTONE-4.md "T3 code to use"](../../../docs/MILESTONE-4.md#t3-code-to-use) · [MILESTONE-4-PARALLEL.md card A0](../../../docs/MILESTONE-4-PARALLEL.md) |

The immutable upstream view of the pin:
<https://github.com/pingdotgg/t3code/tree/9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb>

## Where it lives

The vendor checkout is **outside every product worktree**, on drive F: next to
the harness worktrees:

```
F:\Harnesses\vendor\t3code      # pinned read-only upstream checkout (never modified)
F:\Harnesses\m4-A0-01           # this worktree, branch m4/A0-01
```

Rules enforced for the vendor tree:

- **Read-only.** Nothing inside `F:\Harnesses\vendor\t3code` is ever edited,
  committed, installed into, or built. Workers copy files out of it when a
  spike needs upstream text.
- **One owner.** Card A0 owns the pin record. Other cards consume the SHA.
- **Drive F: only.** Any copied material, restored packages or extracted
  archives live under `F:\` (e.g. `F:\Tools\nuget-packages`), never `C:`.

## Acquisition

The vendor checkout is a shallow, single-commit fetch of the exact pin SHA so
the working tree contains the pinned sources without the full history:

```bat
set PATH=F:\Tools\Git\cmd;%PATH%
git init F:\Harnesses\vendor\t3code
git -C F:\Harnesses\vendor\t3code remote add origin https://github.com/pingdotgg/t3code
git -C F:\Harnesses\vendor\t3code fetch --depth 1 origin 9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb
git -C F:\Harnesses\vendor\t3code checkout FETCH_HEAD
git -C F:\Harnesses\vendor\t3code status
```

Observed state after acquisition on this machine (4 December 2026):

- `git rev-parse HEAD` → `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb`
- `git rev-parse --is-shallow-repository` → `true`
- `git status --short --branch` → clean (`## HEAD (no branch)`)
- Repository size: one pack, `size-pack` ≈ 13.9 MB (`git count-objects -v`)
- Reflog shows a single entry: `checkout: moving from main to FETCH_HEAD`

## How to verify

Any worker or the integration owner can re-verify the pin in seconds:

```bat
set PATH=F:\Tools\Git\cmd;%PATH%
git -C F:\Harnesses\vendor\t3code rev-parse HEAD
:: expected: 9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb
git -C F:\Harnesses\vendor\t3code status --short --branch
:: expected: no output besides "## HEAD (no branch)"
git -C F:\Harnesses\vendor\t3code rev-parse --is-shallow-repository
:: expected: true
```

To verify a single reused file byte-for-byte against upstream, compare it with
the immutable GitHub raw URL at the pin, e.g.
`https://raw.githubusercontent.com/pingdotgg/t3code/9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb/LICENSE`.

## Refresh policy

- **Explicit re-pin only.** The checkout never pulls, never advances to
  `origin/main`, and no build reads a moving ref. A later milestone that wants
  newer upstream code re-executes this card's acquisition step with a **new
  recorded SHA**, updates this file, [MODULE-MANIFEST.md](MODULE-MANIFEST.md),
  the license manifest, and re-runs the affected receipts.
- A re-pin is a recorded decision (plan revision or receipt note naming the new
  SHA), not a background update. Lockfile deltas prepared against a new pin are
  proposed by A0/N0 and landed only by the integration owner
  (docs/MILESTONE-4-PARALLEL.md, "Upstream pin and build roots have one owner").
- If the vendor checkout is lost, recreate it with the acquisition commands
  above at the same SHA; verification is the SHA, not the directory.

## Contents of this directory

| File | Purpose |
|---|---|
| `README.md` (this file) | Pin, acquisition, verification, refresh policy |
| [LICENSE-MANIFEST.md](LICENSE-MANIFEST.md) | Upstream MIT obligations, trademark constraints, third-party notice inventory, the notice file packages must ship |
| [MODULE-MANIFEST.md](MODULE-MANIFEST.md) | Per-module reuse decisions, runtime/lockfile facts, driver observation for D1-D3 |
| `spike/` | A0's Windows host bridge spike content (`index.html`, styles, script) hosted by `src/Desktop/M4/Host/M4HostWindow.cs` |
