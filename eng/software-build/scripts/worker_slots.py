"""Build coordinator for one OS account. Python 3.11+ and local Git."""

import argparse
import json
import sqlite3
import subprocess
import sys
import time
import uuid
from contextlib import closing
from pathlib import Path

from build_state import SCHEMA, check_lease, control, create, one, pool_limit, snapshot
from publication import branch_tip, label, pin, record, require, verify_receipt


AUTHORITY = Path.home() / ".software-build" / "coordinator.sqlite3"
READ = {"status", "show", "check"}
TOKEN_ACTIONS = {"bind", "pending", "finish", "check", "fence"}


def arguments(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--db", type=Path, default=AUTHORITY,
                        help="assert coordinator path, or inspect another ledger with status")
    parser.add_argument("--lease", help="token from lock, required for supervised mutations")
    commands = parser.add_subparsers(dest="command", required=True)

    def command(name, *fields):
        sub = commands.add_parser(name)
        for field in fields:
            sub.add_argument(field)
        return sub

    command("init")
    status = command("status")
    status.add_argument("build", nargs="?")
    status.add_argument("--history", action="store_true")
    command("show", "build", "revision")
    new = command("create", "build")
    new.add_argument("repo", type=Path)
    new.add_argument("ref")
    new.add_argument("mode", choices=("scheduled", "direct"))
    for cmd in ("lock", "renew"):
        sub = command(cmd, "build")
        if cmd == "lock":
            sub.add_argument("holder")
        sub.add_argument("--seconds", default=300, type=int)
    for cmd in ("unlock", "pause", "sync"):
        command(cmd, "build")
    for cmd in ("start", "resume"):
        sub = command(cmd, "build")
        sub.add_argument("--strategist")
        sub.add_argument("--launcher")
        if cmd == "resume":
            sub.add_argument("--manifest", type=Path, help="apply changed terms before restoring grants")
    for cmd in ("close", "complete"):
        command(cmd, "build", "receipt")
    command("plan", "build").add_argument("manifest", type=Path)
    command("pool", "pool", "cap").add_argument("version", type=int)
    command("staff", "build", "ai", "pool", "model", "effort").add_argument(
        "--target", type=int, default=2)
    sub = command("claim", "build", "task", "revision", "ai", "host")
    sub.add_argument("--thread", help="reserve a specific existing session for reuse")
    sub.add_argument("--timeout", type=int, default=3600, help="startup window in seconds")
    command("pending", "token", "client")
    command("bind", "token", "host", "thread", "model", "effort")
    command("check", "token", "host", "thread")
    command("fence", "token", "reason")
    finish = command("finish", "token")
    finish.add_argument("outcome", choices=("done", "released", "abandoned"))
    finish.add_argument("receipt")
    return parser.parse_args(argv)


def rows(db, table, build, column="build", extra=""):
    where = "1" if build is None else column + "=?"
    records = db.execute(f"SELECT * FROM {table} WHERE {where} {extra}",
                         () if build is None else (build,))
    for row in records:
        item = dict(row)
        item.pop("lease", None)
        yield item


def status(db, a, version):
    legacy = version < 3
    column = "goal" if legacy else "build"
    result = {"version": version, "db": str(a.db),
              "active": list(rows(db, "attempts", a.build, column,
                                  "AND state IN ('reserved','live')"))}
    if a.history:
        result["history"] = list(rows(db, "attempts", a.build, column, "ORDER BY rowid"))
    if legacy:
        result["warning"] = "Legacy rows, including done, require independent reconciliation."
        return result
    result["builds"] = list(rows(db, "builds", a.build, "id"))
    result["staff"] = list(rows(db, "staff", a.build))
    result["pools"] = [dict(row) for row in db.execute(
        "SELECT p.*, (SELECT COUNT(*) FROM attempts a WHERE a.pool=p.pool "
        "AND a.state IN ('reserved','live')) AS occupied FROM pools p")]
    if a.history:
        result["events"] = list(rows(db, "events", a.build, extra="ORDER BY seq"))
    return result


def capacity(db, staff, reserved=0):
    group = db.execute("SELECT count(*) FROM attempts WHERE build=? AND ai=? "
                       "AND state IN ('reserved','live')", (staff["build"], staff["ai"])).fetchone()[0]
    total = db.execute("SELECT count(*) FROM attempts WHERE pool=? "
                       "AND state IN ('reserved','live')", (staff["pool"],)).fetchone()[0]
    cap = one(db, "SELECT cap FROM pools WHERE pool=?", staff["pool"])[0]
    return group - reserved < staff["target"] and (cap is None or total - reserved < cap)


def claim(db, b, a):
    check_lease(b, a.lease)
    require(b["state"] == "running" and a.revision == b["revision"], "Inactive or stale build")
    current = db.execute("SELECT * FROM attempts WHERE build=? AND task=? "
                         "AND state IN ('reserved','live','done')", (a.build, a.task)).fetchone()
    if current:
        return {"result": "done" if current["state"] == "done" else "existing",
                "attempt": dict(current)}
    require(b["tip"] == b["mirrored"] == branch_tip(b["repo"], b["ref"]),
            "Sync and reconcile integration branch before dispatch")
    spec = snapshot(db, a.build, b["revision"])["tasks"][a.task]
    require(not spec.get("blocked"), "Task blocked")
    for dependency in spec["requires"]:
        one(db, "SELECT token FROM attempts WHERE build=? AND task=? AND state='done'",
            a.build, dependency)
    staff = one(db, "SELECT * FROM staff WHERE build=? AND ai=?", a.build, a.ai.casefold())
    if not capacity(db, staff):
        return {"result": "full"}
    require(0 < a.timeout <= 86400, "Startup window must be 1 second to 1 day")
    token, now = uuid.uuid4().hex, time.time()
    db.execute("INSERT INTO attempts(token,build,task,revision,base,ai,pool,model,effort,"
               "state,created,deadline,host,thread) VALUES (?,?,?,?,?,?,?,?,?,'reserved',?,?,?,?)",
               (token, a.build, a.task, a.revision, b["tip"], staff["ai"], staff["pool"],
                staff["model"], staff["effort"], now, now + a.timeout,
                label(a.host), label(a.thread) if a.thread is not None else None))
    return {"result": "claimed", "token": token, "base": b["tip"], "deadline": now + a.timeout}


def eligible(b, row):
    require(b["state"] == "running" and not row["fenced"]
            and row["state"] in ("reserved", "live"), "Inactive or fenced attempt")
    if row["state"] == "reserved":
        require(time.time() < row["deadline"], "Startup window expired")


def finish(db, b, row, a):
    receipt = record(a.receipt)
    body = receipt["body"]
    for key in ("token", "build", "task", "revision"):
        require(body[key] == row[key], f"Receipt mismatch: {key}")
    if row["state"] not in ("reserved", "live"):
        require(row["state"] == a.outcome and json.loads(row["receipt"]) == receipt,
                "Cannot change settlement")
        return {"result": "already-settled", "outcome": row["state"], "token": a.token}
    if a.outcome == "done":
        eligible(b, row)
        require(row["state"] == "live", "Cannot accept an unbound reservation")
        require(b["tip"] == b["mirrored"], "Sync the previous acceptance first")
        spec = snapshot(db, row["build"], row["revision"])["tasks"][row["task"]]
        tip = verify_receipt(b, row, spec, receipt)
        pin(b["repo"], tip)
        db.execute("UPDATE builds SET tip=? WHERE id=?", (tip, row["build"]))
    else:
        label(body["reason"])
        label(body["reconciliation"])
        if a.outcome == "abandoned":
            require(row["state"] == "reserved" and time.time() >= row["deadline"]
                    and body["isolated_start_gate"] is True, "Only expired gated starts qualify")
        else:
            require(body["stopped"] is True, "Confirm stopped or never started before release")
    db.execute("UPDATE attempts SET state=?,receipt=?,settled=? WHERE token=?",
               (a.outcome, json.dumps(receipt), time.time(), a.token))
    return {"result": a.outcome, "token": a.token, "sha256": receipt["sha256"]}


def attempt(db, b, row, a):
    if a.command == "check":
        eligible(b, row)
        require((row["host"], row["thread"], row["state"]) == (a.host, a.thread, "live"),
                "Worker is not authorized to start")
        return {"result": "live", "attempt": dict(row)}
    check_lease(b, a.lease)
    if a.command == "finish":
        return finish(db, b, row, a)
    if a.command == "fence":
        require(row["state"] in ("live", "reserved"), "Attempt already settled")
        db.execute("UPDATE attempts SET fenced=1 WHERE token=?", (a.token,))
        return {"result": "fenced", "token": a.token, "reason": label(a.reason)}
    eligible(b, row)
    if a.command == "pending":
        require(row["state"] == "reserved" and row["client"] in (None, a.client),
                "Conflicting setup")
        db.execute("UPDATE attempts SET client=? WHERE token=?", (label(a.client), a.token))
        return {"result": "pending", "token": a.token, "client": a.client}
    require(row["thread"] in (None, a.thread) and (row["host"], row["model"], row["effort"])
            == (a.host, a.model, a.effort), "Conflicting worker binding")
    if row["state"] == "reserved":
        staff = one(db, "SELECT * FROM staff WHERE build=? AND ai=?", row["build"], row["ai"])
        require(capacity(db, staff, reserved=1), "Capacity reduced since claim")
    db.execute("UPDATE attempts SET state='live',thread=? WHERE token=?", (label(a.thread), a.token))
    return {"result": "bound", "token": a.token, "host": a.host, "thread": a.thread}


def execute(db, a):
    version = db.execute("PRAGMA user_version").fetchone()[0]
    require(version in (0, 1, 2, 3), "Unsupported ledger version")
    if a.command == "status":
        return status(db, a, version)
    if a.command == "init":
        if version != 3:
            require(version == 0 and not db.execute("SELECT 1 FROM sqlite_master").fetchone(),
                    "Preserve and reconcile existing database before setup")
            for statement in SCHEMA.split(";"):
                db.execute(statement)
        return {"result": "ready", "db": str(a.db)}
    require(version == 3, "Use status --history on a legacy ledger and reconcile before migration")
    if a.command == "show":
        return snapshot(db, a.build, a.revision)
    if a.command == "pool":
        result = pool_limit(db, a)
    elif a.command == "create":
        result = create(db, a)
    else:
        if a.command in TOKEN_ACTIONS:
            row = one(db, "SELECT * FROM attempts WHERE token=?", a.token)
            a.build = row["build"]
        b = one(db, "SELECT * FROM builds WHERE id=?", a.build)
        if a.command in TOKEN_ACTIONS:
            result = attempt(db, b, row, a)
        elif a.command == "claim":
            result = claim(db, b, a)
        else:
            result = control(db, b, a)
        if a.command not in READ | {"pause", "lock"}:
            check_lease(b, a.lease)
    if a.command not in READ | {"lock", "unlock", "renew"} and result["result"] not in (
            "full", "existing", "already-settled") and "attempt" not in result:
        db.execute("INSERT INTO events(at,build,action,detail) VALUES (?,?,?,?)",
                   (time.time(), getattr(a, "build", None), a.command, json.dumps(result)))
    return result


def main(argv=None):
    a = arguments(argv)
    require(a.db.is_absolute(), "Use an absolute coordinator path")
    require(a.command == "status" or a.db.resolve() == AUTHORITY.resolve(),
            f"All builds must use {AUTHORITY}. Other ledgers are status-only.")
    if a.command == "init":
        a.db.parent.mkdir(parents=True, exist_ok=True)
    mode = "ro" if a.command in READ else "rwc" if a.command == "init" else "rw"
    with closing(sqlite3.connect(a.db.as_uri() + "?mode=" + mode,
                                 uri=True, timeout=15)) as db, db:
        db.row_factory = sqlite3.Row
        db.execute("BEGIN" if mode == "ro" else "BEGIN IMMEDIATE")
        return execute(db, a)


if __name__ == "__main__":
    try:
        print(json.dumps(main()))
    except (ValueError, KeyError, TypeError, AttributeError, OSError, sqlite3.Error,
            subprocess.SubprocessError, OverflowError) as error:
        print(json.dumps({"error": str(error)}), file=sys.stderr)
        sys.exit(1)
