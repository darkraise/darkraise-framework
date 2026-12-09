import os
import re
import shutil
import tempfile
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
WORKFLOW = os.path.join(".github", "workflows", "portable-tests.yml")
STEP = "Remote client audit"


def client_command(workflow_text):
    """The client command after `--` in the Remote client audit step's one-line run, or None."""
    lines = workflow_text.splitlines()
    for i, line in enumerate(lines):
        if line.strip() == f"- name: {STEP}":
            for rest in lines[i + 1 :]:
                if rest.strip().startswith("- name:"):
                    return None
                m = re.match(r"^\s+run: (.+)$", rest)
                if m and " -- " in m.group(1):
                    return m.group(1).split(" -- ", 1)[1]
    return None


def stale_stand_in(root, workflow_text):
    """The steps that still audit OpenSSH's client once the module's SSH code exists (spec 3.6, A22)."""
    ssh = os.path.join(root, "src", "Darkraise", "Remote", "Ssh")
    has_code = any(name.endswith(".cs") for _, _, names in os.walk(ssh) for name in names)
    command = client_command(workflow_text)
    if has_code and command is not None and command.startswith("ssh "):
        return [STEP]
    return []


class SwapTests(unittest.TestCase):
    WORKFLOW_TEXT = (
        f"      - name: {STEP}\n"
        "        run: python3 tools/remote/audit.py client --tools t --report r -- ssh -F none -p {port} 127.0.0.1\n"
    )

    def setUp(self):
        self.root = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.root)

    def write(self, *parts):
        path = os.path.join(self.root, *parts)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8") as f:
            f.write("namespace Darkraise.Remote.Ssh;\n")

    def test_the_stand_in_goes_when_the_transport_lands(self):
        self.assertEqual("ssh -F none -p {port} 127.0.0.1", client_command(self.WORKFLOW_TEXT))
        self.assertEqual([], stale_stand_in(self.root, self.WORKFLOW_TEXT))

        self.write("src", "Darkraise", "Remote", "README.md")
        self.assertEqual([], stale_stand_in(self.root, self.WORKFLOW_TEXT))

        self.write("src", "Darkraise", "Remote", "Ssh", "Transport", "Packet.cs")
        self.assertEqual([STEP], stale_stand_in(self.root, self.WORKFLOW_TEXT))

        swapped = self.WORKFLOW_TEXT.replace("-- ssh -F none", "-- dotnet run --project samples/Remote")
        self.assertEqual([], stale_stand_in(self.root, swapped))

        with open(os.path.join(ROOT, WORKFLOW), encoding="utf-8") as f:
            committed = f.read()
        self.assertIsNotNone(client_command(committed), "the workflow has no Remote client audit command")
        self.assertEqual([], stale_stand_in(ROOT, committed))


if __name__ == "__main__":
    unittest.main()
