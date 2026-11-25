import os
import re
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
WORKFLOWS = os.path.join(ROOT, ".github", "workflows")
HOSTED = ("ubuntu-latest", "windows-latest", "macos-latest")


def read(name):
    with open(os.path.join(WORKFLOWS, name), encoding="utf-8") as f:
        return f.read().splitlines()


def top_level_block(lines, key):
    """Lines after the top-level `key:` line, up to the next top-level key."""
    block = None
    for line in lines:
        if block is None:
            if re.match(rf"^{re.escape(key)}:", line):
                block = [line]
            continue
        if re.match(r"^[A-Za-z_]", line):
            break
        block.append(line)
    return block


def child_keys(block):
    return [m.group(1) for line in block[1:] if (m := re.match(r"^  ([A-Za-z_][\w-]*):", line))]


def jobs(lines):
    """Map of job id to that job's lines, for keys indented two spaces under `jobs:`."""
    result, current = {}, None
    for line in top_level_block(lines, "jobs")[1:]:
        m = re.match(r"^  ([A-Za-z_][\w-]*):", line)
        if m:
            current = m.group(1)
            result[current] = []
        elif current is not None:
            result[current].append(line)
    return result


class WorkflowTests(unittest.TestCase):
    def test_ci_triggers_are_push_and_dispatch_only(self):
        block = top_level_block(read("ci.yml"), "on")
        self.assertIsNotNone(block, "ci.yml has no top-level on:")
        self.assertEqual(sorted(child_keys(block)), ["push", "workflow_dispatch"])

    def test_no_push_job_names_a_hosted_image(self):
        for name in ("ci.yml", "portable-tests.yml"):
            for job, body in jobs(read(name)).items():
                text = "\n".join(body)
                if any(image in text for image in HOSTED):
                    self.assertTrue(
                        any(re.match(r"^    if:.*inputs\.(windows|macos)", line) for line in body),
                        f"{name} job {job} names a hosted image without an inputs.windows/inputs.macos if:",
                    )
        ci = jobs(read("ci.yml"))
        guard = "github.event_name == 'workflow_dispatch' && inputs."
        self.assertTrue(any(line.strip().startswith("if:") and guard + "windows" in line for line in ci["windows"]))
        self.assertTrue(any(line.strip().startswith("macos:") and guard + "macos" in line for line in ci["portable"]))
        self.assertFalse(os.path.exists(os.path.join(ROOT, "tools", "select-runner.sh")))
        self.assertFalse(os.path.exists(os.path.join(WORKFLOWS, "runner-probe.yml")))

    def test_concurrency_group_separates_events(self):
        block = top_level_block(read("ci.yml"), "concurrency")
        self.assertIsNotNone(block, "ci.yml has no top-level concurrency:")
        text = "\n".join(block)
        group = re.search(r"group:\s*(.+)", text)
        self.assertIsNotNone(group, text)
        self.assertIn("github.ref", group.group(1))
        self.assertIn("github.event_name", group.group(1))
        self.assertRegex(text, r"cancel-in-progress:\s*true")


if __name__ == "__main__":
    unittest.main()
