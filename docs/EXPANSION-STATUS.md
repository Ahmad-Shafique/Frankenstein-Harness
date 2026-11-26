# Expansion acceptance register

Milestone 1 is closed. Its [final acceptance decision](evidence/milestone-1/acceptance-31e22045771e404d9aac76201bfffb11.json) identifies the original package. This table is the source for F01–F12. Each acceptance covers the example in the [feature plan](CROSS-HARNESS-FEATURES.md). Individual checkpoints record additional capability and packaged UI work.

| ID and feature | Acceptance | Tested commit and clean receipt |
|---|---|---|
| [F01 Artifact steering](checkpoints/F01.md) | Accepted | [b0ba4cb](evidence/expansions/b0ba4cb-quick.json) |
| [F02 Tool permissions and attention](checkpoints/F02.md) | Accepted | [8b86fdc](evidence/expansions/8b86fdc-quick.json) |
| [F03 Bounded context and usage](checkpoints/F03.md) | Accepted | [53c7271](evidence/expansions/53c7271-quick.json) |
| [F04 Scoped undo and stale edits](checkpoints/F04.md) | Accepted | [2c6abcf](evidence/expansions/2c6abcf-quick.json) |
| [F05 Independent goal review](checkpoints/F05.md) | Accepted | [9b619d6](evidence/expansions/9b619d6-quick.json) |
| [F06 Workflow replay and schedules](checkpoints/F06.md) | Accepted | [2d2d2fd](evidence/expansions/2d2d2fd-quick.json) |
| [F07 Searchable sessions and proposals](checkpoints/F07.md) | Accepted | [dde4f5d](evidence/expansions/dde4f5d-quick.json) |
| [F08 Extensions and compatibility](checkpoints/F08.md) | Accepted | [dde4f5d](evidence/expansions/dde4f5d-quick.json) · [contract results](evidence/expansions/dde4f5d-contracts.log) |
| [F09 Execution isolation](checkpoints/F09.md) | Accepted | [e392c00](evidence/expansions/e392c00-f09-quick.json) · [live Docker engine](evidence/expansions/e392c00-f09-docker-engine.json) · [live contract](evidence/expansions/e392c00-f09-live-contracts.log) · [product build](evidence/expansions/e392c00-f09-live-product.json) · [backend-loss hold](evidence/expansions/e392c00-f09-backend-loss-product.json) · [sandbox contracts](evidence/expansions/e392c00-f09-sandbox-contracts.log) · [policy mutations](evidence/expansions/036bd0c-f09-mutations.json) |
| [F10 Browser and desktop assistance](checkpoints/F10.md) | Accepted | [1f9a300](evidence/expansions/1f9a300-quick.json) · [F10 outcome and interactive evidence](evidence/expansions/1f9a300-f10-outcome.json) |
| [F11 Headless and remote clients](checkpoints/F11.md) | Accepted | [3bfb859](evidence/expansions/3bfb859-quick.json) |
| [F12 Tool catalog discovery and diagnostics](checkpoints/F12.md) | Accepted | [12b7ae4](evidence/expansions/12b7ae4-quick.json) |

When accepting a row, update its checkpoint and table entry on the same branch and link the tested source and a portable receipt. Earlier dated scoreboards are history. Follow the [parallel handoff](PARALLEL-HANDOFF.md) for verification and integration.
