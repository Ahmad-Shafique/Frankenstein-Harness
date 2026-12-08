# Role selection and host capabilities

## Repository binding and generic resolver

The recorded build binding is planning with `gpt-6.2-sol` / `high` and execution with `gpt-6-luna` / `xhigh`. The helper [`scripts/roles.py`](../scripts/roles.py) is a generic resolver for a separately authorized catalog; it selects by catalog ranking and effort labels but cannot identify or verify those pinned model IDs. Do not treat its generic `highest`/`medium` defaults as a replacement for the recorded binding. Confirm the actual host session by readback before dispatch.

## Bind roles to the installed host

Use the user's authorized providers, accounts, budgets and data boundaries. This skill's standing bindings are pinned: planning roles use `gpt-6.2-sol` with native effort ID `high`; execution roles use `gpt-6-luna` with native effort ID `xhigh`. Verify availability in the live host catalog and entitlement, then verify the actual session against the pin. Do not rank, alias, or silently substitute another model or effort. If a pin is unavailable or cannot be read back, hold the role and report the missing capability; change it only after an explicit user decision.

| Role | Model | Effort |
| --- | --- | --- |
| Initial owner strategist | `gpt-6.2-sol` | `high` |
| Scheduled or direct strategy review | `gpt-6.2-sol` | `high` |
| Launcher and integrator | `gpt-6-luna` | `xhigh` |
| Executor | `gpt-6-luna` | `xhigh` |

Recheck availability and the exact native IDs on resume or provider change. Record the source and date of the host catalog and entitlement check. Persist the effective binding by role and executor group. A difficult or high-risk slice does not authorize an effort or model substitution; hold it for an explicit exception or another already authorized group with the same capacity limits.

## Effort translation

Use provider-native IDs. The pinned values `high` and `xhigh` must be read back exactly; an alias, nearest level or fixed setting does not satisfy this policy. For a separately authorized binding, order provider-native levels by actual effort, lowest first. With three levels, medium is the second. Otherwise use named medium/high or documented equivalents. For an unlabeled ordered scale, use its middle level, the upper middle for an even count, and the next higher level for high if available. With only low/high, choose high as the closest available level and disclose the approximation. On a single fixed setting, record `fixed` with its actual ID and disclose that roles cannot vary effort. Never describe a fixed or unsupported level as a verified pinned effort. If a required exact binding is unavailable, hold that role for an explicit exception or a compatible host. Unknown metadata is different from a documented fixed setting.

The optional [resolver](../scripts/roles.py) applies the generic rules to a catalog you have verified. Exclude off, disabled and automatic modes from the ordered list of effort levels. The resolver preserves the exact native spelling. It cannot discover entitlements, enforce these pinned bindings or authenticate a session. Use separate catalogs for groups with different eligibility. An empty workhorse list suffices for plan only. Use explicit `medium` and `high` keys on a model only for a separately authorized generic binding.

```json
{
  "planners_best_first": [{"id":"provider/strong","levels":["low","medium","high","max"]}],
  "workhorses_lowest_first": [{"id":"provider/small","levels":["light","normal","deep"]}]
}
```

```text
python roles.py catalog.json --executor high
```

## Verify the acting session

Record provider, host, exact model ID, actual native effort ID, role, native session ID and readback source. Use host-native readback of the active session or a successful explicit creation/reassignment receipt followed by a readback that confirms the same active session and applied settings. Match the session identity as well as `gpt-6.2-sol` / `high` for planning or `gpt-6-luna` / `xhigh` for execution. A prompt, title, default, requested setting or self-report does not verify a binding. If any field mismatches, hold that role and repair the configuration. Reuse an existing owner, job or worker only after matching identity and assignment.

For scheduled builds, the native startup receipts are the strategist-job and launcher-job readbacks described in [job setup](supervision.md#job-setup). Both must match the pinned model and effort as well as their build, project, role prompt, cadence and active state before `start` or the first real dispatch. For executor work, the launcher must separately match the actual session readback to the claim, then confirm objective activation and a matching coordinator `check` before implementation. A missing or uncertain receipt blocks dispatch; never infer a successful startup from a sent request.

| Capability | Use the host's supported operation |
| --- | --- |
| Session creation or reassignment | Supply explicit binding, role, project, claim key and brief. Save host and returned session or pending setup ID. Reconcile by key before retrying. |
| Persistent objectives | Use native goals if available. Use literal `/goal` only where supported. Otherwise keep a durable objective and activation receipt and drive continuation from the launcher. |
| Scheduler | Use standalone jobs with saved binding, project, cadence, readback and pause. An authorized external scheduler may provide the same contract. If unavailable, report the gap and offer direct mode. Never assert a schedule exists without readback. |
| Cross-host operations | Send requests through the designated coordinator. Keep SQLite on its local filesystem. Use session-scoped authority or OS permissions to deny workers writes to the ledger, target and coordinator Git directory. |
| Single-session host | For direct work, switch roles with readback, reserve and count the executor, use an isolated checkout, then return to coordinator duties. If binding changes or isolation are unavailable, record the limitation and use an eligible host. |

A host's rules for chat creation, goals, delegated work and external actions still apply. In Codex, use the available project, automation and agent tools within their granted scope. Other hosts do not need Codex tools, chat storage, a slash command, or a specific model family.
