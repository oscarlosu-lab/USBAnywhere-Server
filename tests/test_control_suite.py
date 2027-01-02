#!/usr/bin/env python3
"""
USBAnywhere Control Suite - Automated Unit & Integration Tests
Validates the unified usbanywhere-ctl management tool across macOS and Linux.
"""
import os
import sys
import subprocess
import json
import unittest

import importlib.machinery
import importlib.util
from unittest import mock

SCRIPT_PATH = os.path.join(os.path.dirname(__file__), "..", "scripts", "usbanywhere-ctl")


def _load_ctl_module():
    loader = importlib.machinery.SourceFileLoader("usbanywhere_ctl_mod", SCRIPT_PATH)
    spec = importlib.util.spec_from_loader("usbanywhere_ctl_mod", loader)
    mod = importlib.util.module_from_spec(spec)
    loader.exec_module(mod)
    return mod

class TestControlSuite(unittest.TestCase):

    def test_script_exists_and_is_executable(self):
        self.assertTrue(os.path.exists(SCRIPT_PATH), f"usbanywhere-ctl not found at {SCRIPT_PATH}")

    def test_status_json_output(self):
        res = subprocess.run([sys.executable, SCRIPT_PATH, "status", "--json"],
                             capture_output=True, text=True, encoding="utf-8", timeout=120)
        self.assertEqual(res.returncode, 0, f"Error running status: {res.stderr}")
        data = json.loads(res.stdout)
        self.assertIn("os", data)
        self.assertIn("service_manager", data)
        self.assertIn("port_active", data)
        self.assertIn("lan_ip", data)
        self.assertIn("devices", data)
        self.assertIsInstance(data["devices"], list)

    def test_doctor_execution(self):
        res = subprocess.run([sys.executable, SCRIPT_PATH, "doctor"],
                             capture_output=True, text=True, encoding="utf-8", timeout=120)
        self.assertEqual(res.returncode, 0, f"Doctor exited with error: {res.stderr}")
        self.assertIn("USBAnywhere System Doctor", res.stdout)
        self.assertIn("Operating System:", res.stdout)

    def test_list_devices(self):
        res = subprocess.run([sys.executable, SCRIPT_PATH, "list"],
                             capture_output=True, text=True, encoding="utf-8", timeout=120)
        self.assertEqual(res.returncode, 0, f"List devices failed: {res.stderr}")
        self.assertIn("Discovered USB Peripherals", res.stdout)

    def test_share_device_linux_fails_when_device_absent(self):
        mod = _load_ctl_module()
        with mock.patch.object(mod.os.path, "exists", return_value=False), \
             mock.patch.object(mod, "_wait_udev_settle"):
            ok = mod._share_device_linux("1-1.3", "/usr/sbin/usbip")
        self.assertFalse(ok)
        self.assertIn("not found on USB bus", mod._last_bind_error.get("1-1.3", ""))

    def test_busid_lock_per_device_serialization(self):
        mod = _load_ctl_module()
        l1 = mod._get_busid_lock("1-1.3")
        l1_again = mod._get_busid_lock("1-1.3")
        l2 = mod._get_busid_lock("1-1.4")
        self.assertIs(l1, l1_again)
        self.assertIsNot(l1, l2)

    def test_pairing_manager_shared_state_file(self):
        import tempfile
        mod = _load_ctl_module()
        with tempfile.TemporaryDirectory() as td:
            sf = os.path.join(td, "pairing_state.json")
            m1 = mod.PairingManager(state_file=sf)
            m2 = mod.PairingManager(state_file=sf)
            code, _ = m1.create_pairing_code()
            ok, tok, _ = m2.verify_pairing_code(code)
            self.assertTrue(ok)
            self.assertTrue(len(tok) == 32)
            ok2, _, _ = m1.verify_pairing_code(code)
            self.assertFalse(ok2)

    def test_handle_control_client_pair_create_loopback_only_and_status_ok(self):
        import socket as _sock
        mod = _load_ctl_module()
        class FakeSock:
            def __init__(self, payload: bytes):
                self._payload = payload
                self.sent = bytearray()
                self.closed = False
            def settimeout(self, t): pass
            def recv(self, n):
                d = self._payload[:n]
                self._payload = self._payload[n:]
                return d
            def sendall(self, d): self.sent.extend(d)
            def close(self): self.closed = True

        with mock.patch.object(mod, "load_policy", return_value={"allow_all_ips": True, "control_token": ""}), \
             mock.patch.object(mod, "ensure_tls_cert", return_value=("", "", "ab" * 32)):
            s_remote = FakeSock(b"PAIR_CREATE\n")
            mod.handle_control_client(s_remote, ("198.51.100.50", 12345))
            resp_r = json.loads(s_remote.sent.decode("utf-8"))
            self.assertEqual(resp_r["status"], "DENIED")

            s_local = FakeSock(b"PAIR_CREATE\n")
            mod.handle_control_client(s_local, ("127.0.0.1", 12345))
            resp_l = json.loads(s_local.sent.decode("utf-8"))
            self.assertEqual(resp_l["status"], "OK")
            self.assertEqual(len(resp_l["code"]), 6)

            s_status = FakeSock(b"STATUS\n")
            mod.handle_control_client(s_status, ("127.0.0.1", 12345))
            resp_s = json.loads(s_status.sent.decode("utf-8"))
            self.assertEqual(resp_s["status"], "OK")

    def test_collect_descriptor_names_reads_sysfs_strings(self):
        import tempfile
        mod = _load_ctl_module()
        with tempfile.TemporaryDirectory() as td:
            def write(rel, text):
                path = os.path.join(td, rel)
                os.makedirs(os.path.dirname(path), exist_ok=True)
                with open(path, "w", encoding="utf-8") as f:
                    f.write(text)
            write("1-1.3/manufacturer", "ACME\x07 Corp\n")
            write("1-1.3/product", "Gadget   3000\n")
            write("1-2/product", "X" * 400)
            write("1-4/idVendor", "1234\n")             # no string descriptors
            iface = "1-1.3:1.0" if os.name != "nt" else "1-1.3-1.0x"  # ":" is invalid on Windows
            write(iface + "/product", "interface node")  # interface nodes are skipped
            write("usb1/product", "xHCI Host Controller") # root hubs are skipped
            names = mod.collect_descriptor_names(td)
        self.assertEqual(names["1-1.3"], {"manufacturer": "ACME Corp", "product": "Gadget 3000"})
        self.assertEqual(len(names["1-2"]["product"]), 126)
        self.assertNotIn("manufacturer", names["1-2"])
        self.assertNotIn("1-4", names)
        self.assertNotIn(iface, names)
        self.assertNotIn("usb1", names)
        self.assertEqual(mod.collect_descriptor_names(os.path.join(td, "missing")), {})

    def test_list_reply_adds_descriptor_names_without_changing_devices(self):
        mod = _load_ctl_module()
        class FakeSock:
            def __init__(self, payload):
                self._payload = payload
                self.sent = bytearray()
            def settimeout(self, t): pass
            def recv(self, n):
                d = self._payload[:n]
                self._payload = self._payload[n:]
                return d
            def sendall(self, d): self.sent.extend(d)
            def close(self): pass
        legacy_line = "  1-1.3    : ACME Corp Gadget 3000 (5555:0001)"
        with mock.patch.object(mod, "load_policy", return_value={"allow_all_ips": True, "control_token": ""}), \
             mock.patch.object(mod, "list_devices", return_value=[legacy_line]), \
             mock.patch.object(mod, "IS_LINUX", True), \
             mock.patch.object(mod, "collect_descriptor_names",
                               return_value={"1-1.3": {"manufacturer": "ACME Corp", "product": "Gadget 3000"}}):
            sock = FakeSock(b"LIST\n")
            mod.handle_control_client(sock, ("127.0.0.1", 12345))
        resp = json.loads(sock.sent.decode("utf-8"))
        self.assertEqual(resp["status"], "OK")
        self.assertEqual(resp["devices"], [legacy_line])  # legacy clients keep parsing this
        self.assertEqual(resp["descriptor_names"]["1-1.3"]["product"], "Gadget 3000")

    def test_mcp_stdout_isolation_on_share(self):
        import io, contextlib, importlib.util
        mcp_path = os.path.join(os.path.dirname(__file__), "..", "scripts", "usbanywhere-mcp.py")
        spec = importlib.util.spec_from_file_location("usbanywhere_mcp_test", mcp_path)
        mcp = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(mcp)

        class FakeCtl:
            @staticmethod
            def share_device(busid, reset_device=False):
                print(f"Device {busid} bound via usbip.")
                return True
        buf = io.StringIO()
        with contextlib.redirect_stdout(buf):
            res = mcp.call_tool("usb_share_device", {"busid": "2-1"}, ctl_mod=FakeCtl())
        self.assertTrue(res["ok"])
        self.assertEqual(buf.getvalue(), "")

    def test_export_diagnostics_bundle_creates_zip_and_redacts_token(self):
        import tempfile
        import zipfile
        mod = _load_ctl_module()
        with tempfile.TemporaryDirectory() as tmpdir:
            out_zip = os.path.join(tmpdir, "diag.zip")
            with mock.patch.object(mod, "load_policy", return_value={"control_token": "TOP_SECRET_123", "protect_hid": True}), \
                 mock.patch.object(mod, "collect_doctor_report", return_value={"os": "Linux", "healthy": True}), \
                 mock.patch.object(mod, "IS_LINUX", False), \
                 mock.patch.object(mod, "IS_MACOS", False):
                zip_path, entries = mod.export_diagnostics_bundle(out_zip)
            self.assertEqual(zip_path, os.path.abspath(out_zip))
            self.assertIn("summary.json", entries)
            self.assertIn("policy_redacted.json", entries)
            with zipfile.ZipFile(zip_path, "r") as zf:
                pol_raw = zf.read("policy_redacted.json").decode("utf-8")
                self.assertNotIn("TOP_SECRET_123", pol_raw)
                self.assertIn("<redacted>", pol_raw)

    def test_parse_version_tuple_and_extract_script_version(self):
        mod = _load_ctl_module()
        self.assertEqual(mod.parse_version_tuple("v3.6.5"), (3, 6, 5))
        self.assertEqual(mod.parse_version_tuple("3.7.0"), (3, 7, 0))
        self.assertTrue(mod.parse_version_tuple("4.0.0") > mod.parse_version_tuple("3.6.5"))
        self.assertEqual(mod.extract_script_version('#!/usr/bin/env python3\nVERSION = "9.8.7"\n'), "9.8.7")
        self.assertEqual(mod.extract_script_version("no version here"), "")

    def test_check_for_update_detects_newer_version_and_rejects_invalid_python(self):
        mod = _load_ctl_module()
        good_remote = '#!/usr/bin/env python3\nVERSION = "9.9.9"\nprint("ok")\n'
        with mock.patch.object(mod, "fetch_url_text", return_value=good_remote):
            info, body = mod.check_for_update()
        self.assertTrue(info["update_available"])
        self.assertEqual(info["remote_version"], "9.9.9")
        self.assertEqual(body, good_remote)

        bad_remote = "#!/usr/bin/env python3\ndef broken(:\n"
        with mock.patch.object(mod, "fetch_url_text", return_value=bad_remote):
            with self.assertRaises(SyntaxError):
                mod.check_for_update()

        with mock.patch.object(mod, "fetch_url_text", return_value="echo not python"):
            with self.assertRaises(ValueError):
                mod.check_for_update()

    def test_run_self_update_check_only_and_up_to_date(self):
        import io, contextlib
        mod = _load_ctl_module()
        same_remote = f'#!/usr/bin/env python3\nVERSION = "{mod.VERSION}"\n'
        buf = io.StringIO()
        with mock.patch.object(mod, "fetch_url_text", return_value=same_remote), \
             contextlib.redirect_stdout(buf):
            ok = mod.run_self_update(check_only=True, json_output=True)
        self.assertTrue(ok)
        payload = json.loads(buf.getvalue())
        self.assertTrue(payload["ok"])
        self.assertFalse(payload["update_available"])

        buf2 = io.StringIO()
        with mock.patch.object(mod, "fetch_url_text", return_value=same_remote), \
             contextlib.redirect_stdout(buf2):
            ok2 = mod.run_self_update(check_only=False, force=False)
        self.assertTrue(ok2)
        self.assertIn("Already up to date", buf2.getvalue())

    def test_run_self_update_declines_without_confirmation(self):
        mod = _load_ctl_module()
        newer_remote = '#!/usr/bin/env python3\nVERSION = "9.9.9"\n'
        with mock.patch.object(mod, "fetch_url_text", return_value=newer_remote) as fetch_mock, \
             mock.patch.object(mod, "IS_LINUX", True), \
             mock.patch.object(mod, "is_root", return_value=True), \
             mock.patch("builtins.input", return_value="n"):
            ok = mod.run_self_update(check_only=False, assume_yes=False)
        self.assertFalse(ok)
        fetch_mock.assert_called_once()

    def test_run_self_update_runs_verified_installer_and_restores_backup_on_failure(self):
        mod = _load_ctl_module()
        newer_remote = '#!/usr/bin/env python3\nVERSION = "9.9.9"\n'
        good_bash = "#!/usr/bin/env bash\necho ok\n"
        fake_res_ok = mock.Mock(returncode=0)
        fake_res_fail = mock.Mock(returncode=1)

        with mock.patch.object(mod, "fetch_url_text", side_effect=[newer_remote, good_bash]), \
             mock.patch.object(mod, "IS_LINUX", True), \
             mock.patch.object(mod, "is_root", return_value=True), \
             mock.patch.object(mod.os.path, "isfile", return_value=False), \
             mock.patch.object(mod.subprocess, "run", return_value=fake_res_ok) as run_mock:
            ok = mod.run_self_update(assume_yes=True)
        self.assertTrue(ok)
        self.assertEqual(run_mock.call_args[0][0][0], "bash")

        with mock.patch.object(mod, "fetch_url_text", side_effect=[newer_remote, good_bash]), \
             mock.patch.object(mod, "IS_LINUX", True), \
             mock.patch.object(mod, "is_root", return_value=True), \
             mock.patch.object(mod.os.path, "isfile", return_value=True), \
             mock.patch.object(mod.shutil, "copy2") as copy_mock, \
             mock.patch.object(mod.subprocess, "run", return_value=fake_res_fail):
            ok_fail = mod.run_self_update(assume_yes=True)
        self.assertFalse(ok_fail)
        self.assertEqual(copy_mock.call_count, 2)

    def test_start_service_recovers_from_timeout_without_traceback(self):
        mod = _load_ctl_module()
        calls = []

        def fake_run_cmd_result(cmd, timeout=30):
            calls.append(cmd)
            if cmd[:2] == ["systemctl", "restart"]:
                return None, "", f"timed out after {timeout}s"
            if cmd[:2] == ["systemctl", "start"]:
                return 0, "", ""
            return 0, "", ""

        with mock.patch.object(mod, "IS_LINUX", True), \
             mock.patch.object(mod, "IS_MACOS", False), \
             mock.patch.object(mod, "is_root", return_value=True), \
             mock.patch.object(mod, "load_policy", return_value={"bind_address": ""}), \
             mock.patch.object(mod, "apply_usbipd_systemd_dropin", return_value="unchanged"), \
             mock.patch.object(mod, "run_cmd_result", side_effect=fake_run_cmd_result):
            ok = mod.start_service()

        self.assertTrue(ok)
        self.assertIn(["systemctl", "restart", "usbipd"], calls)
        self.assertIn(["systemctl", "kill", "-s", "SIGKILL", "usbipd"], calls)
        self.assertIn(["systemctl", "start", "usbipd"], calls)

    def test_share_device_resets_steam_controller_and_unbinds_hid_steam(self):
        import tempfile
        mod = _load_ctl_module()
        with tempfile.TemporaryDirectory() as tmpdir:
            bus_dir = os.path.join(tmpdir, "sys_usb", "1-1.4")
            os.makedirs(bus_dir, exist_ok=True)
            with open(os.path.join(bus_dir, "idVendor"), "w", encoding="utf-8") as f:
                f.write("28de\n")
            with open(os.path.join(bus_dir, "idProduct"), "w", encoding="utf-8") as f:
                f.write("1142\n")

            hid_drv = os.path.join(tmpdir, "hid_steam")
            os.makedirs(hid_drv, exist_ok=True)
            unbind_file = os.path.join(hid_drv, "unbind")
            with open(unbind_file, "w", encoding="utf-8") as f:
                f.write("")
            target_dev = os.path.join(bus_dir, "1-1.4:1.0", "0003:28DE:1142.0001")
            os.makedirs(target_dev, exist_ok=True)
            os.symlink(target_dev, os.path.join(hid_drv, "0003:28DE:1142.0001"))

            self.assertTrue(mod._is_steam_controller_device("1-1.4", sysfs_root=os.path.join(tmpdir, "sys_usb")))
            self.assertTrue(mod._unbind_hid_steam_linux("1-1.4", sysfs_root=os.path.join(tmpdir, "sys_usb"), hid_driver_root=hid_drv))
            with open(unbind_file, "r", encoding="utf-8") as f:
                self.assertEqual(f.read(), "0003:28DE:1142.0001")

        events = []
        with mock.patch.object(mod, "load_policy", return_value={"reset_steam_before_bind": True, "disable_autosuspend": False, "reset_xpad_before_bind": False}), \
             mock.patch.object(mod.os.path, "exists", return_value=True), \
             mock.patch.object(mod, "_wait_udev_settle"), \
             mock.patch.object(mod, "_is_steam_controller_device", return_value=True), \
             mock.patch.object(mod, "_unbind_hid_steam_linux", side_effect=lambda b: events.append(("unbind_steam", b)) or True), \
             mock.patch.object(mod, "_reset_usb_device_linux", side_effect=lambda b: events.append(("reset", b)) or True), \
             mock.patch.object(mod, "_get_usbip_host_status", side_effect=[0, 1]), \
             mock.patch.object(mod.subprocess, "run", return_value=mock.Mock(stdout="bound", returncode=0)):
            ok = mod._share_device_linux("1-1.4", "/usr/sbin/usbip", reset_device=False)

        self.assertTrue(ok)
        self.assertEqual(events, [("unbind_steam", "1-1.4"), ("reset", "1-1.4")])


    def test_multi_user_policy_nicknames_and_occupancy(self):
        mod = _load_ctl_module()
        self.assertEqual("CAD Key #1", mod.sanitize_label("  CAD\r\nKey\t#1  "))
        self.assertEqual("0529:0001:sn01", mod.build_device_nickname_key("0529:0001", "SN01", "1-1"))
        self.assertEqual("bus:1-1", mod.build_device_nickname_key("0529:0001", "6&123&0&1", "1-1"))
        pol = {"device_nicknames": {"0529:0001:sn01": "License A", "bus:1-1": "Fallback B", "0529:0001": "Generic C"}}
        self.assertEqual("License A", mod.resolve_device_nickname(pol, "0529:0001", "SN01", "1-1"))
        self.assertEqual("Fallback B", mod.resolve_device_nickname(pol, "0529:0001", "", "1-1"))
        self.assertEqual("Generic C", mod.resolve_device_nickname(pol, "0529:0001", "", "2-2"))
        tracker = mod.DeviceOccupancyTracker()
        tracker.claim("1-1", "WS-A", "198.51.100.10")
        created, entry, _ = tracker.create_release_request("1-1", "License A", "WS-B", "198.51.100.20")
        self.assertTrue(created)
        polled = tracker.poll_requests("WS-A", "198.51.100.10")
        self.assertEqual(1, len(polled))
        self.assertEqual(entry["request_id"], polled[0]["request_id"])
        found, updated = tracker.respond_release(entry["request_id"], True)
        self.assertTrue(found)
        self.assertEqual("accepted", updated["state"])
        tracker.release("1-1")
        self.assertEqual({}, tracker.snapshot())

    def test_custom_port_parsing_and_systemd_dropin(self):
        mod = _load_ctl_module()
        self.assertEqual(mod.parse_host_port("198.51.100.10"), ("198.51.100.10", 3240))
        self.assertEqual(mod.parse_host_port("198.51.100.10:8000"), ("198.51.100.10", 8000))
        self.assertEqual(mod.parse_host_port("host.local:9001"), ("host.local", 9001))
        self.assertEqual(mod.parse_host_port("[2001:db8::1]:8000"), ("2001:db8::1", 8000))
        self.assertEqual(mod.parse_host_port("[::1]"), ("::1", 3240))
        self.assertIsNone(mod.parse_host_port("198.51.100.10:0"))
        self.assertIsNone(mod.parse_host_port("198.51.100.10:99999"))
        self.assertIsNone(mod.parse_host_port("-evil:8000"))
        self.assertEqual(mod.format_host_port("198.51.100.10", 3240), "198.51.100.10")
        self.assertEqual(mod.format_host_port("198.51.100.10", 8000), "198.51.100.10:8000")
        self.assertEqual(mod.format_host_port("2001:db8::1", 8000), "[2001:db8::1]:8000")
        self.assertEqual(mod.resolve_usbip_port({"usbip_port": 8123}), 8123)
        self.assertEqual(mod.resolve_usbip_port({"usbip_port": 99999}), 3240)
        self.assertIsNone(mod.build_usbipd_systemd_dropin("", usbip_port=3240))
        port_dropin = mod.build_usbipd_systemd_dropin("", usbip_port=8000)
        self.assertIn("--tcp-port 8000", port_dropin)
        self.assertNotIn("BIND_ADDRESS", port_dropin)
        both_dropin = mod.build_usbipd_systemd_dropin("192.0.2.10", usbip_port=8000)
        self.assertIn("--tcp-port 8000", both_dropin)
        self.assertIn("192.0.2.10", both_dropin)

    def test_vhci_port_is_not_replaced_by_remote_tcp_port(self):
        mod = _load_ctl_module()
        out = ("Port 02: <Port in Use> at Full Speed(12Mbps)\n"
               "       unknown vendor : unknown product (3537:1040)\n"
               "       3-3 -> usbip://10.0.0.5:13240/1-1\n")
        entry = mod.parse_client_ports(out)[0]
        self.assertEqual((entry["port"], entry["tcp_port"]), ("2", 13240))
        self.assertTrue(mod._same_remote(entry, "10.0.0.5", "1-1", 13240))
        self.assertFalse(mod._same_remote(entry, "10.0.0.5", "1-1", 3240))
        self.assertTrue(mod._same_remote(entry, "10.0.0.5", "1-1"))

    def test_local_tunnel_never_sends_control_commands_to_this_machine(self):
        mod = _load_ctl_module()
        for tcp_port, expected in ((13240, False), (3240, True)):
            entry = {"port": "1", "ip": "127.0.0.1", "busid": "1-1", "tcp_port": tcp_port, "device": "Mouse"}
            with self.subTest(tcp_port=tcp_port), \
                 mock.patch.object(mod, "read_client_ports", return_value=([entry], "")), \
                 mock.patch.object(mod, "load_client_state", return_value=[]), \
                 mock.patch.object(mod, "save_client_state"), \
                 mock.patch.object(mod, "detach_client_ports", return_value=([entry], [])), \
                 mock.patch.object(mod, "send_control_command", return_value=None) as send, \
                 mock.patch("builtins.print"):
                self.assertTrue(mod._disconnect_locked("1"))
                self.assertEqual(send.called, expected)

    def test_remote_list_through_local_tunnel_shows_the_remote_server(self):
        mod = _load_ctl_module()
        own = {"devices": [{"busid": "9-9", "product": "Own device"}]}
        for target, expected in (("127.0.0.1:13240", False), ("localhost:13240", False), ("127.0.0.1", True)):
            with self.subTest(target=target), \
                 mock.patch.object(mod, "send_control_command", return_value=own) as send, \
                 mock.patch.object(mod.shutil, "which", return_value="/usr/bin/usbip"), \
                 mock.patch.object(mod, "run_cmd", return_value="  1-8: Remote mouse (258a:0029)"), \
                 mock.patch("builtins.print"):
                found = mod.list_remote_devices(target)
                self.assertEqual(send.called, expected)
                self.assertEqual(any("9-9" in d for d in found), expected)
                self.assertEqual(any("Remote mouse" in d for d in found), not expected)

    def _control(self, mod, line, ip):
        """Send one command to the control handler as if it came from 'ip'."""
        sock = mock.MagicMock()
        sock.recv.return_value = (line + "\n").encode("utf-8")
        mod.handle_control_client(sock, (ip, 40000))
        return json.loads(sock.sendall.call_args[0][0].decode("utf-8"))

    def _shared_device(self, mod, folder):
        """Fake usbip-host device plus isolated state: returns a dict whose 'st' is its kernel status."""
        dev = {"st": None}
        def share(busid, reset_device=False, by_owner=True):
            dev["st"] = 1
            return True
        mod._SESSIONS = mod.DeviceSessionRegistry(os.path.join(folder, "run", "sessions.json"))
        for name, value in (
            ("_get_usbip_host_status", lambda busid: dev["st"]),
            ("is_device_export_allowed", lambda busid, *a, **k: (True, "")),
            ("load_policy", lambda *a, **k: mod.DEFAULT_POLICY.copy()),
            ("share_device", share),
            ("is_root", lambda: True),
        ):
            p = mock.patch.object(mod, name, value)
            p.start()
            self.addCleanup(p.stop)
        return dev

    def test_owner_unshare_keeps_the_same_client_away_until_shared_again(self):
        import tempfile
        mod = _load_ctl_module()
        real_share = mod.share_device
        a, b = "198.51.100.10", "198.51.100.11"
        with tempfile.TemporaryDirectory() as td, mock.patch.object(mod, "_CONTROL_RATE_LIMITER", mod.ControlRateLimiter()):
            dev = self._shared_device(mod, td)
            self.assertEqual(self._control(mod, "BIND 1-8", a)["status"], "OK")
            dev["st"] = 2
            # The owner's command is another process: it only shares the state file with the daemon.
            owner = mod.DeviceSessionRegistry(mod._SESSIONS._state_file)
            with mock.patch.object(mod, "_SESSIONS", owner), \
                 mock.patch.object(mod, "_unshare_device_now", return_value=True):
                mod.unshare_device("1-8")
            dev["st"] = None
            denied = self._control(mod, "BIND 1-8", a)
            self.assertEqual((denied["status"], denied["reason"]), ("DENIED", "disconnected_by_owner"))
            self.assertEqual(self._control(mod, "BIND 1-9", a)["status"], "OK")
            with mock.patch.object(mod, "_SESSIONS", owner), \
                 mock.patch.object(mod, "IS_LINUX", False), mock.patch.object(mod, "IS_MACOS", False):
                real_share("1-8")
            self.assertEqual(self._control(mod, "BIND 1-8", a)["status"], "OK")
            # Another client taking the device also lifts it.
            dev["st"] = 2
            owner.stopped_by_owner("1-8")
            dev["st"] = None
            self.assertEqual(self._control(mod, "BIND 1-8", b)["status"], "OK")
            self.assertFalse(mod._SESSIONS.is_blocked("1-8", a))

    def test_remote_release_and_idle_devices_never_block_a_client(self):
        import tempfile
        mod = _load_ctl_module()
        with tempfile.TemporaryDirectory() as td, \
             mock.patch.object(mod, "_unshare_device_now", return_value=True) as release:
            dev = self._shared_device(mod, td)
            for status, by_owner, holder, blocked in (
                (2, False, "198.51.100.10", False),
                (1, True, "198.51.100.10", False),
                (2, True, "127.0.0.1", False),
                (2, True, "::ffff:198.51.100.10", True),
            ):
                with self.subTest(status=status, by_owner=by_owner, holder=holder):
                    mod._SESSIONS.set_holder("1-8", holder)
                    dev["st"] = status
                    mod.unshare_device("1-8", by_owner=by_owner)
                    self.assertEqual(mod._SESSIONS.is_blocked("1-8", holder), blocked)
            # The device could not be released: its client keeps using it as before.
            release.return_value = False
            mod._SESSIONS.set_holder("1-8", "198.51.100.11")
            self.assertFalse(mod.unshare_device("1-8"))
            self.assertFalse(mod._SESSIONS.is_blocked("1-8", "198.51.100.11"))
            self.assertEqual(mod._SESSIONS._load()["holders"]["1-8"], "198.51.100.11")

    def test_client_presence_greets_each_server_until_nothing_is_attached(self):
        import tempfile
        mod = _load_ctl_module()
        used, free = mod.VHCI_ST_USED, {0: {"status": 4, "local_busid": ""}}
        busy = {0: {"status": used, "local_busid": "1-1"}}
        entries = [
            {"ip": "198.51.100.10", "busid": "1-1", "tcp_port": 3240, "state": used},
            {"ip": "198.51.100.10", "busid": "1-2", "tcp_port": 3240, "state": used},
            {"ip": "127.0.0.1", "busid": "1-3", "tcp_port": 13240, "state": used},
            {"ip": "198.51.100.20", "busid": "1-4", "tcp_port": 3240, "state": mod.VHCI_ST_ERROR},
        ]
        fcntl = mock.Mock(LOCK_EX=2, LOCK_NB=4)
        with tempfile.TemporaryDirectory() as td, \
             mock.patch.dict(sys.modules, {"fcntl": fcntl}), \
             mock.patch.object(mod, "CLIENT_RUN_DIR", td), \
             mock.patch.object(mod, "PRESENCE_LOCK_FILE", os.path.join(td, "presence.lock")), \
             mock.patch.object(mod, "read_vhci_status", side_effect=[busy, busy, free]), \
             mock.patch.object(mod, "read_client_ports", side_effect=[(entries, None), ([], "busy")]), \
             mock.patch.object(mod, "send_control_command") as send, \
             mock.patch.object(mod.time, "sleep"):
            self.assertTrue(mod.run_client_presence())
        # Once per server, not through the tunnel, and a failed listing does not silence it.
        self.assertEqual([c.args[0] for c in send.call_args_list], ["198.51.100.10"] * 2)
        self.assertTrue(send.call_args.args[1].startswith("POLL_REQUESTS"))

    def test_a_client_cannot_take_or_release_a_device_in_use_by_another(self):
        import tempfile
        mod = _load_ctl_module()
        a, b = "198.51.100.10", "198.51.100.11"
        with tempfile.TemporaryDirectory() as td, \
             mock.patch.object(mod, "_CONTROL_RATE_LIMITER", mod.ControlRateLimiter()), \
             mock.patch.object(mod, "unshare_device", return_value=True) as unshare, \
             mock.patch.object(mod.time, "sleep"):
            dev = self._shared_device(mod, td)
            self._control(mod, "BIND 1-8", a)
            dev["st"] = 2
            self._control(mod, "POLL_REQUESTS pc-a", a)
            with mock.patch.object(mod, "_is_used_by_another_client",
                                   side_effect=lambda bus, ip, wait=0.0, only_alive=False, f=mod._is_used_by_another_client: f(bus, ip, 0.0, only_alive)):
                busy = self._control(mod, "BIND 1-8", b)
                self.assertEqual((busy["status"], busy["reason"]), ("DENIED", "device_busy"))
                self.assertEqual(self._control(mod, "UNBIND 1-8", b)["status"], "DENIED")
                self.assertEqual(self._control(mod, "CLAIM 1-8 pc-a", a)["status"], "OK")
                self.assertEqual(self._control(mod, "CLAIM 1-8 pc-b", b)["reason"], "device_busy")
                self.assertEqual(self._control(mod, "RELEASE 1-8", b)["status"], "DENIED")
                self.assertEqual(mod._OCCUPANCY.snapshot()["1-8"]["holder_name"], "pc-a")
                unshare.assert_not_called()
                self.assertEqual(dev["st"], 2)
                # The same client coming back after a network cut is still welcome.
                self.assertEqual(self._control(mod, "BIND 1-8", a)["status"], "OK")
                dev["st"] = 2
                # A client that vanished does not keep the device.
                mod._SESSIONS._last_seen.clear()
                self.assertEqual(self._control(mod, "BIND 1-8", b)["status"], "OK")
                dev["st"] = 2
                self.assertEqual(self._control(mod, "UNBIND 1-8", b)["status"], "OK")
                unshare.assert_called_once_with("1-8", by_owner=False)
                self.assertEqual(mod._SESSIONS._load()["holders"], {})


if __name__ == "__main__":
    unittest.main()
