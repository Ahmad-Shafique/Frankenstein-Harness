# H1 · Account enrollment, host discovery, authorized reconnect · attempt 01 · verified (local qualification)

## 1. Assignment & Worker Takeover Record

| Field | Recorded value |
|---|---|
| Card / attempt | **H1 / 01** (Milestone 4, `M4-plan-r5`, feeds **M4-13 / M4-14**, consumers P1 / E1 / C1 / N1) |
| Assignee & host | ZCode worker 6 (QZ agent), this Windows x64 host, worktree `F:\Harnesses\m4-H1-01` |
| Base SHA | **`3e851f9`** (`Ledger: K0 integrated at 1fe6448; issue wave-2 claims (B1/C1/N1/U1/H1/D1)`) — the issued wave-2 claim commit. Note: the ledger row for H1/01 records base `057a9df` because that row was written by the claim commit `3e851f9` itself; `3e851f9` is the claim base actually issued to this attempt. |
| Contract SHA | **`M4/1` = `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`** (integrated; re-verified locally via `--m4-contracts`, 502/502 PASS) |
| Branch / reserved paths | `m4/H1-01` / `integrations/t3/connect/`, `src/Coordinator/M4/Environments/`, one contract-check file + Program.cs registration, this receipt. Nothing outside these areas was written. |
| Tested revision | **`e4c9891`** (`H1/01: M4/1 environment registry, --m4-environments check, Program.cs registration`) — all three checks below executed against this tree. The only later delta on `m4/H1-01` is docs-only (`integrations/t3/connect/README.md` and this receipt), which cannot affect build or check output. |
| No live account actions | No account sign-in, no live relay/identity-realm calls, vendor tree untouched (`git -C F:\Harnesses\vendor\t3code status` clean at pin `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb`); upstream sources studied read-only. |
| State | **Local qualification complete; live account route (M4-13) parked on service provisioning — exact configuration recorded in `integrations/t3/connect/README.md` §2/§5** |

### Worker takeover record

| Record | Details |
|---|---|
| Assignment | H1/01 · ZCode worker 6 · base `3e851f9` · contract `M4/1` (`ab5716fd…`) · reserved paths as above · no predecessor |
| Recoverable work | Branch `m4/H1-01`: `e4c9891` (code, tested) + final docs commit (README + this receipt). All new files are reachable on the branch. |
| Current result | 74/74 PASS `--m4-environments` (new), 502/502 PASS `--m4-contracts`, 16/16 PASS `verify.ps1 -Scope Focused -Check Sessions`. Registry + check + registration + decision record complete. |
| Runtime state | Test artifacts only in `%TEMP%\harness-m4-environments-<guid>` (per-run temp state, disposable) and `artifacts/evidence/M0/<guid>/` from verify.ps1 (gitignored). No durable side effects; no device/account claims held. |
| Transfer | Integrator verifies branch, merges, records integrated SHA + ledger row. Shared-file requests: none (Program.cs registration is the pre-agreed minimal touch). |

## 2. Implemented behaviors (`src/Coordinator/M4/Environments/`)

Files: `M4EnvironmentRegistryModels.cs` (request/result records), `M4EnvironmentRegistry.cs`
(durable registry + JSON persistence, atomic write, single lock). All checks pass via
`tests/ContractTests/M4EnvironmentRegistryCheck.cs` (`--m4-environments`, registered in
`tests/ContractTests/Program.cs` — the only pre-existing file touched).

| Required behavior | Implementation (M4/1 semantics; upstream adaptation cited in code comments) |
|---|---|
| Durable registry keyed by M4/1 `environmentId` | `environments.json` state file under the configured state directory; `M4EnvironmentRecord` keyed by the host-persisted durable `environmentId` (upstream `ServerEnvironment.ts`: ID stable across restarts/endpoint changes). Survives registry reload (asserted). |
| Enroll host (host-issued access) | `EnrollHost` records the host + a host-presented enrollment secret stored **hashed only**; raw secret is never returned again (upstream `04_environment-auth.md`: creation-only credentials, no recoverable secrets in read models). Heartbeat evidence (`MarkHostOnline`, re-enrollment) is the only thing that advances `LastConfirmedAt`. |
| Duplicate enrollment idempotent | Same `environmentId` + same key → `AlreadyEnrolled=true`, no second row, last-confirmed refreshed; different key/owner → `enrollment_conflict` (upstream `06_t3-connect.md` anti-hijack: no relink of an active environment ID under another key). |
| List enrolled hosts (friendlyName + online/last-seen) | `ListHosts(accountId)` returns `M4EnvironmentHostListing` rows: friendlyName, projected displayLabel, `ConnectionStatus`, `LastConfirmedAt`, `LastStateConfirmed` flag, active viewer count. |
| Rename updates label, never the binding | `RenameHost` (owner-only) changes `friendlyName` only and returns an `M4HostRenameEvent`; `environmentId`, viewer grants, and settled receipts are untouched (asserted: viewer token and settled receipt still resolve after rename). |
| Duplicate friendly-name disambiguator (K0 open question) | **Decision: keep the M4/1 default** — suffix = explicit `Disambiguator` when set, else the non-secret **last 4 characters of `environmentId`**; display `"<friendlyName> (<suffix>)"` only while a same-name collision exists among the owner's hosts; suffix values are stable across rename cycles because they derive from IDs, never list order. Explicit set is supported (`EnrollHostRequest.Disambiguator`). |
| Viewer registration | `RegisterViewer` mints a random raw viewer token returned **exactly once** (creation response); re-registration of an active client is idempotent metadata without re-issuing the credential; optional per-host `RequireDeviceApproval` puts new devices `pending_approval` with a 10-minute unambiguous code (upstream `requireConnectDeviceApproval` + `remote-access.md` approve-code flow). |
| Revocation cuts event + command access at once | `RevokeViewer` (owner-only; `viewer_not_found` for unknown ids; idempotent on already-revoked) flips durable state; the command gate re-resolves viewer status from the registry (not the caller's cached `ViewerRevoked` flag), so a revoked viewer's next dispatch is `rejected_denied / viewer_revoked` immediately, cursor replay yields zero events, other viewers on the same host continue unaffected, re-pairing requires a fresh grant and the old token stays dead. |
| Account isolation | Discovery lists only the requesting account's hosts (foreign account: empty list — cannot even discover existence); host-scoped state reads and commands from a foreign account deny `account_mismatch`; viewer minting and rename/approve/revoke are owner-only. |
| Offline semantics | `MarkHostOffline` keeps the registration, the readable cached projections and the last-confirmed anchor visible (`LastStateConfirmed=false`); reads stay authorized while offline (upstream `09_connection-runtime.md` + `staleWhileRevalidate.ts`); live commands from remote viewers refuse with M4/1 `rejected_unavailable` / `host_offline` (+ `host_reconnecting`; unauthorized status → `rejected_denied / host_unauthorized`) and `RetainLocalDraft=true`; refusals are never settled, so retries stay retryable and the `commandId` is not consumed; the host-local coordinator actor keeps executing (recovery runs on the host itself). |
| Command idempotency by `commandId` per M4/1 | `DispatchCommand(M4CommandEnvelope, nextReceiptId)` → M4/1 `M4CommandReceipt`: settled receipts dedupe by `commandId` + thread key (same receiptId, `replayed`, `effectApplied=false`, cursor untouched), applied receipts settle durably across reloads; unknown contract version denies `contract_version_mismatch`; unknown environment denies `environment_not_found`. Dedupe runs **before** the connectivity gate (a settled retry succeeds from the durable receipt without the host). |
| Reconnect with cursor replay | Composed, not duplicated: registry-authorized actor + M4/1 `EvaluateCursorReplay` — reconnect replays exactly the missing sequences (3,4,5), an up-to-date client receives zero duplicates, gap/resync behavior stays K0's. |

## 3. Check results

| Command (cwd `F:\Harnesses\m4-H1-01`, PATH per call `set PATH=F:\Tools\Git\cmd;F:\Tools\dotnet;%PATH%`) | Result |
|---|---|
| `dotnet run --project tests/ContractTests --no-build -- --m4-environments` (new H1 check) | **74/74 PASS** (15 K0 vector sweeps × identifiers/cursor/idempotency + 2 K0 invariant spot-checks + 57 registry scenarios: enroll, duplicate enrollment, enrollment_conflict, viewer registration + creation-only credential, device approval incl. wrong/expired code, second-device discovery, isolation, explicit disambiguator, rename stability cycle, reconnect replay, offline refusal + draft retention, host-local execution, back-online application + settled replay, foreign/version/unknown-environment denials, revocation suite, re-pairing, reload durability) |
| `dotnet run --project tests/ContractTests --no-build -- --m4-contracts` | **502/502 PASS** (M4/1 unchanged; manifest SHA `ab5716fd…` re-verified) |
| `powershell -NoProfile -ExecutionPolicy Bypass -File eng\verify.ps1 -Scope Focused -Check Sessions` | **16/16 PASS** (legacy session behavior undisturbed; evidence `artifacts/evidence/M0/ff13905c4e5949d19c1465ee14610d98/manifest.json`, gitignored) |
| `dotnet build tests/ContractTests -m:1` | 0 warnings / 0 errors (`TreatWarningsAsErrors` tree) |

## 4. Deployment-owner decision record (live route)

`integrations/t3/connect/README.md` records, per MILESTONE-4's requirement ("Record the
applicable deployment owner and endpoints"):

- **What upstream Connect provides** (identity, account-scoped discovery, linking, DPoP-bound
  credential minting, optional device approval, managed tunnels out of the data path, push
  registration, offline/reconnect semantics, environment ID stability).
- **Why the upstream-hosted route is unavailable to a custom client**: identity and relay URL
  are embedded at build time and point at upstream's Clerk realm / relay; only that realm's
  JWTs (audience `t3-code-relay`) are accepted there; the plan-cap link is WorkOS-based on
  T3 Chat's side.
- **Decision**: qualify the upstream Connect stack under the Custom Harness app's own
  configuration — our own identity realm (Clerk or equivalent: `t3-relay` JWT template with
  aud `t3-code-relay`, PKCE CLI client + device grant, SSO redirects `customharness://app/`
  and `clerk://com.customharness.mobile[.dev].callback` per N0's package identity), our own
  `infra/relay` deployment (`T3CODE_RELAY_URL`, `CLERK_SECRET_KEY` relay-only, Clerk
  `user.deleted` webhook + signing secret, `FCM_SERVICE_ACCOUNT` for P1), and the four client
  build env values (`T3CODE_CLERK_PUBLISHABLE_KEY`, `T3CODE_CLERK_JWT_TEMPLATE`,
  `T3CODE_CLERK_CLI_OAUTH_CLIENT_ID`, `T3CODE_RELAY_URL`). LAN/Tailscale pairing
  (`t3 up --lan` + `t3 pair`) is recorded as the relay-free fallback. Plan-cap note: free
  accounts link up to 3 hosts; our relay policy must state its own cap before E1 enrolls more.
- **Pairing flow for a fresh second device** (both routes), step-by-step, each step mapped to
  a registry operation.
- **Open items 1–5** (relay deployment, identity realm, FCM project, signed-in account,
  deployment-owner ledger entry) — exactly what P1/E1/M4-13 need to unblock the live journey.

## 5. Blockers & unblock criteria (live account journey, M4-13)

| # | Blocker | Unblock criteria |
|---|---|---|
| 1 | No relay deployment exists for a Custom Harness client; upstream's relay/identity realm rejects foreign clients by construction | Provision the `infra/relay` stage + identity realm per README §2; record the public `T3CODE_RELAY_URL` and the four client build env values in the ledger |
| 2 | No signed-in Z.ai/T3 account or enrolled host is authorized for a live probe (and none may be exercised without explicit user authorization) | User authorizes an account + host enrollment on a disposable workspace; enrollment then flows through this registry's semantics |
| 3 | FCM credential path for Android push (P1 dependency) | Project Firebase app for `com.customharness.mobile` (+`.dev`) with service-account JSON in relay `FCM_SERVICE_ACCOUNT` |
| 4 | Deployment owner unnamed | Integration owner records the operator of items 1–2 in `docs/checkpoints/M4-ASSIGNMENTS.md` |

Until unblocked: **M4-13's live row stays parked with the missing prerequisite recorded**;
H1's local qualification (registry + `--m4-environments`) is the binding enrollment-semantics
reference for C1/N1 (labels/discovery), B1 (thread state composes with environment
authorization), E1 (two-host pilot) and the future live driver work. Independent M4 work
continues.

## 6. Evidence index (relative to Git root)

- `src/Coordinator/M4/Environments/M4EnvironmentRegistry.cs` — registry + command gate
- `src/Coordinator/M4/Environments/M4EnvironmentRegistryModels.cs` — request/result records
- `tests/ContractTests/M4EnvironmentRegistryCheck.cs` — `--m4-environments` check (74 assertions)
- `tests/ContractTests/Program.cs` — minimal registration (only pre-existing file touched)
- `integrations/t3/connect/README.md` — deployment-owner decision record + live-route config
- Upstream provenance read-only at `F:\Harnesses\vendor\t3code` pin `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb`
