# Desktop UI browser tests

The browser tests use the shared `browser-test-support.mjs` helper. An explicit
`C1_BROWSER_PATH` selects Chromium, Chrome, or Edge; otherwise the helper looks
on `PATH`, then checks standard Windows install roots from environment
variables. `C1_BROWSER_NO_SANDBOX=1` enables the Linux container launch flags.
`eng/verify-all.sh` discovers a browser and supplies the isolated environment.

Captures go beneath a unique suite/run directory under `C1_CAPTURE_DIR`. When
it is unset, the helper creates a unique OS-temp root. To keep captures, set
`C1_CAPTURE_DIR` to an external directory before running a test. Explicit
captures are preserved. The helper resolves symlinked ancestors and refuses
`docs/evidence/**` and tracked checkout paths; ignored `artifacts/` and external
directories are allowed. Browser profiles remain separate disposable temp
directories.

Run all desktop UI tests from the repository root with:

```bash
node --test --test-isolation=none integrations/t3/desktop-ui/tests/*.test.mjs
```

The isolation flag is needed by the pinned Node runtime so every test file's
test cases execute. `focus-colors.test.mjs` is static and needs neither browser
nor capture output. `browser-test-support.test.mjs` covers automatic and
explicit capture roots, direct and symlinked evidence rejection, executable
overrides, and paths containing spaces.
