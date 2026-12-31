"""Focused local registration HTTP checks using one disposable MySQL instance.

Run only inside the project's monitored development reservation. This script
never connects to an existing database, copies GameData, or changes URL ACLs.
The selected broker port must already be usable by the current Windows user.
"""

import argparse
import ctypes
from ctypes import wintypes
import hashlib
import http.cookiejar
import json
import os
from pathlib import Path
import re
import secrets
import socket
import struct
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid


MIB = 1024 * 1024
SCHEMA_FILES = ("login.sql", "aorebirth_identity.sql", "account_sanctions.sql")


def listener_owners(port):
    """Read Windows IPv4 listener PIDs without touching their processes."""
    api = ctypes.windll.iphlpapi.GetExtendedTcpTable
    api.argtypes = (ctypes.c_void_p, ctypes.POINTER(wintypes.ULONG), wintypes.BOOL,
                    wintypes.ULONG, wintypes.ULONG, wintypes.ULONG)
    api.restype = wintypes.ULONG
    for _ in range(3):
        size = wintypes.ULONG()
        result = api(None, ctypes.byref(size), False, socket.AF_INET, 3, 0)
        if result not in (0, 122):
            raise RuntimeError(f"Cannot read listener ownership ({result})")
        table = ctypes.create_string_buffer(size.value)
        result = api(table, ctypes.byref(size), False, socket.AF_INET, 3, 0)
        if result == 122:
            continue
        if result:
            raise RuntimeError(f"Cannot read listener ownership ({result})")
        count = struct.unpack_from("<I", table.raw)[0]
        rows = (struct.unpack_from("<6I", table.raw, 4 + index * 24) for index in range(count))
        return {row[5] for row in rows if socket.ntohs(row[2] & 65535) == port}
    raise RuntimeError("Listener table changed repeatedly")


def clean_environment():
    return {key: value for key, value in os.environ.items()
            if not key.upper().startswith(("AO_REBIRTH_", "AOREBIRTH_", "MYSQL_"))}


class OwnedProcess:
    def __init__(self, command, root, log, environment=None):
        self.log = log
        self.process = subprocess.Popen(command, cwd=root, env=environment or clean_environment(),
                                        stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                                        stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW)
        self.reader = threading.Thread(target=self.capture, daemon=True)
        self.reader.start()

    def capture(self):
        # Continue draining after the limit; a verbose child cannot fill disk or block.
        remaining = 256 * 1024
        with self.log.open("wb") as output:
            while data := self.process.stdout.read(4096):
                output.write(data[:remaining])
                remaining = max(0, remaining - len(data))

    def wait(self, timeout):
        code = self.process.wait(timeout=timeout)
        self.reader.join(timeout=3)
        return code

    def stop(self):
        if self.process.poll() is None:
            # Popen retains the exact Windows process handle. Never kill by name/port.
            self.process.kill()
        return self.wait(10)


class RegistrationFixture:
    def __init__(self, args):
        self.args = args
        self.root = args.fixture_root.resolve()
        artifact_root = Path(os.environ["AO_REBIRTH_TEST_ARTIFACTS"]).resolve()
        if self.root == artifact_root or not self.root.is_relative_to(artifact_root):
            raise ValueError("Fixture root must be a new child of AO_REBIRTH_TEST_ARTIFACTS")
        if self.root.exists():
            raise ValueError("Fixture root already exists; no existing database will be used")
        if sys.platform != "win32":
            raise ValueError("This fixture requires Windows")
        self.mysql_exe = (args.mysql_root / "bin/mysqld.exe").resolve(strict=True)
        self.client_exe = (args.mysql_root / "bin/mysql.exe").resolve(strict=True)
        self.broker_exe = args.broker_executable.resolve(strict=True)
        self.tables = args.repository_root.resolve() / "AORebirth/Libraries/Source/AORebirth.Database/SqlTables"
        for name in SCHEMA_FILES:
            (self.tables / name).resolve(strict=True)
        if listener_owners(args.broker_port):
            raise ValueError("Fixture broker port is occupied; no existing service was changed")
        self.root.mkdir(parents=True)
        (self.root / "tmp").mkdir()
        self.deadline = time.monotonic() + 240
        self.schema = "aor_regtest_" + uuid.uuid4().hex[:12]
        self.checks = []
        self.children = []
        self.mysql = None
        self.broker = None
        self.broker_generation = 0
        self.password = secrets.token_urlsafe(20)
        self.receipt = {"result": "FAIL", "schemaOwners": list(SCHEMA_FILES), "checks": self.checks,
                        "brokerSha256": hashlib.sha256(self.broker_exe.read_bytes()).hexdigest(),
                        "mysqlSha256": hashlib.sha256(self.mysql_exe.read_bytes()).hexdigest()}
        with socket.socket() as reservation:
            reservation.bind(("127.0.0.1", 0))
            self.db_port = reservation.getsockname()[1]
        self.receipt.update(databasePort=self.db_port, brokerPort=args.broker_port, schema=self.schema)

    def timeout(self, maximum=15):
        remaining = self.deadline - time.monotonic()
        if remaining <= 0:
            raise TimeoutError("Registration fixture exceeded its four-minute operation budget")
        return min(maximum, remaining)

    def check(self, name, condition):
        if not condition:
            raise AssertionError(name)
        self.checks.append(name)
        print("PASS " + name, flush=True)

    def size(self):
        total = sum(path.stat().st_size for path in self.root.rglob("*") if path.is_file())
        self.receipt["fixtureBytes"] = total
        if total > 192 * MIB:
            raise RuntimeError("Fixture exceeded its reserved 192 MiB data/log allowance")

    def spawn(self, command, label, environment=None):
        child = OwnedProcess(command, self.root, self.root / (label + ".log"), environment)
        self.children.append(child)
        return child

    def sql(self, sql, select_schema=True, cleanup=False):
        if self.mysql is None or listener_owners(self.db_port) != {self.mysql.process.pid}:
            raise RuntimeError("SQL refused: listener is not this fixture's retained MySQL process")
        command = [str(self.client_exe), "--no-defaults", "--protocol=TCP", "--host=127.0.0.1",
                   f"--port={self.db_port}", "--user=root", "--connect-timeout=2", "--batch",
                   "--raw", "--skip-column-names", "--default-character-set=utf8mb4"]
        if select_schema:
            command.append("--database=" + self.schema)
        result = subprocess.run(command, input=sql, text=True, encoding="utf-8", capture_output=True,
                                env=clean_environment(), cwd=self.root,
                                timeout=10 if cleanup else self.timeout(),
                                creationflags=subprocess.CREATE_NO_WINDOW)
        if result.returncode:
            raise RuntimeError("Fixture SQL failed: " + result.stderr[:400])
        return result.stdout.strip()

    def initialize(self):
        version = subprocess.run([str(self.mysql_exe), "--no-defaults", "--version"],
                                 cwd=self.root, env=clean_environment(), text=True,
                                 capture_output=True, timeout=self.timeout(10),
                                 creationflags=subprocess.CREATE_NO_WINDOW)
        match = re.search(r"\bVer\s+(\d+)\.(\d+)\.(\d+)", version.stdout)
        if version.returncode or match is None:
            raise RuntimeError("Cannot identify the immutable MySQL test executable")
        selected_version = tuple(map(int, match.groups()))
        if not (8, 0, 30) <= selected_version < (9, 0, 0):
            raise RuntimeError("Small redo-capacity fixture requires MySQL 8.0.30 or later in the 8.x series")
        self.receipt["mysqlVersion"] = version.stdout.strip()
        root_value = self.root.as_posix()
        basedir = self.args.mysql_root.resolve().as_posix()
        if any(character in root_value + basedir for character in ('"', "\n", "\r")):
            raise ValueError("Unsupported fixture path")
        options = self.root / "mysql.ini"
        options.write_text(
            f'[mysqld]\nbasedir="{basedir}"\ndatadir="{root_value}/data"\n'
            f'tmpdir="{root_value}/tmp"\nport={self.db_port}\nbind-address=127.0.0.1\n'
            'mysqlx=0\nskip-log-bin\nlocal-infile=0\nperformance_schema=OFF\n'
            'innodb_buffer_pool_size=8M\ninnodb_redo_log_capacity=8M\nmax_connections=10\n',
            encoding="utf-8")
        command = [str(self.mysql_exe), "--defaults-file=" + str(options)]
        initialize = self.spawn(command + ["--initialize-insecure", "--console"], "mysql-initialize")
        if initialize.wait(self.timeout(120)) != 0:
            raise RuntimeError("Fixture MySQL initialization failed; inspect mysql-initialize.log")
        self.size()
        self.mysql = self.spawn(command + ["--no-monitor", "--console"], "mysql-server")
        while listener_owners(self.db_port) != {self.mysql.process.pid}:
            if self.mysql.process.poll() is not None:
                raise RuntimeError("Fixture MySQL exited; inspect mysql-server.log")
            self.timeout()
            time.sleep(0.1)
        self.sql("CREATE DATABASE `" + self.schema + "` CHARACTER SET utf8mb4;", select_schema=False)
        settings = self.sql("SELECT @@version,@@innodb_redo_log_capacity,@@innodb_buffer_pool_size,@@performance_schema;")
        fields = settings.split("\t")
        self.check("small MySQL settings are effective", len(fields) == 4 and fields[1:] == [str(8 * MIB), str(8 * MIB), "0"])
        self.receipt["effectiveMySqlSettings"] = dict(zip(
            ("version", "redoCapacityBytes", "bufferPoolBytes", "performanceSchema"), fields))
        # Exact existing table owners; no whole game schema or existing DB is imported.
        for name in SCHEMA_FILES:
            self.sql((self.tables / name).read_text(encoding="utf-8-sig"))
        self.size()

    def broker_environment(self, local=True, connection=None, prefix=None):
        environment = clean_environment()
        environment["AO_REBIRTH_MYSQL_CONNECTION"] = connection or (
            f"Server=127.0.0.1;Port={self.db_port};Database={self.schema};User ID=root;"
            "Password=;AllowPublicKeyRetrieval=True;")
        environment["AOREBIRTH_ACCOUNT_BROKER_URL"] = prefix or f"http://127.0.0.1:{self.args.broker_port}/"
        if local:
            environment["AOREBIRTH_ACCOUNT_BROKER_LOCAL_REGISTRATION"] = "1"
            # This fixture explicitly trusts its loopback proxy for the forwarded-client negative case.
            environment["AOREBIRTH_ACCOUNT_BROKER_TRUSTED_PROXY_CIDRS"] = "127.0.0.1/32"
        return environment

    def request(self, path, values=None, headers=None):
        data = None if values is None else urllib.parse.urlencode(values).encode("ascii")
        request = urllib.request.Request(self.base_url + path, data=data, headers=headers or {})
        if data is not None:
            request.add_header("Content-Type", "application/x-www-form-urlencoded")
        request.add_header("Connection", "close")
        try:
            response = self.http.open(request, timeout=self.timeout())
        except urllib.error.HTTPError as error:
            response = error
        with response:
            return response.status, response.read().decode("utf-8")

    def start_broker(self, local=True):
        self.stop_broker()
        self.broker_generation += 1
        self.base_url = f"http://127.0.0.1:{self.args.broker_port}"
        self.http = urllib.request.build_opener(urllib.request.ProxyHandler({}),
                                               urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
        self.broker = self.spawn([str(self.broker_exe)], f"broker-{self.broker_generation}",
                                 self.broker_environment(local))
        until = time.monotonic() + self.timeout(15)
        while time.monotonic() < until:
            if self.broker.process.poll() is not None:
                raise RuntimeError("Fixture broker exited; inspect its log and existing loopback URL ACL")
            try:
                status, body = self.request("/health")
                if status == 200 and json.loads(body).get("ok") is True:
                    return
            except (OSError, ValueError):
                time.sleep(0.1)
        raise TimeoutError("Fixture broker did not become ready")

    def stop_broker(self):
        if self.broker is not None:
            self.broker.stop()
            self.broker = None
            until = time.monotonic() + 5
            while listener_owners(self.args.broker_port):
                if time.monotonic() >= until:
                    raise RuntimeError("Fixture broker listener did not release; no other owner was stopped")
                time.sleep(0.1)

    def register(self, username, email, key, html=False, password=None):
        status, body = self.request("/api/csrf")
        if status != 200:
            raise RuntimeError("Cannot obtain fixture registration CSRF token")
        values = {"csrf": json.loads(body)["csrf"], "idempotencyKey": key,
                  "username": username, "email": email, "password": password or self.password}
        status, body = self.request("/register" if html else "/api/register", values)
        return status, body if html else json.loads(body)

    def validations(self):
        email = "shared-local@example.invalid"
        self.start_broker()
        status, page = self.request("/register")
        self.check("local form explains shared emails", status == 200 and "same email for multiple local accounts" in page)
        status, result = self.register("LocalA123", email, "local-a")
        self.check("first local account created", status == 201 and result.get("ok") is True)
        original_id = self.sql("SELECT Id FROM login WHERE Username='LocalA123';")
        status, result = self.register("LocalA123", email, "local-a")
        self.check("idempotent retry succeeds", status == 201 and result.get("ok") is True)
        self.check("idempotent retry retains game account", self.sql("SELECT Id FROM login WHERE Username='LocalA123';") == original_id)
        status, result = self.register("LocalB123", email, "local-b")
        self.check("second local account shares email", status == 201 and result.get("ok") is True)
        joined = (" FROM login l JOIN account_game_mappings m ON m.GameAccountId=l.Id "
                  "JOIN account_identities i ON i.IdentityId=m.IdentityId "
                  "WHERE l.Username IN ('LocalA123','LocalB123')")
        counts = self.sql("SELECT COUNT(DISTINCT l.Id),COUNT(DISTINCT i.IdentityId),"
                          "SUM(l.Email='shared-local@example.invalid'),"
                          "SUM(i.CanonicalEmail IS NULL AND i.NormalizedEmail IS NULL)" + joined)
        self.check("distinct accounts preserve real email and paired-null identity email", counts == "2\t2\t2\t2")
        self.check("idempotency creates only two provisioning jobs", self.sql(
            "SELECT COUNT(*) FROM account_provisioning_jobs WHERE RequestedNormalizedUsername IN ('locala123','localb123');") == "2")
        status, page = self.register("LocalA123", email, "duplicate-local-a", html=True)
        self.check("duplicate username has actionable form error", status == 200 and "username is already registered" in page)
        status, page = self.register("Bad!", email, "invalid-user", html=True)
        self.check("invalid input has actionable form error", status == 200 and "6 to 32 letters and numbers" in page)
        status, result = self.request("/api/register", {}, {"X-Forwarded-For": "203.0.113.8"})
        self.check("nonlocal forwarded request rejected", status == 403 and json.loads(result).get("error") == "LOCAL_REGISTRATION_ONLY")
        self.stop_broker()
        for label, connection, prefix in (
                ("remote-database", "Server=203.0.113.8;Database=unused;User ID=unused;", None),
                ("private-listener", None, f"http://10.1.2.3:{self.args.broker_port}/")):
            environment = self.broker_environment(connection=connection, prefix=prefix)
            environment["AOREBIRTH_ACCOUNT_BROKER_ALLOW_PRIVATE_BIND"] = "true"
            refusal = self.spawn([str(self.broker_exe)], label, environment)
            self.check(label + " local-mode startup refused", refusal.wait(self.timeout(10)) == 2)
        self.start_broker(local=False)
        status, result = self.register("WebUser123", email, "web-first")
        self.check("default website account can claim email", status == 201 and result.get("ok") is True)
        status, result = self.register("WebOther123", email, "web-duplicate-email")
        self.check("default website duplicate email remains rejected", status == 409 and result.get("error") == "EMAIL_EXISTS")
        status, page = self.register("WebOther123", email, "web-duplicate-html", html=True)
        self.check("public form retains generic failure", status == 200 and "Registration could not be completed." in page
                   and "email already" not in page.lower())
        self.start_broker()
        status, result = self.register("LocalC123", email, "local-with-web-owner")
        self.check("local account shares an existing website identity email", status == 201 and result.get("ok") is True)
        owner = self.sql("SELECT COUNT(*) FROM account_identities WHERE CanonicalUsername='WebUser123' "
                         "AND CanonicalEmail='shared-local@example.invalid' AND NormalizedEmail='shared-local@example.invalid';")
        self.check("existing website email owner remains unchanged", owner == "1")
        self.sql("INSERT INTO account_provisioning_jobs "
                 "(IdempotencyKeyHash,RequestedNormalizedUsername,RequestedNormalizedEmail,ProvisioningState,ProvisioningStep) "
                 "VALUES(UNHEX(SHA2('pending-local',256)),'localpending123','shared-local@example.invalid','GameAccountPending',20);")
        status, result = self.register("LocalPending123", email, "pending-local")
        self.check("pending local registration resumes with shared email", status == 201 and result.get("ok") is True)
        pending = self.sql("SELECT COUNT(*) FROM login l JOIN account_game_mappings m ON m.GameAccountId=l.Id "
                           "JOIN account_identities i ON i.IdentityId=m.IdentityId WHERE l.Username='LocalPending123' "
                           "AND l.Email='shared-local@example.invalid' AND i.CanonicalEmail IS NULL AND i.NormalizedEmail IS NULL;")
        self.check("resumed registration preserves contact email and null identity pair", pending == "1")
        self.size()

    def cleanup(self):
        self.stop_broker()
        if self.mysql is not None and self.mysql.process.poll() is None:
            self.sql("SHUTDOWN;", select_schema=False, cleanup=True)
            self.check("owned fixture MySQL shuts down cleanly", self.mysql.wait(20) == 0)
        for child in self.children:
            if child.process.poll() is None:
                child.stop()

    def run(self):
        started = time.monotonic()
        try:
            self.initialize()
            self.validations()
            self.receipt["result"] = "PASS"
        except Exception as error:
            self.receipt.update(result="FAIL", failure=type(error).__name__ + ": " + str(error))
        finally:
            try:
                self.cleanup()
            except Exception as error:
                self.receipt.update(result="FAIL", cleanupFailure=type(error).__name__ + ": " + str(error))
                for child in self.children:
                    if child.process.poll() is None:
                        child.stop()
            self.receipt["elapsedSeconds"] = round(time.monotonic() - started, 3)
            self.receipt["fixtureBytes"] = sum(path.stat().st_size for path in self.root.rglob("*") if path.is_file())
            self.receipt["ownedProcessesExited"] = all(child.process.poll() is not None for child in self.children)
            receipt = self.root / "registration-validation.json"
            receipt.write_text(json.dumps(self.receipt, indent=2) + "\n", encoding="utf-8")
            print("REGISTRATION_VALIDATION_RECEIPT=" + str(receipt), flush=True)
            print("REGISTRATION_VALIDATION=" + self.receipt["result"], flush=True)
        return 0 if self.receipt["result"] == "PASS" else 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repository-root", type=Path, default=Path(__file__).resolve().parents[3])
    parser.add_argument("--mysql-root", required=True, type=Path)
    parser.add_argument("--broker-executable", required=True, type=Path)
    parser.add_argument("--fixture-root", required=True, type=Path)
    parser.add_argument("--broker-port", type=int, default=7510)
    return RegistrationFixture(parser.parse_args()).run()


if __name__ == "__main__":
    sys.exit(main())
