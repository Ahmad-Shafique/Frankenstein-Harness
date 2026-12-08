# D2/01 Claude Code recovery checkpoint

On 4 December 2026 the process editor captured the D2 owner's in-progress adapter in an isolated clone. The original claim and worktree remain with the assigned worker. This checkpoint proves source recovery and parsing. The native driver journey still needs behavioral evidence.

| Item | Recorded value |
|---|---|
| Contract and ownership | M4/1, D2/01, `integrations/t3/drivers/claude/` |
| Required ancestor on main | `65bcee51efc7bc128592142e4cfaa38d61a3db87` |
| Worker branch at capture | `m4/D2-01` at `3e462a53b29b4c588a9aa58e99c79a520a8943f2` |
| Portable snapshot | The 16,202-byte bundle (SHA-256 `ab1ce89ca199cb0227b91c3697778f944c058ac60fa8f8eeb8402b7df6767f01`) was removed from Git under the evidence policy. Its ref was `refs/heads/checkpoint/D2-01-r7`, commit `e018c5792ce3fbbe5a32692bc96c53382c9b1dfc`. |
| Bundle SHA-256 | `ab1ce89ca199cb0227b91c3697778f944c058ac60fa8f8eeb8402b7df6767f01` |

## Restore

From a clone containing the required ancestor and this receipt, run the following. Choose an unused worktree path. Reconcile the live claim with the integration owner before resuming edits.

```powershell
$bundle = Join-Path $env:TEMP 'frankenstein-harness-D2-recovery.bundle'
Get-FileHash -Algorithm SHA256 -LiteralPath $bundle
git bundle verify $bundle
git bundle unbundle $bundle
git worktree add --detach ../m4-D2-recovery-r7 e018c5792ce3fbbe5a32692bc96c53382c9b1dfc
```

The restore drill started with main's history in an independent repository, imported the bundle and checked out the recovered commit. All five Git blob IDs matched the original worker sources after Git line-ending normalization. The three committed files were `contract.ts`, `mapping.ts` and `native-ids.ts`. The two previously untracked files were `driver.ts` (blob `1e0d52e72210939f44c4fab12dd4c4dbc298b8cd`) and `transport.ts` (blob `c5ddb9372e1a8e8f5d986e49d24f3c67c7f2c196`). Both untracked paths remained in the original worktree after capture.

## Last check and next action

In the restored worktree, Node 26.13.1 stripped TypeScript and parsed both recovered modules without loading a provider or executing their contents. Both passed. Plain `node --check` rejected TypeScript type syntax on this installation. Use the following from the recovered root to reproduce the successful syntax check with Node 26.13.1.

```powershell
@'
import {readFileSync} from 'node:fs';
import {stripTypeScriptTypes} from 'node:module';
import {SourceTextModule} from 'node:vm';
for (const name of ['driver', 'transport']) {
  const source = readFileSync('integrations/t3/drivers/claude/src/' + name + '.ts', 'utf8');
  new SourceTextModule(stripTypeScriptTypes(source));
  console.log(name + ': TypeScript parse passed');
}
'@ | & 'F:/Tools/node/node.exe' --disable-warning=ExperimentalWarning --experimental-vm-modules --input-type=module
```

The first unfinished check is the offline Claude driver journey. Use the scripted transport in `transport.ts` to exercise start, submit and resume, then assert the native binding survives and a permission request returns to the originating thread. Record the test command and receipt. The live Claude Code session, permission response and resume require an authenticated native route. The [assignment ledger](../../../../checkpoints/M4-ASSIGNMENTS.md#next-review) owns follow-up.
