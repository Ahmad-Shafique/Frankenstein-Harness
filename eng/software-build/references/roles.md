# Role selection and host capabilities

## Bind roles to the installed host

Use the user's authorized providers, accounts, budgets and data boundaries. Inspect the live host catalog, entitlement, supported reasoning levels and explicit user preferences. Record the source and date of the ranking. Prefer a documented capability ranking for planning and coding, or relevant comparative project evaluations. If there is no clear winner, record the evidence and tie-breaker. Never infer capability from a name, alphabetical order, price alone or the current default.

| Role | Model | Effort |
| --- | --- | --- |
| Initial owner strategist | Strongest available authorized planning model | Highest supported level, including levels above high |
| Scheduled or direct strategy review | Same strongest planning tier | Medium |
| Launcher and integrator | Lowest workhorse tier that supports coordination, tools and review | Medium by default |
| Executor | Lowest workhorse tier in the assigned group that can implement and test the slice | Medium for routine work, high for complex or high-risk work |

Rank only models that have the needed context, tools and demonstrated capabilities. Exclude tiny or specialist models unable to do the work. For comparable workhorses, prefer the cheaper tier. Recheck availability on resume or a provider change. Preserve user-pinned limits and obtain a decision for a material change to an agreed binding. Persist the effective binding by role and executor group. If a high-effort slice needs a different binding, drain the group before reconfiguring it, or use an already authorized group under the same capacity limits.

## Effort translation

Use provider-native IDs. Order levels by actual effort, lowest first. With three levels, medium is the second. Otherwise use named medium/high or the host's documented equivalents. For an unlabeled ordered scale, use its middle level, the upper middle for an even count, and the next higher level for high if available. With only low/high, choose high as the closest available level and disclose the approximation. On a single fixed setting, record `fixed` with its actual ID and disclose that roles cannot vary effort. Prefer a host that supports the requested distinctions. Never describe a fixed or unsupported level as verified medium. If a required exact binding is unavailable, hold that role for an explicit exception or a compatible host. Unknown metadata is different from a documented fixed setting.

The optional [resolver](../scripts/roles.py) applies these rules to a catalog you have verified and ranked. Exclude off, disabled and automatic modes from the ordered list of effort levels. The resolver preserves the exact native spelling. It cannot discover entitlements or authenticate a session. Use separate catalogs for groups with different eligibility. An empty workhorse list suffices for plan only. Use explicit `medium` and `high` keys on a model for documented aliases.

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

Record provider, host, model ID, actual effort, role, session ID and readback source. Use current trusted runtime metadata or a successful explicit creation receipt identifying this session and its applied settings. Check actual settings again when available. A prompt, title, default or self-report does not verify a binding. If mismatched, hold that role and repair the configuration. Reuse an existing owner, job or worker only after matching identity and assignment.

| Capability | Use the host's supported operation |
| --- | --- |
| Session creation or reassignment | Supply explicit binding, role, project, claim key and brief. Save host and returned session or pending setup ID. Reconcile by key before retrying. |
| Persistent objectives | Use native goals if available. Use literal `/goal` only where supported. Otherwise keep a durable objective and activation receipt and drive continuation from the launcher. |
| Scheduler | Use standalone jobs with saved binding, project, cadence, readback and pause. An authorized external scheduler may provide the same contract. If unavailable, report the gap and offer direct mode. Never assert a schedule exists without readback. |
| Cross-host operations | Send requests through the designated coordinator. Keep SQLite on its local filesystem. Use session-scoped authority or OS permissions to deny workers writes to the ledger, target and coordinator Git directory. |
| Single-session host | For direct work, switch roles with readback, reserve and count the executor, use an isolated checkout, then return to coordinator duties. If binding changes or isolation are unavailable, record the limitation and use an eligible host. |

A host's rules for chat creation, goals, delegated work and external actions still apply. In Codex, use the available project, automation and agent tools within their granted scope. Other hosts do not need Codex tools, chat storage, a slash command, or a specific model family.
