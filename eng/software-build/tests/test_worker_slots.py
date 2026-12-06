import copy
import hashlib
import json
import os
import sqlite3
import subprocess
import sys
import tempfile
import time
import unittest
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing
from pathlib import Path
from unittest.mock import patch

SCRIPTS = Path(__file__).resolve().parents[1] / "scripts"
sys.path.insert(0, str(SCRIPTS))
import worker_slots as slots
from publication import git


class BuildTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.home = Path(temp.name)
        self.db = self.home / ".software-build" / "coordinator.sqlite3"
        self.enterContext(patch.object(slots, "AUTHORITY", self.db))
        self.repo = self.home / "repo"
        self.repo.mkdir()
        git(self.repo, "init", "--quiet")
        git(self.repo, "config", "core.hooksPath", str(self.home / "empty-hooks"))
        git(self.repo, "config", "user.name", "Test")
        git(self.repo, "config", "user.email", "test@example.invalid")
        git(self.repo, "config", "commit.gpgsign", "false")
        self.base = self.commit("baseline")
        self.call("init")
        self.call("pool", "account", "unlimited", "0")
        (self.home / "doc").write_text("baseline\n", encoding="utf-8")
        self.plan = {"previous": None, "revision": "r1", "tip": self.base,
                     "strategy": "doc", "runbook": "doc", "changes": "doc",
                     "tasks": {n: {"requires": [], "contract": n + " displays correctly",
                                   "worker": {"w": "unit"}, "integration": {"i": "smoke"}}
                               for n in "abc"}}
        self.leases = {}
        self.setup_build("B")

    def commit(self, message):
        (self.repo / "file").write_text(message, encoding="utf-8")
        git(self.repo, "add", "file")
        git(self.repo, "commit", "-qm", message)
        return git(self.repo, "rev-parse", "HEAD")

    def setup_build(self, build, mode="direct"):
        ref = "refs/heads/integrate-" + build
        git(self.repo, "update-ref", ref, self.base)
        self.call("create", build, self.repo, ref, mode)
        self.leases[build] = self.call("lock", build, "owner")["lease"]
        self.write("plan", self.plan)
        self.act("plan", build, self.home / "plan", build=build)
        self.act("staff", build, "ai", "Account", "small", "mid", build=build)
        jobs = ["--strategist", "review", "--launcher", "launch"] if mode == "scheduled" else []
        self.act("start", build, *jobs, build=build)

    def write(self, name, body):
        path = self.home / name
        path.write_text(json.dumps(body), encoding="utf-8")
        return str(path)

    def call(self, *args):
        return slots.main([str(a) for a in args])

    def act(self, *args, build="B"):
        return self.call("--lease", self.leases[build], *args)

    def claim(self, task="a", *extra, revision="r1", build="B"):
        return self.act("claim", build, task, revision, "ai", "host", *extra, build=build)

    def bind(self, token, thread="worker"):
        return self.act("bind", token, "host", thread, "small", "mid")

    def receipt(self, token, task="a"):
        sha = self.commit("candidate " + task)
        data = b"results\n"
        (self.home / "log").write_bytes(data)
        check = {"exit": 0, "file": "log", "sha256": hashlib.sha256(data).hexdigest()}
        return dict(build="B", task=task, revision="r1", token=token, base=self.base,
                    worker_commit=sha, candidate=sha, previous=self.base, model="small", effort="mid",
                    host="host", thread="worker", clean=True, activated=True,
                    worker={"w": dict(check, command="unit")},
                    integration={"i": dict(check, command="smoke")})

    def finish(self, token, body, outcome="done"):
        return self.act("finish", token, outcome, self.write("receipt-" + token, body))

    def recovery(self, token):
        return dict(token=token, task="a", build="B", revision="r1",
                    stopped=True, isolated_start_gate=True,
                    reason="lost reply", reconciliation="looked up token and setup ID")

    def amend(self, rev, plan):
        plan["previous"], plan["revision"] = plan["revision"], rev
        with (self.home / "doc").open("a") as log:
            log.write(rev + "\n")
        self.act("plan", "B", self.write("plan", plan))

    def test_exclusive_pass_expiry_and_pause(self):
        self.assertEqual(self.call("lock", "B", "other")["result"], "busy")
        previous = self.leases["B"]
        with patch("time.time", return_value=time.time() + 400):
            with self.assertRaises(ValueError):
                self.claim()
            self.leases["B"] = self.call("lock", "B", "recovery")["lease"]
        with self.assertRaises(ValueError):
            self.call("--lease", previous, "unlock", "B")
        self.call("pause", "B")
        with self.assertRaises(ValueError):
            self.act("resume", "B")
        self.leases["B"] = self.call("lock", "B", "return")["lease"]
        with self.assertRaises(ValueError):
            self.claim()
        self.act("resume", "B")
        self.assertEqual(self.claim()["result"], "claimed")

    def test_process_race_cross_build_account_cap(self):
        self.setup_build("C")
        self.call("pool", "ACCOUNT", "1", "1")
        with self.assertRaises(ValueError):
            self.call("pool", "account", "8", "1")
        with self.assertRaises(ValueError):
            self.call("--db", self.home / "parallel.db", "init")

        def compete(n):
            build = "BC"[n % 2]
            env = dict(os.environ, USERPROFILE=str(self.home), HOME=str(self.home))
            run = subprocess.run(
                [sys.executable, "-B", str(SCRIPTS / "worker_slots.py"), "--db", str(self.db),
                 "--lease", self.leases[build], "claim", build, "a", "r1", "ai", "host"],
                env=env, capture_output=True, text=True, timeout=30)
            self.assertEqual(run.returncode, 0, run.stderr)
            return json.loads(run.stdout)["result"]

        with ThreadPoolExecutor(4) as p:
            self.assertCountEqual(list(p.map(compete, range(4))),
                                  ["claimed", "full", "existing", "full"])

    def test_group_limit_pending_thread_conflicts_and_lowering(self):
        first = self.claim("a", "--thread", "worker")["token"]
        second = self.claim("b")["token"]
        self.assertEqual(self.claim("c")["result"], "full")
        self.act("pending", second, "setup")
        with self.assertRaises(sqlite3.IntegrityError):
            self.bind(second)
        with self.assertRaises(ValueError):
            self.act("bind", first, "host", "worker", "wrong", "mid")
        self.bind(first)
        self.bind(first)
        self.act("staff", "B", "ai", "account", "small", "mid", "--target", "0")
        with self.assertRaises(ValueError):
            self.bind(second, "another")
        self.call("check", first, "host", "worker")
        self.act("staff", "B", "ai", "account", "small", "mid", "--target", "3")
        self.assertEqual(self.claim("c")["result"], "claimed")

    def test_expired_unbound_start_reclaimed_and_late_worker_refused(self):
        token = self.claim("a", "--timeout", "30")["token"]
        self.act("pending", token, "setup")
        body = self.recovery(token)
        with self.assertRaises(ValueError):
            self.finish(token, body, "abandoned")
        with patch("time.time", return_value=time.time() + 40):
            with self.assertRaises(ValueError):
                self.bind(token)
            self.finish(token, body, "abandoned")
        new = self.claim()["token"]
        self.assertNotEqual(new, token)
        with self.assertRaises(ValueError):
            self.bind(token)
        self.assertEqual(self.call("status", "B", "--history")["history"][0]["client"], "setup")
        self.bind(new)
        with self.assertRaises(ValueError):
            self.finish(new, self.recovery(new), "abandoned")

    def test_receipt_and_git_validation_and_crash_recovery(self):
        token = self.claim()["token"]
        body = self.receipt(token)
        with self.assertRaises(ValueError):
            self.finish(token, body)
        self.bind(token)
        with self.assertRaises(FileNotFoundError):
            self.act("finish", token, "done", self.home / "missing.json")
        for key, bad in (("thread", "wrong"), ("activated", False), ("revision", "r0"),
                         ("worker", {}), ("worker_commit", "a"*40), ("previous", body["candidate"])):
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.finish(token, dict(body, **{key: bad}))
        for key, bad in (("sha256", "x"), ("command", "true"), ("exit", 1), ("exit", False)):
            changed = copy.deepcopy(body)
            changed["integration"]["i"][key] = bad
            with self.subTest(key=key), self.assertRaises(ValueError):
                self.finish(token, changed)
        outside = git(self.repo, "commit-tree", "HEAD^{tree}", "-m", "orphan")
        with self.assertRaises(ValueError):
            self.finish(token, dict(body, candidate=outside))
        self.finish(token, body)
        self.assertEqual(self.finish(token, body)["result"], "already-settled")
        with self.assertRaises(ValueError):
            self.finish(token, dict(body, changed=True))
        with self.assertRaises(ValueError):
            self.claim("b")
        # Simulate interruption after Git advanced but before the DB recorded its readback.
        git(self.repo, "update-ref", "refs/heads/integrate-B", body["candidate"], self.base)
        self.act("sync", "B")
        history = self.call("status", "B", "--history")
        self.assertFalse(history["active"])
        self.assertEqual(json.loads(history["history"][0]["receipt"])["body"], body)
        self.assertEqual(self.claim("b")["base"], body["candidate"])

    def test_changed_plan_fences_even_after_reversal(self):
        first, second = self.claim()["token"], self.claim("b")["token"]
        self.bind(first)
        original = self.plan["tasks"]["a"]["contract"]
        self.plan["tasks"]["a"]["contract"] = "amended"
        self.amend("r2", self.plan)
        self.plan["tasks"]["a"]["contract"] = original
        self.amend("r3", self.plan)
        self.bind(second, "independent")
        with self.assertRaises(ValueError):
            self.finish(first, self.receipt(first))
        self.finish(first, self.recovery(first), "released")
        self.assertNotEqual(self.claim(revision="r3")["token"], first)
        self.assertEqual(self.call("show", "B", "r1")["strategy"], "baseline\n")

    def test_guide_revision_fences_only_its_feature(self):
        guide = "src/export/AGENTS.md"
        path = self.repo / guide
        path.parent.mkdir(parents=True)
        path.write_text("Preserve the CSV header.", encoding="utf-8")
        task = self.plan["tasks"]["a"]
        task["feature_dir"] = "src/export"
        task["guides"] = {guide: git(self.repo, "hash-object", guide)}
        self.amend("r2", self.plan)
        export = self.claim("a", revision="r2")["token"]
        independent = self.claim("b", revision="r2")["token"]

        path.write_text("Preserve the CSV header and column order.", encoding="utf-8")
        task["guides"][guide] = git(self.repo, "hash-object", guide)
        self.amend("r3", self.plan)
        with self.assertRaises(ValueError):
            self.bind(export)
        self.bind(independent)

    def test_dependencies_stale_plan_and_explicit_fence(self):
        self.plan["tasks"]["a"]["requires"] = ["b"]
        self.amend("r2", self.plan)
        with self.assertRaises(ValueError):
            self.claim("a", revision="r2")
        with self.assertRaises(ValueError):
            self.claim("c")
        token = self.claim("b", revision="r2")["token"]
        self.act("fence", token, "answer pending")
        with self.assertRaises(ValueError):
            self.bind(token)
        self.plan["tasks"]["b"]["requires"] = ["a"]
        with self.assertRaises(ValueError):
            self.amend("r3", self.plan)

    def test_pause_between_verification_and_acceptance(self):
        token = self.claim()["token"]
        self.bind(token)
        body = self.receipt(token)
        self.call("pause", "B")
        self.leases["B"] = self.call("lock", "B", "closer")["lease"]
        with self.assertRaises(ValueError):
            self.finish(token, body)
        self.assertEqual(git(self.repo, "rev-parse", "integrate-B"), self.base)

    def test_answer_during_pause_applied_before_any_grants_resume(self):
        token = self.claim()["token"]
        self.bind(token)
        self.call("pause", "B")
        self.leases["B"] = self.call("lock", "B", "recovery")["lease"]
        self.plan.update(previous="r1", revision="updated")
        self.plan["tasks"]["a"]["blocked"] = True
        manifest = self.write("plan", self.plan)
        with self.assertRaises(ValueError):
            self.act("resume", "B", "--manifest", manifest)
        self.assertEqual(self.call("status", "B")["builds"][0]["state"], "paused")
        (self.home / "doc").write_text("baseline\nuser answer\n", encoding="utf-8")
        self.act("resume", "B", "--manifest", manifest)
        with self.assertRaises(ValueError):
            self.call("check", token, "host", "worker")
        self.finish(token, self.recovery(token), "released")
        with self.assertRaises(ValueError):
            self.claim(revision="updated")
        self.assertEqual(self.claim("b", revision="updated")["result"], "claimed")

    def test_sync_protects_external_edits_and_checked_out_target(self):
        token = self.claim()["token"]
        self.bind(token)
        body = self.receipt(token)
        self.finish(token, body)
        external = self.commit("external")
        git(self.repo, "update-ref", "refs/heads/integrate-B", external)
        with self.assertRaises(ValueError):
            self.act("sync", "B")
        self.assertEqual(git(self.repo, "rev-parse", "integrate-B"), external)
        git(self.repo, "update-ref", "refs/heads/integrate-B", self.base)
        git(self.repo, "switch", "integrate-B")
        with self.assertRaises(ValueError):
            self.act("sync", "B")
        git(self.repo, "switch", "--detach")
        self.act("sync", "B")
        self.assertEqual(git(self.repo, "rev-parse", "integrate-B"), body["candidate"])

    def test_shutdown_readback_and_no_new_dispatch(self):
        self.plan["tasks"] = {}
        for mode in ("direct", "scheduled"):
            build = mode
            self.setup_build(build, mode)
            jobs = {"strategist": {"id": "review"}, "launcher": {"id": "launch"}}
            (self.home / "proof.log").write_bytes(b"verified")
            proof = dict(command="check", exit=0, file="proof.log",
                         sha256=hashlib.sha256(b"verified").hexdigest())
            body = dict(build=build, tip=self.base, revision="r1", accepted=True, mode=mode,
                        register="file", qualification=proof, jobs=jobs if mode == "scheduled" else {})
            with self.assertRaises(ValueError):
                self.act("close", build, self.write("final", dict(body, register="absent")), build=build)
            self.act("close", build, self.write("final", body), build=build)
            with self.assertRaises(ValueError):
                self.claim(build=build)
            if mode == "scheduled":
                host = {"review": "paused", "launch": "active", "unrelated": "active"}
                for j in jobs.values():
                    j.update(status=host[j["id"]], observed="2026-01-01T00:00:00Z")
                with self.assertRaises(ValueError):
                    self.act("complete", build, self.write("final", body), build=build)
                jobs["launcher"]["status"] = "paused"
                jobs["launcher"]["id"] = "unrelated"
                with self.assertRaises(ValueError):
                    self.act("complete", build, self.write("final", body), build=build)
                jobs["launcher"]["id"] = "launch"
            (self.home / "proof.log").write_bytes(b"changed")
            with self.assertRaises(ValueError):
                self.act("complete", build, self.write("final", body), build=build)
            (self.home / "proof.log").write_bytes(b"verified")
            self.act("complete", build, self.write("final", body), build=build)

    def test_legacy_is_read_only_including_unverified_done(self):
        old = self.home / "old.db"
        with closing(sqlite3.connect(old)) as db, db:
            db.execute("CREATE TABLE attempts(goal,task,state,receipt)")
            db.execute("INSERT INTO attempts VALUES ('B','q','done','old-link')")
        for version in range(3):
            with closing(sqlite3.connect(old)) as db:
                db.execute(f"PRAGMA user_version={version}")
            result = self.call("--db", old, "status", "B", "--history")
            self.assertEqual(result["history"][0]["receipt"], "old-link")
            with self.assertRaises(ValueError):
                self.call("--db", old, "init")
        missing = self.home / "lost.db"
        with self.assertRaises(sqlite3.OperationalError):
            self.call("--db", missing, "status")
        self.assertFalse(missing.exists())


if __name__ == "__main__":
    unittest.main()
