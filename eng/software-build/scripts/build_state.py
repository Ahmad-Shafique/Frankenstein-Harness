"""Shared state. Call mutations only inside the ledger's IMMEDIATE transaction."""

import json
import time
import uuid
from graphlib import TopologicalSorter
from pathlib import Path

from publication import branch_tip, git, label, record, require, sync, verify_final


SCHEMA = """
CREATE TABLE builds (
    id TEXT PRIMARY KEY, repo TEXT NOT NULL, ref TEXT NOT NULL,
    mode TEXT NOT NULL, state TEXT NOT NULL, revision TEXT, tip TEXT NOT NULL,
    mirrored TEXT NOT NULL, lease TEXT, holder TEXT, expires REAL, closing TEXT, jobs TEXT
);
CREATE UNIQUE INDEX target ON builds(repo,ref) WHERE state != 'complete';
CREATE TABLE plans (
    build TEXT NOT NULL, revision TEXT NOT NULL, snapshot TEXT NOT NULL,
    PRIMARY KEY(build,revision)
);
CREATE TABLE pools (pool TEXT PRIMARY KEY, cap INTEGER, version INTEGER NOT NULL);
CREATE TABLE staff (
    build TEXT NOT NULL, ai TEXT NOT NULL, pool TEXT NOT NULL,
    target INTEGER NOT NULL, model TEXT NOT NULL, effort TEXT NOT NULL,
    PRIMARY KEY(build,ai)
);
CREATE TABLE attempts (
    token TEXT PRIMARY KEY, build TEXT NOT NULL, task TEXT NOT NULL,
    revision TEXT NOT NULL, base TEXT NOT NULL, ai TEXT NOT NULL,
    pool TEXT NOT NULL, model TEXT NOT NULL, effort TEXT NOT NULL,
    state TEXT NOT NULL, fenced INTEGER NOT NULL DEFAULT 0,
    created REAL NOT NULL, deadline REAL NOT NULL,
    host TEXT NOT NULL, client TEXT, thread TEXT, receipt TEXT, settled REAL
);
CREATE UNIQUE INDEX task_owner ON attempts(build,task)
    WHERE state IN ('reserved','live','done');
CREATE UNIQUE INDEX worker_owner ON attempts(host,thread)
    WHERE state IN ('reserved','live');
CREATE UNIQUE INDEX setup_owner ON attempts(host,client)
    WHERE state IN ('reserved','live');
CREATE TABLE events (
    seq INTEGER PRIMARY KEY, at REAL NOT NULL, build TEXT, action TEXT NOT NULL,
    detail TEXT NOT NULL
);
PRAGMA user_version=3
"""


def one(db, sql, *params):
    row = db.execute(sql, params).fetchone()
    require(row is not None, "Record not found")
    return row


def active(db, build):
    return db.execute("SELECT * FROM attempts WHERE build=? "
                      "AND state IN ('reserved','live')", (build,)).fetchall()


def snapshot(db, build, revision):
    if revision is None:
        return {"tasks": {}}
    return json.loads(one(db, "SELECT snapshot FROM plans WHERE build=? AND revision=?",
                          build, revision)[0])


def check_lease(b, lease):
    require(lease and lease == b["lease"] and time.time() < b["expires"],
            "Missing, expired or superseded dispatch lease")


def clear_lease(db, build):
    db.execute("UPDATE builds SET lease=NULL,holder=NULL,expires=NULL WHERE id=?", (build,))


def lock(db, b, a):
    require(1 <= a.seconds <= 1800, "Lease must be 1 to 1800 seconds")
    if a.command == "lock":
        if b["lease"] and b["expires"] > time.time():
            return {"result": "busy", "holder": b["holder"], "expires": b["expires"]}
        token, holder = uuid.uuid4().hex, label(a.holder)
    else:
        check_lease(b, a.lease)
        token, holder = b["lease"], b["holder"]
    expires = time.time() + a.seconds
    db.execute("UPDATE builds SET lease=?,holder=?,expires=? WHERE id=?",
               (token, holder, expires, b["id"]))
    return {"result": "locked", "lease": token, "expires": expires}


def create(db, a):
    require(a.repo.is_absolute(), "Use an absolute repository path")
    repo = str(Path(git(a.repo, "rev-parse", "--path-format=absolute",
                        "--git-common-dir")).resolve(strict=True))
    tip = branch_tip(repo, a.ref)
    db.execute("INSERT INTO builds(id,repo,ref,mode,state,tip,mirrored) "
               "VALUES (?,?,?,?,'initializing',?,?)",
               (label(a.build), repo, a.ref, a.mode, tip, tip))
    return {"result": "initializing", "tip": tip}


def identifiers(values):
    require(isinstance(values, list), "Expected a list of identifiers")
    require(len(values) == len({label(v) for v in values}), "Duplicate identifier")


def validate_tasks(tasks):
    require(isinstance(tasks, dict), "Expected tasks keyed by ID")
    for task, spec in tasks.items():
        label(task)
        label(spec["contract"])
        identifiers(spec["requires"])
        require(set(spec["requires"]) <= tasks.keys(), "Unknown prerequisite")
        require(type(spec.get("blocked", False)) is bool, "blocked must be boolean")
        for stage in ("worker", "integration"):
            commands = spec[stage]
            require(isinstance(commands, dict) and commands, "Expected criterion-to-command map")
            for key, command in commands.items():
                label(key)
                label(command)
    TopologicalSorter({k: v["requires"] for k, v in tasks.items()}).prepare()


def publish_plan(db, b, a):
    plan = record(a.manifest)["body"]
    revision = label(plan["revision"])
    require(plan["previous"] == b["revision"] and plan["tip"] == b["tip"],
            "Plan was prepared against stale state")
    old = snapshot(db, b["id"], b["revision"])
    for key in ("strategy", "runbook", "changes"):
        path = a.manifest.parent / label(plan[key])
        plan[key] = path.read_text(encoding="utf-8-sig")
        require(plan[key].strip(), f"Empty {key}")
    log = old.get("changes", "")
    require(plan["changes"].startswith(log) and plan["changes"][len(log):].strip(),
            "Append a change log entry")
    tasks = plan["tasks"]
    validate_tasks(tasks)
    for row in db.execute("SELECT task,state FROM attempts WHERE build=? "
                          "AND state IN ('reserved','live','done')", (a.build,)).fetchall():
        task = row["task"]
        if old["tasks"].get(task) != tasks.get(task):
            require(row["state"] != "done", "Keep completed tasks immutable. Add a corrective task.")
            db.execute("UPDATE attempts SET fenced=1 WHERE build=? AND task=? "
                       "AND state IN ('reserved','live')", (a.build, task))
    db.execute("INSERT INTO plans VALUES (?,?,?)", (a.build, revision, json.dumps(plan)))
    db.execute("UPDATE builds SET revision=? WHERE id=?", (revision, a.build))
    return {"result": "published", "revision": revision}


def pool_limit(db, a):
    name = label(a.pool).casefold()
    cap = None if a.cap == "unlimited" else int(a.cap)
    require(cap is None or cap >= 0, "Negative capacity")
    row = db.execute("SELECT version FROM pools WHERE pool=?", (name,)).fetchone()
    version = row[0] if row else 0
    require(a.version == version, "Pool version changed. Reconcile all participants.")
    db.execute("INSERT OR REPLACE INTO pools VALUES (?,?,?)", (name, cap, version + 1))
    return {"result": "configured", "pool": name, "cap": cap, "version": version + 1}


def staff(db, a):
    ai, pool = label(a.ai).casefold(), label(a.pool).casefold()
    one(db, "SELECT * FROM pools WHERE pool=?", pool)
    require(a.target >= 0, "Negative capacity")
    for row in active(db, a.build):
        if row["ai"] == ai:
            require((row["pool"], row["model"], row["effort"]) == (pool, a.model, a.effort),
                    "Reconcile active group before changing its binding or pool")
    db.execute("INSERT OR REPLACE INTO staff VALUES (?,?,?,?,?,?)",
               (a.build, ai, pool, a.target, label(a.model), label(a.effort)))
    return {"result": "staffed", "ai": ai, "target": a.target, "pool": pool,
            "model": a.model, "effort": a.effort}


def close(db, b, a):
    require(b["state"] == ("running" if a.command == "close" else "closing"),
            "Invalid shutdown transition")
    require(not active(db, a.build), "Unsettled claims")
    completed = {r[0] for r in db.execute(
        "SELECT task FROM attempts WHERE build=? AND state='done'", (a.build,))}
    require(completed == set(snapshot(db, a.build, b["revision"])["tasks"]),
            "Outstanding tasks. Reconcile scope before closing.")
    require(branch_tip(b["repo"], b["ref"]) == b["mirrored"] == b["tip"], "Unsynced tip")
    evidence = record(a.receipt)
    body = evidence["body"]
    require((body["build"], body["tip"], body["revision"], body["mode"]) ==
            (a.build, b["tip"], b["revision"], b["mode"]), "Wrong final receipt")
    require(body["accepted"] is True, "Verify deliverable and register before closing")
    verify_final(b, evidence)
    jobs = body["jobs"]
    if b["mode"] == "scheduled":
        require({r: j["id"] for r, j in jobs.items()} == json.loads(b["jobs"]),
                "Expected the two original jobs")
    else:
        require(jobs == {}, "Direct mode must have no owned jobs")
    state = "closing"
    if a.command == "complete":
        previous = json.loads(b["closing"])
        require(previous["path"] == evidence["path"], "Resume the original closing receipt")
        require(dict(previous["body"], jobs=jobs) == body, "Only job observations may change")
        for role, job in jobs.items():
            require(job["id"] == previous["body"]["jobs"][role]["id"]
                    and job["status"] == "paused" and label(job["observed"]),
                    "Missing or mismatched schedule readback")
        state = "complete"
    db.execute("UPDATE builds SET state=?,closing=? WHERE id=?",
               (state, json.dumps(evidence), a.build))
    return {"result": state, "receipt": evidence["path"]}


def control(db, b, a):
    cmd = a.command
    if cmd == "pause":
        require(b["state"] in ("running", "initializing", "paused"), "Already closing")
        db.execute("UPDATE builds SET state='paused' WHERE id=?", (a.build,))
        clear_lease(db, a.build)
        return {"result": "paused"}
    if cmd in ("lock", "renew"):
        return lock(db, b, a)
    check_lease(b, a.lease)
    if cmd == "unlock":
        clear_lease(db, a.build)
        return {"result": "unlocked"}
    if cmd in ("close", "complete"):
        return close(db, b, a)
    require(b["state"] in ("running", "initializing", "paused"), "Build is closing or complete")
    if cmd in ("start", "resume"):
        expected = "initializing" if cmd == "start" else "paused"
        require(b["state"] == expected and b["revision"], "Wrong state or no published plan")
        one(db, "SELECT ai FROM staff WHERE build=?", a.build)
        jobs = {}
        if b["mode"] == "scheduled":
            jobs = {"strategist": label(a.strategist), "launcher": label(a.launcher)}
            require(a.strategist != a.launcher, "Expected two distinct verified job IDs")
        else:
            require(not a.strategist and not a.launcher, "Direct mode has no jobs")
        require(not b["jobs"] or json.loads(b["jobs"]) == jobs, "Reconcile the saved job IDs")
        revision = b["revision"]
        if cmd == "resume" and a.manifest:
            revision = publish_plan(db, b, a)["revision"]
        db.execute("UPDATE builds SET state='running', jobs=? WHERE id=?", (json.dumps(jobs), a.build))
        return {"result": "running", "revision": revision}
    if cmd == "plan":
        require(b["state"] != "paused" or not b["revision"], "Resume before amending plans")
        return publish_plan(db, b, a)
    if cmd == "staff":
        return staff(db, a)
    if cmd == "sync":
        require(b["state"] == "running", "Build is not running")
        sync(b)
        db.execute("UPDATE builds SET mirrored=tip WHERE id=?", (a.build,))
        return {"result": "synced", "tip": b["tip"]}
    raise ValueError("Unknown control command")
