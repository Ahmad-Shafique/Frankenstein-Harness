# S06 · Native Docker Desktop live readiness addendum · attempt 3 · verified

| Field | Recorded value |
|---|---|
| Slice / acceptance | **S06 / M3-06** (native host Docker Desktop addendum to [attempt 1](attempt-1.md) and [attempt 2](attempt-2.md)). Plan revision **M3-plan-r3**. |
| Tested revision & package | Tested source **`5dc5c20c0d20aa049de4cf074dcab670e02634b7`**; unpacked packaged `Start-Harness.ps1` + `Coordinator.exe` from `artifacts/evidence/M5/25be73d52aed462da8652b78eca03829/CustomHarness-0.1.0-preview.1-windows.zip` (SHA-256 `A0022B8037D792222DDEA11C03308525A05FB228D01FD3F6597FA48E4CA7FBC4`). |
| Host engine | Native **Docker Desktop 4.100.1** (Docker Engine `29.9.3`, `OS/Arch: linux/amd64`, context `desktop-linux`, WSL `3.0.5.0`, kernel `6.18.58.1-1`), queried via `F:\Tools\docker\docker\docker.exe` with no `DOCKER_HOST` override. |
| Observed | Packaged coordinator `/doctor` under identity `Daemon@DESKTOP-PGQ043A` returned `docker.Ready = True` (`the Linux engine answered the version and OS query`), `pipe.Ready = True` (`disposable pipe round trip`), and `BlockedQualification = null`. Redacted JSON saved at `artifacts/evidence/manual/s06-native-docker/native-docker-doctor.json`. |
| Status | Confirms M3-06 sign-off against both the non-elevated `F:\Tools` QEMU Linux engine ([attempt 2](attempt-2.md)) and native Windows Docker Desktop `4.100.1` (`29.9.3`). |
