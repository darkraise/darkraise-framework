import json
import os
import unittest

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RECORD = os.path.join(TOOLS, "remote", "offers.json")
COMPOSE = os.path.join(TOOLS, "remote", "compose.yml")
MODERN = os.path.join(TOOLS, "remote", "modern.json")

# Modern's lists, from programme spec §4.4 (docs/dforge/specs/2026-12-07-remote-module-design.md).
MODERN_KEX = {
    "mlkem768x25519-sha256",
    "curve25519-sha256",
    "curve25519-sha256@libssh.org",
    "ecdh-sha2-nistp256",
    "ecdh-sha2-nistp384",
    "ecdh-sha2-nistp521",
}
MODERN_HOST_KEYS = {
    "ssh-ed25519",
    "ecdsa-sha2-nistp256",
    "ecdsa-sha2-nistp384",
    "ecdsa-sha2-nistp521",
    "rsa-sha2-512",
    "rsa-sha2-256",
    "sk-ssh-ed25519@openssh.com",
    "sk-ecdsa-sha2-nistp256@openssh.com",
    "ssh-ed25519-cert-v01@openssh.com",
    "ecdsa-sha2-nistp256-cert-v01@openssh.com",
    "ecdsa-sha2-nistp384-cert-v01@openssh.com",
    "ecdsa-sha2-nistp521-cert-v01@openssh.com",
    "rsa-sha2-512-cert-v01@openssh.com",
    "rsa-sha2-256-cert-v01@openssh.com",
    "sk-ssh-ed25519-cert-v01@openssh.com",
    "sk-ecdsa-sha2-nistp256-cert-v01@openssh.com",
}
MODERN_AEAD = {"aes256-gcm@openssh.com", "aes128-gcm@openssh.com", "chacha20-poly1305@openssh.com"}
MODERN_CTR = {"aes256-ctr", "aes128-ctr"}
MODERN_MACS = {"hmac-sha2-512-etm@openssh.com", "hmac-sha2-256-etm@openssh.com"}
CHACHA = "chacha20-poly1305@openssh.com"
# Names among a client's key exchanges that are none: it takes extension messages, and it has strict key exchange.
CLIENT_MARKERS = {"ext-info-c", "kex-strict-c", "kex-strict-c-v00@openssh.com"}


def read_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


def is_legacy(service):
    """Whether a service of the compose file is an old release, which has nothing of Modern's but the counter mode."""
    return service["labels"].get("darkraise.profile", "modern") == "legacy"


def shared_with_modern(entry):
    """What a server's record entry shares with Modern, per kind; ChaCha20 counts only under strict key exchange."""
    aead = [c for c in entry["ciphers"] if c in MODERN_AEAD and (c != CHACHA or entry["strictKex"])]
    macs = [m for m in entry["macs"] if m in MODERN_MACS]
    ctr = [c for c in entry["ciphers"] if c in MODERN_CTR] if macs else []
    return {
        "kex": [k for k in entry["kex"] if k in MODERN_KEX],
        "hostKeys": [h for h in entry["hostKeys"] if h in MODERN_HOST_KEYS],
        "ciphers": aead + ctr,
    }


class RecordTests(unittest.TestCase):
    def record(self):
        self.assertTrue(os.path.isfile(RECORD), f"the record {RECORD} is missing")
        return read_json(RECORD)

    def test_the_record_names_exactly_the_services(self):
        self.assertEqual(sorted(self.record()), sorted(read_json(COMPOSE)["services"]))

    def test_what_each_server_offers(self):
        record = self.record()
        newest = record["openssh-10.6"]
        self.assertIn("mlkem768x25519-sha256", newest["kex"])
        self.assertIs(newest["strictKex"], True)

        older = record["openssh-8.9"]
        self.assertIs(older["strictKex"], False)
        self.assertEqual([k for k in older["kex"] if "mlkem" in k], [])
        self.assertNotIn("mlkem", older["kex"][0])
        self.assertNotIn("sntrup", older["kex"][0])

        self.assertIs(record["dropbear-2026.94"]["strictKex"], True)
        self.assertIs(record["dropbear-2013.60"]["strictKex"], False)

    def test_both_openssh_servers_offer_a_certificate_over_each_host_key(self):
        for server_id, entry in self.record().items():
            plain = {name for name in entry["hostKeys"] if "-cert-v01@" not in name}
            certified = {name.partition("-cert-v01@")[0] for name in entry["hostKeys"] if "-cert-v01@" in name}
            with self.subTest(server_id):
                self.assertEqual(plain if server_id.startswith("openssh") else set(), certified)

    def test_a_legacy_server_shares_nothing_with_modern_but_counter_mode(self):
        old = [server_id for server_id, service in read_json(COMPOSE)["services"].items() if is_legacy(service)]
        self.assertEqual(["dropbear-2013.60"], old)
        for server_id in old:
            entry = self.record()[server_id]
            with self.subTest(server_id):
                self.assertEqual({"kex": [], "hostKeys": [], "ciphers": []}, shared_with_modern(entry))
                self.assertEqual(set(), MODERN_MACS & set(entry["macs"]))
                self.assertEqual(set(), MODERN_AEAD & set(entry["ciphers"]))
                self.assertEqual(MODERN_CTR, MODERN_CTR & set(entry["ciphers"]))

    def assert_shares_modern(self, server_id):
        shared = shared_with_modern(self.record()[server_id])
        for kind, names in shared.items():
            self.assertTrue(names, f"{server_id} shares no {kind} with Modern")

    def test_openssh_10_6_shares_modern(self):
        self.assert_shares_modern("openssh-10.6")

    def test_openssh_8_9_shares_modern(self):
        self.assert_shares_modern("openssh-8.9")

    def test_dropbear_2026_94_shares_modern(self):
        self.assert_shares_modern("dropbear-2026.94")


class ModernTests(unittest.TestCase):
    def test_these_lists_are_the_ones_the_client_audit_compares_with(self):
        profile = read_json(MODERN)
        self.assertEqual(MODERN_KEX | CLIENT_MARKERS, set(profile["kex"]))
        self.assertEqual(MODERN_HOST_KEYS, set(profile["hostKeys"]))
        self.assertEqual(MODERN_AEAD | MODERN_CTR, set(profile["ciphers"]))
        self.assertEqual(MODERN_MACS, set(profile["macs"]))


class SharedWithModernTests(unittest.TestCase):
    BASE = {"kex": ["curve25519-sha256"], "hostKeys": ["ssh-ed25519"], "macs": []}

    def test_chacha_counts_only_under_strict_key_exchange(self):
        entry = dict(self.BASE, ciphers=[CHACHA], strictKex=False)
        self.assertEqual(shared_with_modern(entry)["ciphers"], [])
        self.assertEqual(shared_with_modern(dict(entry, strictKex=True))["ciphers"], [CHACHA])

    def test_a_counter_cipher_needs_a_modern_mac(self):
        entry = dict(self.BASE, ciphers=["aes128-ctr"], strictKex=True, macs=["hmac-sha2-256"])
        self.assertEqual(shared_with_modern(entry)["ciphers"], [])
        entry["macs"] = ["hmac-sha2-256-etm@openssh.com"]
        self.assertEqual(shared_with_modern(entry)["ciphers"], ["aes128-ctr"])


if __name__ == "__main__":
    unittest.main()
