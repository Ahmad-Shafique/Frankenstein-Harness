# M4 contract tests

This net9.0 xUnit project links the same four framework-neutral M4 scenario sources used by `tests/ContractTests`. The existing CLI flags and their positional overrides remain the fast-gate interface. xUnit Facts split manifest/schema verification, each M4 area, thread lifecycle and race cases, reading/recovery cases, and environment registry behavior into independently discoverable scenarios. The applicable K0 vector families are theories keyed by fixture case name. Each case owns a unique temp directory and removes it when disposed.

The project adds only `Microsoft.NET.Test.Sdk`, `xunit`, and `xunit.runner.visualstudio` direct test packages. The remaining 500-plus legacy checks stay on the CLI runner for a later migration wave.
