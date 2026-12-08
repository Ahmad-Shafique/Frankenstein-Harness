# T3 Connect qualification under the Frankenstein Harness app (card H1)

Decision record for account enrollment, host discovery, authorized reconnect and viewer
revocation for Milestone 4. Card **H1** owns this file. Sources studied read-only at the
vendor pin `9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb` (`F:\Harnesses\vendor\t3code`):

- `docs/internals/06_t3-connect.md` — relay architecture and trust boundaries
- `docs/internals/04_environment-auth.md` — environment-issued sessions, pairing, revocation
- `docs/internals/05_remote.md` — environment ID stability, peer links, routes as hints
- `docs/internals/09_connection-runtime.md` + `apps/server/src/environment/staleWhileRevalidate.ts`
- `apps/server/src/environment/ServerEnvironment.ts`, `ServerEnvironmentLabel.ts`
- `docs/operations/02_connect-setup.md`, `infra/relay/README.md`, `docs/user/remote-access.md`

Consumers: **P1** (push registration needs the relay deployment record), **E1** (cross-device
pilot), **M4-13 / M4-14** (second-device live journey). Contract: **M4/1**
(manifest SHA `ab5716fd76db2329be1ebeb5c21130cadfe1dde0915f74a19eb0c6534c500581`).

## 1. What upstream T3 Connect provides

| Capability | Upstream mechanism | Where |
|---|---|---|
| Cloud identity | Clerk sessions (interactive clients use session-template JWTs; headless CLI uses a public PKCE OAuth client + device authorization grant) | `06_t3-connect.md` "OAuth traps" |
| Account-scoped host discovery | The relay lists linked environments and registered devices for an account | `infra/relay/README.md` "Responsibilities" |
| Environment linking | Relay links an environment to a cloud account; an active environment ID cannot be re-linked under a different key until unlinked | `06_t3-connect.md` anti-hijack |
| Client credential minting | DPoP-bound one-time bootstrap credentials minted by the environment, redeemed directly for an environment session; the relay never sees session tokens | `06_t3-connect.md` "trusted broker" |
| Optional device approval | `requireConnectDeviceApproval`: a new device's DPoP key cannot mint spendable credentials until someone with `access:write` approves the key; revoking the key revokes its sessions | `06_t3-connect.md`, `remote-access.md` (10-minute code) |
| Managed tunnels | Cloudflare managed endpoints; the relay is NOT in the data path for normal HTTP/WebSocket traffic | `06_t3-connect.md` |
| Push registration | Relay stores FCM/APNs tokens + notification preferences per device (`RelayDeviceRegistrationRequest`) | `packages/contracts/src/relay.ts` (see N0 `NOTIFICATIONS.md`) |
| Offline/reconnect semantics | One connection owner per environment; involuntary disconnect keeps registration + cached projections; explicit removal clears credentials; cached state never implies a live connection | `09_connection-runtime.md`, `staleWhileRevalidate.ts` |
| Environment identity | Host-persisted environment ID, stable across restarts and endpoint changes; label resolved from the OS (override > computer name > hostname > cwd base name) is display-only | `ServerEnvironment.ts`, `ServerEnvironmentLabel.ts` |

## 2. Deployment-owner decision

**Decision: Frankenstein Harness qualifies the upstream Connect stack under its own configuration.**
The live upstream-hosted route is not available to a custom client:

- Clients embed identity at **build time**: `T3CODE_CLERK_PUBLISHABLE_KEY`,
  `T3CODE_CLERK_JWT_TEMPLATE`, `T3CODE_CLERK_CLI_OAUTH_CLIENT_ID`, `T3CODE_RELAY_URL`
  (`docs/operations/02_connect-setup.md`). These point at upstream's Clerk realm
  (`clerk.t3.codes`) and upstream's relay; only JWTs minted by that Clerk realm with
  audience `t3-code-relay` are accepted by that relay. A third-party client cannot mint
  them, and no upstream service is authorized to accept ours.
- The plan-cap link is WorkOS-based on T3 Chat's side ("T3 Chat plan cap link",
  `06_t3-connect.md`) — again an external deployment.

Consequently the applicable deployment owner is **the Frankenstein Harness project itself** until
a live deployment owner is named in the assignment ledger. What we run, per upstream's
`02_connect-setup.md`:

| Component | What must be provisioned | Owner / status |
|---|---|---|
| Identity realm | One Clerk instance (or an equivalent OIDC provider adapted at the relay boundary): publishable key; JWT template **`t3-relay`** with `{ "aud": "t3-code-relay" }`; public OAuth app (PKCE, redirect `http://127.0.0.1:34338/callback`, **device authorization grant enabled**, scopes `openid profile email offline_access`) | H1 record; provisioning open |
| Desktop/Android SSO redirects | Native API enabled; desktop redirect allowlist `customharness://app/` (+ dev variant), mobile SSO callbacks `clerk://com.frankensteinharness.mobile.callback` and `clerk://com.frankensteinharness.mobile.dev.callback` (package identity per N0 `APP-IDENTITY.md`) | H1 + N0 |
| Relay deployment | `infra/relay` stack (Cloudflare Worker via Alchemy): `T3CODE_RELAY_URL=https://relay.<project-domain>`, `CLERK_SECRET_KEY` (relay-only), `CLERK_JWT_AUDIENCE=t3-code-relay`, Clerk `user.deleted` webhook at `https://<relay>/v1/webhooks/clerk` + `CLERK_WEBHOOK_SIGNING_SECRET`, `FCM_SERVICE_ACCOUNT` service-account JSON (P1), `APNS_ENABLED=false` for an Android-only stage | Open — blocks P1/E1/M4-13 live checks |
| Client build env | `T3CODE_CLERK_PUBLISHABLE_KEY`, `T3CODE_CLERK_JWT_TEMPLATE`, `T3CODE_CLERK_CLI_OAUTH_CLIENT_ID`, `T3CODE_RELAY_URL` embedded in the project builds; N0's `extra.relay.url` / `extra.clerk.*` config overlay reads the same values | C1/N1 consume; H1 records |
| Host enrollment | Host-side: desktop **Settings → Sharing & access** sign-in + **T3 Connect** on (or background service for unattended), CLI `t3 up --connect`; optional **Require approval for new devices** | Host coordinator + this registry |
| Plan-cap note | Free accounts link up to **3 host machines**; a paid T3 Chat link raises it (10 Pro / 100 Premier). If E1 enrolls more hosts, our own relay policy must state its cap explicitly | H1 record |

**LAN/Tailscale alternative (no relay, no identity realm).** Upstream also pairs directly:
host `t3 up --lan` (or desktop Network access) + `t3 pair` one-time pairing link
(`t3code://pair` → our `customharness://pair`); sessions unused for 30 days must re-pair;
Tailscale HTTPS is a supported transport. This is the fallback if a relay deployment stays
unprovisioned: account-based discovery then degrades to per-host pairing, which M4-13's
"discover an enrolled host" journey would exercise through this registry's host-local
enrollment instead of a relay listing.

## 3. What our local qualification owns

The coordinator-side registry `src/Coordinator/M4/Environments/` implements the
environment-auth semantics locally against contract **M4/1**, so every downstream card can
bind real enrollment semantics without a live relay:

| Registry behavior (check `--m4-environments`) | Upstream semantics it adapts |
|---|---|
| `EnrollHost` idempotent on the durable host-persisted `environmentId`; a different enrollment key is refused with `enrollment_conflict` | `ServerEnvironment.ts` (ID persisted host-side, stable across restarts); `06_t3-connect.md` anti-hijack |
| Raw host enrollment secret / viewer token returned **only in the creation response**; stored hashed; listings expose metadata only | `04_environment-auth.md` "No recoverable secrets in read models" |
| Viewer registration with optional owner approval (10-minute unambiguous code; wrong/expired refused) | `requireConnectDeviceApproval` + `remote-access.md` approve-code flow |
| `RevokeViewer` cuts event + command access at once, other devices unaffected; re-pairing requires a fresh grant; old token stays revoked | `04_environment-auth.md` (revocation not capped by caller scopes; revocable sessions never self-renew), `remote-access.md` "Revoke devices anytime" |
| Account isolation: discovery lists only the requesting account's hosts; foreign account gets an empty listing / `account_mismatch` on any host-scoped read or command | MILESTONE-4 "An unauthorized account cannot discover the host's threads"; M4/1 `denied` fixtures |
| `RenameHost` updates `friendlyName`/display label only; binding, viewer grants and settled receipts untouched; duplicate friendly names get the non-secret M4/1 suffix (explicit disambiguator, else last 4 of `environmentId`) stable across renames | `ServerEnvironmentLabel.ts` (label ≠ identity); M4/1 identifiers fixtures `stale`/`duplicate`; K0 open question answered (default kept, explicit set allowed) |
| Offline transition keeps the registration, `LastConfirmedAt` and readable cached projections; only confirmed host evidence (`MarkHostOnline` heartbeat / re-enrollment) advances `LastConfirmedAt` | `09_connection-runtime.md` + `staleWhileRevalidate.ts` (cached projections readable offline, never implying live) |
| Live commands from remote viewers refused while offline with `rejected_unavailable` / `host_offline` + draft retained; denial receipts never settle (retryable, commandId not consumed); host-local coordinator keeps executing; dedupe of settled receipts runs before the connectivity gate | MILESTONE-4 "Disable commands that require a live host, retain the draft"; M4/1 idempotency schema |
| Command gate keyed by `commandId` per the M4/1 idempotency schema (same receiptId, `replayed`, no second effect; `contract_version_mismatch` fail-closed on foreign versions) | M4/1 `idempotency` fixtures + `EvaluateCommandIdempotency` |

Cursor replay (reconnect replays exactly the missing sequences, zero duplicates) remains the
M4/1 evaluator's job and is composed with registry-authorized actors in the check.

## 4. Pairing flow for a fresh second device

**A. With a relay deployment (the M4-13 route once provisioned):**

1. Host enrolls: sign in on the host (desktop Sharing & access or `t3 up --connect`); the
   host registers its durable `environmentId` + friendly label with the relay — registry
   equivalent `EnrollHost` (host-issued access; secret hashed, never re-served).
2. Second device signs in to the **same account** and lists environments (relay listing;
   registry equivalent `ListHosts(accountId)` — account isolation enforced).
3. If the host requires approval, the device presents a short code valid 10 minutes and an
   existing device approves (`t3 auth connect-device approve <code>` / Sharing & access);
   registry equivalent `RegisterViewer` → `pending_approval` + code → `ApproveViewer`.
4. The device mints a DPoP-bound bootstrap credential via the relay and redeems it with the
   environment for a scoped environment session (narrowing only); registry equivalent:
   minted viewer token, creation-only response.
5. Reconnect: one connection owner per environment; replay from the last applied cursor via
   the M4/1 cursor contract (zero duplicates); offline hosts keep registration,
   `LastConfirmedAt` and cached projections until the host returns.
6. Revocation: Sharing & access (or `t3 auth connect-device revoke`) cuts the device's
   sessions at once; other devices unaffected; registry equivalent `RevokeViewer`.

**B. Direct LAN/Tailscale pairing (relay-free fallback):**

1. Host: `t3 up --lan` (background service) or desktop **Settings → Sharing & access →
   Network access**, then `t3 pair` → one-time pairing URL (`customharness://pair`).
2. Second device opens the pairing link and exchanges it for a scoped session; the raw
   pairing credential behaves like the creation-only viewer token above.
3. Discovery is per-host (no account listing); sessions unused 30 days must re-pair.

Treat pairing URLs, codes and relay tokens as passwords: never in logs, receipts or
screenshots (upstream's own rule, `remote-access.md`).

## 5. Open items blocking the live account journey (M4-13 / E1 / P1)

| # | Item | Unblock |
|---|---|---|
| 1 | Relay deployment (`infra/relay` stage) with its public `T3CODE_RELAY_URL` | Provision the Cloudflare/Alchemy stack and record the URL here + in the ledger |
| 2 | Identity realm config (Clerk instance, `t3-relay` JWT template, PKCE CLI client id, device-grant enabled, SSO redirect allowlists for `customharness://` and `clerk://com.frankensteinharness.mobile*`) | Create the realm, record the four client build env values |
| 3 | FCM project for `com.frankensteinharness.mobile` (+ `.dev`) with service-account JSON in relay `FCM_SERVICE_ACCOUNT` | P1 prerequisite (N0 `NOTIFICATIONS.md` §3) |
| 4 | A signed-in account + enrolled host for the live probe | User authorization (no credentials are held by this card) |
| 5 | Deployment-owner entry in the assignment ledger naming who operates 1–3 | Integration owner |

Until items 1–2 exist, H1's local qualification (registry + `--m4-environments` check) is
the binding reference for enrollment semantics, and M4-13's live row stays parked on the
exact service configuration recorded in §2.
