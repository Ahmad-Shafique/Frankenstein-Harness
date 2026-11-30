namespace Harness.Core;

/// <summary>
/// Per-task environment readiness schema (S06). One doctor report probes every planned task's
/// prerequisites under the coordinator's identity using harmless operations only (a Docker engine
/// query or a disposable local named-pipe round trip); it never installs, configures, or changes
/// host state. Probe details are curated phrases, so receipts carry no credential material or host
/// paths. A failed required-isolation probe holds only its own task and names the retry condition.
/// </summary>
public sealed record ReadinessProbeResult(string Target, string Prerequisite, string Probe, string Identity,
    DateTimeOffset ProbedAt, bool Ready, string Detail, string? Remediation = null);

/// <summary>The complete doctor result: per-task probe rows, which targets are held or runnable,
/// and the recorded blocked qualification when a probe failed for a reason the probe cannot repair
/// itself (for example Docker Desktop is not running).</summary>
public sealed record ReadinessReport(string Identity, ReadinessProbeResult[] Probes, string[] Holds,
    string[] Runnable, string? BlockedQualification);
