# Build state

Windows M4 passed on f1b7277b255d52a06f4f487093d5f5198bbbb002. Import-first crash recovery retained the original exporter and importer commits without repeating model turns or tool effects. See docs/checkpoints/M4.md. No verification process is in flight.

## Resume release work

Pin recorded worker candidates in Git until publication or terminal cleanup. Validate ownership and expected revision before deleting a pin. Exercise recovery after the worker worktree is removed and the repository prunes unreachable objects. Track remaining release requirements in docs/RELEASE-STATUS.md.
