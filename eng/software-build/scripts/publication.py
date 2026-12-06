"""Check evidence and materialize an accepted tip in the coordinator's Git repository."""

import hashlib
import json
import os
import re
import subprocess
from pathlib import Path


def require(condition, message):
    if not condition:
        raise ValueError(message)


def label(value):
    require(isinstance(value, str) and value.strip() == value and value,
            "Expected a nonempty string without surrounding whitespace")
    return value


def record(path):
    path = Path(path).resolve(strict=True)
    require(path.is_file(), f"Expected a file at {path}")
    data = path.read_bytes()
    payload = json.loads(data.decode("utf-8-sig"))
    require(isinstance(payload, dict), f"Expected a JSON object in {path}")
    return {"path": str(path), "sha256": hashlib.sha256(data).hexdigest(), "body": payload}


def git(repo, *args):
    env = {k: v for k, v in os.environ.items() if not k.startswith("GIT_")}
    env["GIT_NO_REPLACE_OBJECTS"] = "1"
    result = subprocess.run(
        ["git", "-C", str(repo), *args],
        env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=20)
    require(result.returncode == 0,
            f"Git {args[0]} failed: {result.stderr.decode('utf-8', 'replace').strip()}")
    return result.stdout.decode("utf-8", "surrogateescape").rstrip("\r\n")


def commit(repo, oid):
    require(re.fullmatch(r"(?:[0-9a-f]{40}|[0-9a-f]{64})", label(oid)),
            "Expected a full Git object ID")
    require(git(repo, "cat-file", "-t", oid) == "commit", "Expected a commit")
    return oid


def branch_tip(repo, ref):
    require(ref.startswith("refs/heads/"), "Use a dedicated local integration branch")
    git(repo, "check-ref-format", ref)
    branches = git(repo, "worktree", "list", "--porcelain").splitlines()
    require("branch " + ref not in branches, "Integration branch is checked out")
    lines = git(repo, "for-each-ref", "--format=%(refname) %(objectname) %(symref)",
                "--", ref).splitlines()
    for line in lines:
        fields = line.split()
        if fields[0] == ref and len(fields) == 2:
            return commit(repo, fields[1])
    raise ValueError("Missing or symbolic integration branch")


def verify_checks(checks, expected, directory):
    require(isinstance(checks, dict) and set(checks) == set(expected),
            "Check IDs must match every assigned criterion exactly")
    for name, item in checks.items():
        require(item["command"] == expected[name], f"Wrong command for {name}")
        require(type(item["exit"]) is int and item["exit"] == 0, f"Failed check {name}")
        relative = Path(label(item["file"]))
        require(not relative.anchor, "Use portable evidence paths")
        path = (directory / relative).resolve(strict=True)
        require(path.is_relative_to(directory) and path.is_file() and path.stat().st_size,
                f"Expected nonempty evidence under the receipt directory for {name}")
        with path.open("rb") as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        require(digest == item["sha256"], f"Evidence changed for {name}")


def verify_final(build, evidence):
    body = evidence["body"]
    register = label(body["register"])
    obj = build["tip"] + ":" + register
    require(git(build["repo"], "cat-file", "-t", obj) == "blob"
            and int(git(build["repo"], "cat-file", "-s", obj)) > 0,
            "Missing or empty tracked acceptance register")
    proof = body["qualification"]
    verify_checks({"qualification": proof}, {"qualification": label(proof["command"])},
                  Path(evidence["path"]).parent)


def verify_receipt(build, row, spec, evidence):
    body = evidence["body"]
    for key in ("host", "thread", "model", "effort", "base"):
        require(body[key] == row[key], f"Mismatched {key}")
    require(body["activated"] is True and body["clean"] is True,
            "Verify objective activation and clean tested revisions")
    repo = build["repo"]
    tip = build["tip"]
    require(body["previous"] == tip == branch_tip(repo, build["ref"]),
            "Target moved or needs sync. Rebuild and retest against the current tip.")
    worker = commit(repo, body["worker_commit"])
    candidate = commit(repo, body["candidate"])
    require(worker != row["base"] and candidate != tip, "Expected new commits")
    for old, new in ((row["base"], worker), (worker, candidate), (tip, candidate)):
        git(repo, "merge-base", "--is-ancestor", old, new)
    directory = Path(evidence["path"]).parent
    for stage in ("worker", "integration"):
        verify_checks(body[stage], spec[stage], directory)
    return candidate


def pin(repo, oid):
    # A crash before SQLite commits can leave an unaccepted, harmless Git object pin.
    ref = "refs/software-build/objects/" + oid
    if git(repo, "for-each-ref", "--format=%(objectname)", ref) != oid:
        git(repo, "update-ref", "--no-deref", ref, oid, "0" * len(oid))


def sync(build):
    repo, ref, tip = build["repo"], build["ref"], build["tip"]
    observed = branch_tip(repo, ref)
    if observed != tip:
        require(observed == build["mirrored"], "Branch moved outside the coordinator")
        git(repo, "update-ref", "--no-deref", ref, tip, observed)
    require(branch_tip(repo, ref) == tip, "Branch update needs reconciliation")
