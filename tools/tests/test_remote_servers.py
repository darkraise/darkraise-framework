import contextlib
import copy
import importlib.util
import io
import os
import re
import shutil
import tempfile
import unittest

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
REMOTE = os.path.join(TOOLS, "remote")
SCRIPT = os.path.join(REMOTE, "servers.py")
IMAGES = os.path.join(REMOTE, "images")
SERVICES = {
    "openssh-10.6": {"darkraise.software": "openssh", "darkraise.version": "10.6p2", "darkraise.port": "22"},
    "openssh-8.9": {"darkraise.software": "openssh", "darkraise.version": "8.9p1", "darkraise.port": "22"},
    "dropbear-2026.94": {"darkraise.software": "dropbear", "darkraise.version": "2026.94", "darkraise.port": "22"},
}
OTHER_DIGEST = "0" * 64


def load_script():
    spec = importlib.util.spec_from_file_location("remote_servers", SCRIPT)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class ComposeRulesTests(unittest.TestCase):
    def setUp(self):
        self.servers = load_script()
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory)

    def test_committed_files_break_no_rule(self):
        document = self.servers.load_compose()
        self.assertEqual([], self.servers.check_compose(document, IMAGES))
        self.assertEqual(set(SERVICES), set(document["services"]))
        for service_id, labels in SERVICES.items():
            self.assertEqual(labels, document["services"][service_id]["labels"])

    def test_each_broken_rule_is_named(self):
        cases = [
            ("unpinned base", self.edit_file("openssh/Dockerfile", self.unpin), "openssh/Dockerfile", "pinned by digest"),
            ("two bases", self.edit_file("dropbear/Dockerfile", self.other_digest), "Dockerfile", "different base"),
            ("http fetch", self.edit_file("openssh/Dockerfile", lambda t: t.replace("https://", "http://")), "openssh/Dockerfile", "https://"),
            ("other host", self.edit_file("openssh/Dockerfile", lambda t: t.replace("cdn.openbsd.org", "mirror.example.org")), "openssh/Dockerfile", "cdn.openbsd.org"),
            ("tar first", self.edit_file("openssh/Dockerfile", self.unpack_first), "openssh/Dockerfile", "before"),
            ("no retry", self.edit_file("dropbear/Dockerfile", lambda t: t.replace("--retry 3 ", "")), "dropbear/Dockerfile", "--retry 3"),
            ("every address", self.edit_service("openssh-10.6", ports=["0.0.0.0::22"]), "openssh-10.6", "127.0.0.1"),
            ("host port", self.edit_service("openssh-10.6", ports=["127.0.0.1:2222:22"]), "openssh-10.6", "host port"),
            ("no memory limit", self.edit_service("openssh-8.9", mem_limit=None), "openssh-8.9", "128m"),
            ("other memory limit", self.edit_service("openssh-8.9", mem_limit="256m"), "openssh-8.9", "128m"),
            ("missing label", self.drop_label("dropbear-2026.94", "darkraise.port"), "dropbear-2026.94", "darkraise.port"),
            ("health without SSH-2.0-", self.edit_health("openssh-10.6", "^SSH-2.0-", "SSH"), "openssh-10.6", "SSH-2.0-"),
            ("health without 127.0.0.1", self.edit_health("openssh-10.6", "127.0.0.1", "localhost"), "openssh-10.6", "127.0.0.1"),
            ("short start period", self.edit_start_period("openssh-10.6", "60s"), "openssh-10.6", "start_period"),
            ("service volume", self.edit_service("openssh-10.6", volumes=["data:/home/darkraise"]), "openssh-10.6", "volume"),
            ("named volume", self.add_named_volume, "compose.yml", "volume"),
            ("no password", self.edit_service("dropbear-2026.94", environment={}), "dropbear-2026.94", "DARKRAISE_PASSWORD"),
        ]
        for setting in ("KexAlgorithms", "Ciphers", "MACs", "HostKeyAlgorithms", "MaxStartups", "PerSourcePenalties"):
            cases.append((setting, self.add_file("openssh/sshd_config", f"{setting} anything\n"), "openssh/sshd_config", setting))
        for option in ("MAX_UNAUTH_PER_IP", "MAX_UNAUTH_CLIENTS"):
            cases.append((option, self.add_file("dropbear/localoptions.h", f"#define {option} 5\n"), "dropbear/localoptions.h", option))

        for name, alter, where, rule in cases:
            with self.subTest(name):
                problems = self.problems_after(alter)
                self.assertEqual(1, len(problems), problems)
                self.assertIn(where, problems[0])
                self.assertIn(rule, problems[0])

    def problems_after(self, alter):
        images = os.path.join(self.directory, "images")
        shutil.rmtree(images, ignore_errors=True)
        shutil.copytree(IMAGES, images)
        document = copy.deepcopy(self.servers.load_compose())
        alter(document, images)
        return self.servers.check_compose(document, images)

    @staticmethod
    def unpin(text):
        return re.sub(r"@sha256:[0-9a-f]{64}", "", text)

    @staticmethod
    def other_digest(text):
        return re.sub(r"@sha256:[0-9a-f]{64}", "@sha256:" + OTHER_DIGEST, text)

    @staticmethod
    def unpack_first(text):
        lines = text.split("\n")
        check = next(i for i, line in enumerate(lines) if "sha256sum -c" in line)
        lines[check], lines[check + 1] = lines[check + 1], lines[check]
        return "\n".join(lines)

    @staticmethod
    def edit_file(relative, change):
        def alter(document, images):
            path = os.path.join(images, *relative.split("/"))
            with open(path, encoding="utf-8", newline="") as f:
                text = f.read()
            changed = change(text)
            assert changed != text, relative
            with open(path, "w", encoding="utf-8", newline="") as f:
                f.write(changed)

        return alter

    @staticmethod
    def add_file(relative, text):
        def alter(document, images):
            with open(os.path.join(images, *relative.split("/")), "w", encoding="utf-8") as f:
                f.write(text)

        return alter

    @staticmethod
    def edit_service(service_id, **values):
        def alter(document, images):
            service = document["services"][service_id]
            for key, value in values.items():
                if value is None:
                    service.pop(key, None)
                else:
                    service[key] = value

        return alter

    @staticmethod
    def drop_label(service_id, label):
        def alter(document, images):
            del document["services"][service_id]["labels"][label]

        return alter

    @staticmethod
    def edit_health(service_id, old, new):
        def alter(document, images):
            healthcheck = document["services"][service_id]["healthcheck"]
            healthcheck["test"] = [part.replace(old, new) for part in healthcheck["test"]]

        return alter

    @staticmethod
    def edit_start_period(service_id, value):
        def alter(document, images):
            document["services"][service_id]["healthcheck"]["start_period"] = value

        return alter

    @staticmethod
    def add_named_volume(document, images):
        document["volumes"] = {"data": {}}


class ImageTagTests(unittest.TestCase):
    def setUp(self):
        self.servers = load_script()
        self.directory = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.directory)

    def copy_tree(self, name):
        root = os.path.join(self.directory, name)
        remote = os.path.join(root, "tools", "remote")
        shutil.copytree(IMAGES, os.path.join(remote, "images"))
        shutil.copyfile(os.path.join(REMOTE, "compose.yml"), os.path.join(remote, "compose.yml"))
        return root

    @staticmethod
    def flip_last_byte(path):
        with open(path, "rb") as f:
            data = bytearray(f.read())
        data[-1] ^= 0x01
        with open(path, "wb") as f:
            f.write(bytes(data))

    def test_one_changed_byte_changes_the_tag(self):
        first, second = self.copy_tree("first"), self.copy_tree("second")
        tag = self.servers.image_tag(first)
        self.assertRegex(tag, r"^[0-9a-f]{12}$")
        self.assertEqual(tag, self.servers.image_tag(second))

        dockerfile = os.path.join(second, "tools", "remote", "images", "dropbear", "Dockerfile")
        self.flip_last_byte(dockerfile)
        self.assertNotEqual(tag, self.servers.image_tag(second))
        self.flip_last_byte(dockerfile)
        self.assertEqual(tag, self.servers.image_tag(second))

        self.flip_last_byte(os.path.join(second, "tools", "remote", "compose.yml"))
        self.assertNotEqual(tag, self.servers.image_tag(second))


class ListTests(unittest.TestCase):
    def test_list_prints_the_services_without_docker(self):
        servers = load_script()

        def refuse(command, seconds, **options):
            raise AssertionError(f"list ran {command}")

        servers.run = refuse
        output = io.StringIO()
        with contextlib.redirect_stdout(output):
            code = servers.main(["list"])
        self.assertEqual(0, code)
        expected = [
            f"{service_id} {labels['darkraise.software']} {labels['darkraise.version']} {labels['darkraise.port']}"
            for service_id, labels in SERVICES.items()
        ]
        self.assertEqual(expected, output.getvalue().splitlines())


if __name__ == "__main__":
    unittest.main()
