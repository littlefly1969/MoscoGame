#!/usr/bin/env python3
"""Exercise the actual Bash updater and installer with disposable Docker/GitHub stand-ins."""
import fcntl
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

SOURCE = Path(__file__).resolve().parents[1]
SCRIPT = SOURCE / "deploy/aggiorna.sh"
OLD, NEW = "a" * 40, "b" * 40
DIGEST, IMAGE = "sha256:" + "1" * 64, "sha256:" + "2" * 64
REGISTRY = "ghcr.io/littlefly1969/moscogame@"
ENV = "GAME_HOST=game.test\nMOSCO_TRANSPORT=http\nDB_PASSWORD=fixture\n"

DOCKER = r'''#!/usr/bin/env python3
import os, shutil, sys
from pathlib import Path
root = Path(os.environ["SANDBOX"])
args = sys.argv[1:]
call = " ".join(args)
with (root/"calls").open("a") as f:
    print(call, file=f)
image = os.environ["IMAGE"]
echo = "moscogame-echo-native-sala"
cmd = args[0]
if cmd == "context": print("unix:///var/run/docker.sock")
elif cmd == "compose":
    assert not set(args) & {"down", "restart"}
    assert "rm" not in args or "tv-sign" in args
elif cmd == "ps":
    if "service=database" in call: print("db" * 6)
    if "service=game" in call: print("ab" * 6)
    if "label=it.littlefly.mosco.echo-native" in call: print(echo)
elif cmd == "inspect":
    if "working_dir" in call: print(root/"site dir/deploy")
    elif "echo-profile" in call: print(echo+"-profile")
    elif "echo-key" in call: print("volume:"+echo+"-key")
    elif ".State.Status" in call: print(image, "running 0")
    elif ".Image" in call: print(image)
    elif "echo-native" in call: print("sala")
    else: raise ValueError(call)
elif cmd == "pull": assert args[1] == os.environ["TARGET"]
elif cmd == "image": print(os.environ.get("PULLED", image))
elif cmd == "create": print("temporary")
elif cmd == "cp":
    assert args[1] == "temporary:/opt/mosco-deploy/."
    for f in ("compose.yaml","transport-http.yaml","transport-tls.yaml","upgrade.sh","run.sh",
              "echo.sh","echo-native.sh","reset-content.sh","reset-content.sql"):
        shutil.copyfile(Path(os.environ["SOURCE"])/"deploy"/f, Path(args[-1])/f)
elif cmd == "container": sys.exit(0 if args[-1] == echo else 1)
elif cmd == "run":
    assert echo+"-profile" in call and echo+"-key" in call and os.environ["TARGET"] in call
elif cmd in ("rm","stop"): assert args[-1] in (echo,"temporary")
else: raise ValueError(call)
'''
CURL = r'''#!/bin/bash
case "${!#}" in
  */actions/runs\?*) cat "$SANDBOX/runs" ;;
  */actions/runs/*/jobs\?*) cat "$SANDBOX/jobs" ;;
  */actions/runs/*/artifacts) cat "$SANDBOX/artifacts" ;;
  */compare/*...main*) echo '{"status":"identical"}' ;;
  */compare/*) echo "{\"status\":\"$STATUS\"}" ;;
  */health) echo ok ;;
  *) exit 99 ;;
esac
'''


class Updater(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.deploy = self.root / "site dir/deploy"
        self.deploy.mkdir(parents=True)
        (self.deploy / "compose.yaml").write_text("fixture")
        (self.deploy / ".env").write_text(ENV)
        (self.deploy / "version.env").write_text("REVISION=" + OLD + "\n")
        scripts = self.deploy.parent / "scripts"
        scripts.mkdir()
        (scripts / "init-postgres.sql").write_text("fixture")
        for cmd, data in [("docker", DOCKER), ("sleep", "#!/bin/bash\nexit 0\n"), ("curl", CURL)]:
            file = self.root / cmd
            file.write_text(data)
            file.chmod(0o700)
        self.run_data = dict(id=10, path=".github/workflows/verify.yml", head_branch="main", event="push",
                             status="completed", conclusion="success", head_sha=NEW, run_number=10,
                             head_repository={"full_name": "littlefly1969/MoscoGame"})
        self.jobs = [dict(name=name, run_id=10, head_sha=NEW, status="completed", conclusion="success", steps=[])
                     for name in ("platform", "tv", "controller", "echo", "publish")]
        self.jobs[-1]["steps"].append(dict(name=f"MoscoGame release {DIGEST} {IMAGE}", conclusion="success"))
        self.runs = [self.run_data]
        self.artifacts = []

    def invoke(self, *args, success=True, **extra):
        (self.root / "jobs").write_text(json.dumps({"jobs": self.jobs}))
        (self.root / "runs").write_text(json.dumps({"workflow_runs": self.runs}))
        (self.root / "artifacts").write_text(json.dumps({"artifacts": self.artifacts}))
        calls = self.root / "calls"
        calls.write_text("")
        env = dict(PATH=str(self.root) + ":" + os.environ["PATH"], SANDBOX=str(self.root), TMPDIR=str(self.root),
                   IMAGE=IMAGE, TARGET=REGISTRY+DIGEST, STATUS="ahead", SOURCE=str(SOURCE))
        result = subprocess.run(["bash", str(SCRIPT), *args], cwd=self.root, env={**env, **extra},
                                text=True, capture_output=True, timeout=30)
        self.assertEqual(result.returncode == 0, success, result.stdout + result.stderr)
        self.calls = calls.read_text()
        return result.stdout + result.stderr

    def unchanged(self):
        self.assertEqual((self.deploy / ".env").read_text(), ENV)
        self.assertEqual((self.deploy / "compose.yaml").read_text(), "fixture")
        self.assertNotIn("pull ", self.calls)
        self.assertNotIn("compose run", self.calls)

    def test_check_is_read_only(self):
        self.runs.extend(dict(self.run_data, run_number=11, **override) for override in
                         [dict(event="pull_request"), dict(head_branch="dev"), dict(conclusion="failure"),
                          dict(path=".github/workflows/other.yml"), dict(status="in_progress")])
        self.assertIn("Aggiornamento disponibile", self.invoke("--verifica"))
        self.unchanged()

    def test_only_complete_successful_releases(self):
        for job in self.jobs:
            job["conclusion"] = "skipped"
            self.invoke(success=False)
            self.unchanged()
            job["conclusion"] = "success"
        self.jobs[-1]["steps"][0]["name"] = "MoscoGame release invalid"
        self.invoke(success=False)
        self.unchanged()

    def test_receipt_from_artifact_metadata(self):
        self.jobs[-1]["steps"] = []
        self.artifacts = [dict(name="mosco-release-" + DIGEST[7:] + "-" + IMAGE[7:], expired=False)]
        self.assertIn("Aggiornamento disponibile", self.invoke("--verifica"))
        self.unchanged()
        self.artifacts[0]["expired"] = True
        self.invoke(success=False)
        self.unchanged()

    def test_block_downgrade_and_concurrent_update(self):
        for status in ("behind", "diverged"):
            self.invoke(success=False, STATUS=status)
            self.unchanged()
        fd = os.open(self.deploy.parent, os.O_RDONLY)
        self.addCleanup(os.close, fd)
        fcntl.flock(fd, fcntl.LOCK_EX)
        self.invoke(success=False)
        self.unchanged()

    def test_fail_closed(self):
        self.invoke("--unknown", success=False)
        self.invoke(success=False, DOCKER_HOST="tcp://remote")
        self.invoke(success=False, PULLED="sha256:" + "0"*64)
        self.assertNotIn("create ", self.calls)
        self.assertEqual((self.deploy / ".env").read_text(), ENV)
        self.runs.clear()
        self.invoke(success=False)
        self.unchanged()

    def test_upgrade_active_echo_then_noop(self):
        self.assertIn("Versione attiva verificata", self.invoke())
        self.assertIn("pull " + REGISTRY + DIGEST, self.calls)
        self.assertIn("stop moscogame-echo-native-sala", self.calls)
        self.assertIn("compose run --rm --no-deps -T tv-sign", self.calls)
        self.assertEqual((self.deploy/".env").read_text(), ENV+"MOSCO_IMAGE="+REGISTRY+DIGEST+"\n")
        self.assertIn("già aggiornato", self.invoke())
        for op in ("pull ", "stop ", "create ", "compose run", "compose up"):
            self.assertNotIn(op, self.calls)


if __name__ == "__main__":
    unittest.main(verbosity=2)
