# FixtureJournal ownership and locking

`FixtureJournal.cs` remains the public compatibility facade for typed commands (`LoadPlanningSkill`, `SaveProfile`, `SelectProject`, `EditProject`) and `Register`/`FindReceipt`. `State.cs` owns the nested JSON state contract, construction, legacy client-token migration, the single in-memory state, the immutable `serializedState` UTF-8 buffer, synchronization `gate`, operation reservations, and the serialized atomic writer. `AsyncCommands.cs` owns authorization, command reservation, built-in registry dispatch, off-lock snapshot deserialization, and basis rechecks; `ExternalAsyncCommands.cs` owns staged handoff and fixture comparison. `ReceiptMap.cs` owns `FixtureReceiptMap` and `ReceiptArraySpine`. `BuiltInCommandRegistry.cs`, `BuiltInCommandDomains.cs`, and `BuiltInCommandHandlers.cs` own the built-in text command registry seam and fast built-in handlers. Concern partials own the methods named by their file: run lifecycle, plan and publication, staffing, providers and profiles, attempts and usage, recovery and inspection, actions and isolation, sessions and clients, review, workflows, artifacts, and tool scripts/results.

## Compact receipt map (`FixtureReceiptMap`)

`State.Receipts` uses `FixtureReceiptMap` backed by `ReceiptArraySpine` to deduplicate append-only projection arrays (`Run.Events`, `Comments`, `ProfileHistory`, `Plan`) across historical receipts. Each command receipt stores its compact header plus array node references (`$version: 1`, `$nodes`, `$arrays`) while preserving exact wire-level `Reply` reconstruction on replay. `ReceiptArraySpine.ValidateReference` caches validated node IDs so repeated writes stay O(1) while corrupt or mismatched references still fail with `InvalidDataException`. Legacy `Dictionary<Guid, Reply>` `fixture.json` files load and replay without writing, and upgrade to `$version: 1` on the next mutation.

## Built-in command registry seam

`BuiltInCommandRegistry` maps every built-in fast and slow text command (`Name`, `Domain`, `Matches`, `FastHandler` or `SlowKind`). New built-in commands are added via `RegisterBuiltIn(...)` with zero dispatch `if`-branch edits. `ExecuteAsyncCore` evaluates commands under `gate` in strict precedence order:
1. Client token authorization (`ClientForToken`)
2. Receipt lookup (`state.Receipts.TryGetValue`)
3. `ExpectedRunId` mismatch fence
4. Typed commands (`LoadPlanningSkill`, `SaveProfile`, `SelectProject`, `EditProject`)
5. Runtime `registeredCommands` (shadows both fast and slow built-ins)
6. `builtInCommands.TryMatch` (slow built-ins reserve off-lock I/O; fast built-ins execute synchronously under `gate`)
7. Fallback: empty/unknown `/...` -> `/help` hint; plain-text direction -> `PlainTextDirectionCommand` using `FixtureReceiptMap` directly.

## Locked call graph and off-lock snapshot protocol

Fast commands enter `ExecuteAsyncCore`, authorize and check receipts under `gate`, then dispatch synchronously while `gate` is held. Slow built-ins (`/doctor`, `/changes`, `/handoff`, `/compare-fixture`) reserve their command ID under `gate` with an O(1) reference copy of `serializedState` (plus lightweight scalar/reference basis fields), release `gate`, and deserialize `State` off-lock in `RunSlowCommandAsync` only when needed. No `CloneState` or `JsonSerializer` round-trip runs inside `lock (gate)`. Duplicate slow command IDs await the same `ActiveIoCommand.Completion`, with independent per-waiter cancellation and shared-work cancellation only when the last waiter cancels.

After slow I/O completes, `RunSlowCommandAsync` reacquires `gate` to reauthorize, recheck receipts, and compare the captured basis (`SameDoctorBasis` uses scalar + reference equality fast paths) before one durable `Save`. `Save` serializes `State` once to UTF-8 JSON bytes, writes `fixture.json.next`, flushes it, atomically replaces `fixture.json`, and updates `serializedState` with those exact bytes.
