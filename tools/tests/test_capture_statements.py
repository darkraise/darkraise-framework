import os
import subprocess
import sys
import tempfile
import unittest

TOOLS = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCRIPT = os.path.join(TOOLS, "data", "capture_statements.py")


def capture(log_text, *arguments):
    with tempfile.TemporaryDirectory() as directory:
        log = os.path.join(directory, "server.log")
        out = os.path.join(directory, "statements.txt")
        with open(log, "w", encoding="utf-8") as handle:
            handle.write(log_text)
        subprocess.run([sys.executable, SCRIPT, "--log", log, "--out", out, *arguments], check=True, timeout=60)
        with open(out, encoding="utf-8") as handle:
            return handle.read().splitlines()


class CaptureStatementsTests(unittest.TestCase):
    def test_extracts_and_normalises(self):
        log = (
            "2026-12-10 10:00:00.000 UTC [41] LOG:  statement: SELECT 1\n"
            '2026-12-10 10:00:00.001 UTC [41] LOG:  execute s1: SELECT * FROM "s_0a1b"."T"\n'
            "2026-12-10 10:00:00.002 UTC [41] DETAIL:  parameters: $1 = '7'\n"
            '2026-12-10 10:00:00.003 UTC [42] LOG:  statement: CREATE SCHEMA "s_ff00"\n'
            "2026-12-10 10:00:00.004 UTC [41] LOG:  statement: SELECT 1\n"
            "2026-12-10 10:00:00.005 UTC [43] LOG:  database system is ready to accept connections\n"
        )
        self.assertEqual(
            ['CREATE SCHEMA "<scope>"', 'SELECT * FROM "<scope>"."T"', "SELECT 1"],
            capture(log),
        )

    def test_multiline_statement(self):
        log = (
            "2026-12-10 10:00:00.000 UTC [41] LOG:  execute <unnamed>: SELECT \"t0\".\"Id\"\n"
            "\tFROM \"drt_00ff\".\"Order\" AS \"t0\"\n"
            "\t  WHERE \"t0\".\"Id\" = $1\n"
            "2026-12-10 10:00:00.001 UTC [41] LOG:  statement: DROP DATABASE \"darkraise_test_1a2b\"\n"
        )
        self.assertEqual(
            [
                'DROP DATABASE "<scope>"',
                'SELECT "t0"."Id" FROM "<scope>"."Order" AS "t0" WHERE "t0"."Id" = $1',
            ],
            capture(log),
        )

    def test_mysql_general_log(self):
        log = (
            "/usr/sbin/mysqld, Version: 8.4.13 (MySQL Community Server - GPL). started with:\n"
            "Time                 Id Command    Argument\n"
            "2026-12-17T01:00:00.000001Z\t   10 Connect\tdarkraise@172.17.0.1 on darkraise_test using SSL/TLS\n"
            "2026-12-17T01:00:00.000002Z\t   10 Query\tCREATE DATABASE `s_0a1b`\n"
            "2026-12-17T01:00:00.000003Z\t   10 Prepare\tSELECT `t0`.`Id`\n"
            "FROM `s_0a1b`.`T` AS `t0`\n"
            "WHERE `t0`.`Id` = ?\n"
            "2026-12-17T01:00:00.000004Z\t   10 Execute\tSELECT `t0`.`Id`\n"
            "FROM `s_0a1b`.`T` AS `t0`\n"
            "WHERE `t0`.`Id` = 7\n"
            "2026-12-17T01:00:00.000005Z\t   10 Close stmt\t\n"
            "2026-12-17T01:00:00.000006Z\t   10 Quit\t\n"
        )
        self.assertEqual(
            ["CREATE DATABASE `<scope>`", "SELECT `t0`.`Id` FROM `<scope>`.`T` AS `t0` WHERE `t0`.`Id` = ?"],
            capture(log, "--server", "mysql"),
        )

    def test_no_statement_fails(self):
        with tempfile.TemporaryDirectory() as directory:
            log = os.path.join(directory, "server.log")
            out = os.path.join(directory, "statements.txt")
            with open(log, "w", encoding="utf-8") as handle:
                handle.write("2026-12-10 10:00:00.000 UTC [43] LOG:  database system is ready to accept connections\n")
            run = subprocess.run(
                [sys.executable, SCRIPT, "--log", log, "--out", out], capture_output=True, text=True, timeout=60
            )
            self.assertEqual(1, run.returncode)
            self.assertIn("log_statement", run.stderr)
            self.assertFalse(os.path.exists(out))


if __name__ == "__main__":
    unittest.main()
