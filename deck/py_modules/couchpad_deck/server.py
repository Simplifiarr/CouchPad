"""CouchPad server for Linux / Steam Deck: serves the same phone page as the Windows version and speaks
the same WebSocket protocol (see PLAN.md). Standard library only, so it runs inside Decky or on its own."""

import asyncio
import base64
import hashlib
import hmac
import json
import os
import secrets
import socket
import ssl
import struct
import time

from . import keys
from .inject import Gamepad, Input
from .system import Desktop
from .tls import RENEW_EVERY, RETRY_EVERY, Tls

VERSION = "1.11.0"  # same as the Windows version (CouchPad.csproj)
WS_GUID = b"258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
MAX_MESSAGE = 64 * 1024
MAX_FAILURES, LOCKOUT = 5, 60.0

TYPES = {".html": "text/html; charset=utf-8", ".js": "text/javascript; charset=utf-8", ".css": "text/css; charset=utf-8",
         ".png": "image/png", ".svg": "image/svg+xml", ".ico": "image/x-icon", ".webmanifest": "application/manifest+json"}

# Buttons shown in the phone's ★ row. Which ones depends on the mode the Deck is in.
SHORTCUTS = {
    "game": [("Steam", "keys", "Ctrl+1"), ("Quick Access", "keys", "Ctrl+2"),
             ("Desktop Mode", "switch", "plasma"), ("Sleep", "sleep", "")],
    "desktop": [("Konsole", "launch", "konsole"), ("Screenshot", "keys", "Print"), ("Game Mode", "switch", "gamescope"), ("Sleep", "sleep", "")],
}
SHORTCUTS[""] = SHORTCUTS["desktop"]


class Settings:
    def __init__(self, folder):
        self.path = os.path.join(folder, "settings.json")
        os.makedirs(folder, exist_ok=True)
        try:
            with open(self.path) as f:
                self.data = json.load(f)
        except (OSError, ValueError):
            self.data = {}
        if not str(self.data.get("pin", "")).isdigit() or len(str(self.data["pin"])) != 6:
            self.data["pin"] = self.new_pin_value()
            self.save()

    @staticmethod
    def new_pin_value():
        return f"{secrets.randbelow(1_000_000):06d}"

    def save(self):
        tmp = self.path + ".tmp"
        with open(tmp, "w") as f:
            json.dump(self.data, f, indent=2)
        os.chmod(tmp, 0o600)
        os.replace(tmp, self.path)

    @property
    def pin(self):
        return str(self.data["pin"])

    def get(self, key, default=None):
        return self.data.get(key, default)

    def set(self, key, value):
        self.data[key] = value
        self.save()


class Server:
    def __init__(self, web_dir, settings_dir, log, port=7171, user=None):
        self.web_dir = os.path.realpath(web_dir)
        self.settings_dir = settings_dir
        self.settings = Settings(settings_dir)
        self.log = log
        self.port = port
        self.desktop = Desktop(user, log)
        self.input = None
        self.srv = None
        self.sessions = set()
        self.failures = {}          # ip -> (count, until)
        self.mode = ""
        self.clip = None
        self.tasks = []
        self.error = None
        self.tls = Tls(self.settings_dir, log)
        self.https_srv = None

    @property
    def https_port(self):
        return self.port + 1

    @property
    def https_url(self):
        return f"https://{self.tls.host}:{self.https_port}/" if self.https_srv and self.tls.host else None

    # ---------- lifecycle ----------
    async def start(self):
        if self.srv:
            return
        self.input = Input(self.log)
        self.error = self.input.error
        try:
            self.srv = await asyncio.start_server(self._client, host="0.0.0.0", port=self.port, reuse_address=True)
        except OSError as e:
            self.error = f"Port {self.port} is busy ({e.strerror})"
            self.log.error(self.error)
            self.input.close()
            return
        self.mode = self.desktop.mode()
        self.tasks = [asyncio.create_task(self._watch()), asyncio.create_task(self._https())]
        self.log.info(f"CouchPad {VERSION} listening on port {self.port} ({self.mode or 'unknown'} mode)")

    async def stop(self):
        for t in self.tasks:
            t.cancel()
        self.tasks = []
        if self.srv:
            self.srv.close()
            for s in list(self.sessions):
                s.close()
            try:
                await asyncio.wait_for(self.srv.wait_closed(), 2)
            except asyncio.TimeoutError:
                pass
            self.srv = None
        if self.https_srv:
            self.https_srv.close()
            self.https_srv = None
        if self.input:
            self.input.close()
            self.input = None
        self.log.info("CouchPad stopped")

    @property
    def running(self):
        return self.srv is not None

    def status(self):
        ips = local_ips()
        urls = [f"http://{ip}:{self.port}/" for ip in ips]
        if self.https_url:
            urls.insert(0, self.https_url)   # best first: the QR code uses it
        return {"running": self.running, "port": self.port, "pin": self.settings.pin, "ips": ips,
                "urls": urls, "https": self.https_url, "phones": sum(1 for s in self.sessions if s.authed),
                "mode": self.mode, "error": self.error, "version": VERSION}

    def new_pin(self):
        self.settings.set("pin", Settings.new_pin_value())
        for s in list(self.sessions):   # paired phones must enter the new PIN
            s.close()

    async def _https(self):
        """Serves the page over HTTPS too when Tailscale can give the Deck a certificate; renews it daily."""
        while True:
            ok = False
            try:
                ok = await asyncio.to_thread(self.tls.refresh)
                if ok and not self.https_srv:
                    self.https_srv = await asyncio.start_server(self._client, host="0.0.0.0", port=self.https_port,
                                                                ssl=self.tls.context, reuse_address=True)
                    self.log.info(f"HTTPS on {self.https_url}")
            except asyncio.CancelledError:
                raise
            except Exception as e:
                self.log.warning(f"HTTPS: {e}")
            await asyncio.sleep(RENEW_EVERY if ok and self.https_srv else RETRY_EVERY)

    async def _watch(self):
        """Notices Game Mode <-> Desktop Mode switches and PC clipboard changes."""
        while True:
            await asyncio.sleep(1.5)
            try:
                mode = await asyncio.to_thread(self.desktop.mode)
                if mode != self.mode:
                    self.mode = mode
                    self.log.info(f"Now in {mode or 'unknown'} mode")
                    for s in list(self.sessions):
                        await s.send_shortcuts()
                if mode == "desktop" and any(s.authed for s in self.sessions):
                    text = await self.desktop.get_clipboard()
                    if text is not None and text != self.clip:
                        first = self.clip is None
                        self.clip = text
                        if not first and text:
                            for s in list(self.sessions):
                                await s.send("cb " + text)
            except asyncio.CancelledError:
                raise
            except Exception as e:
                self.log.warning(f"watch: {e}")

    # ---------- HTTP ----------
    async def _client(self, reader, writer):
        sock = writer.get_extra_info("socket")
        if sock is not None:
            sock.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)   # every touch goes out right away
        ip = (writer.get_extra_info("peername") or ("?",))[0]
        try:
            head = await asyncio.wait_for(reader.readuntil(b"\r\n\r\n"), 10)
            lines = head.decode("latin-1").split("\r\n")
            method, target, _ = (lines[0].split(" ") + ["", ""])[:3]
            headers = {}
            for line in lines[1:]:
                if ":" in line:
                    k, v = line.split(":", 1)
                    headers[k.strip().lower()] = v.strip()
            path = target.split("?", 1)[0].split("#", 1)[0]
            if path == "/ws" and "websocket" in headers.get("upgrade", "").lower():
                key = headers.get("sec-websocket-key", "")
                accept = base64.b64encode(hashlib.sha1(key.encode() + WS_GUID).digest()).decode()
                writer.write(("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                              f"Sec-WebSocket-Accept: {accept}\r\n\r\n").encode())
                await writer.drain()
                session = Session(self, reader, writer, ip)
                self.sessions.add(session)
                try:
                    await session.run()
                finally:
                    self.sessions.discard(session)
                return
            if method not in ("GET", "HEAD"):
                await self._respond(writer, 405, "text/plain", b"Method not allowed")
                return
            await self._static(writer, path, head_only=method == "HEAD")
        except (asyncio.IncompleteReadError, asyncio.LimitOverrunError, asyncio.TimeoutError, ConnectionError, ssl.SSLError):
            pass
        except Exception as e:
            self.log.warning(f"request from {ip}: {e}")
        finally:
            try:
                writer.close()
            except Exception:
                pass

    async def _static(self, writer, path, head_only):
        rel = "index.html" if path in ("", "/") else path.lstrip("/")
        full = os.path.realpath(os.path.join(self.web_dir, rel))
        if not full.startswith(self.web_dir + os.sep) or not os.path.isfile(full):
            await self._respond(writer, 404, "text/plain", b"Not found")
            return
        with open(full, "rb") as f:
            body = f.read()
        await self._respond(writer, 200, TYPES.get(os.path.splitext(full)[1], "application/octet-stream"), body, head_only)

    @staticmethod
    async def _respond(writer, code, ctype, body, head_only=False):
        reason = {200: "OK", 404: "Not Found", 405: "Method Not Allowed"}[code]
        writer.write((f"HTTP/1.1 {code} {reason}\r\nContent-Type: {ctype}\r\nContent-Length: {len(body)}\r\n"
                      "Cache-Control: no-cache\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n").encode())
        if not head_only:
            writer.write(body)
        await writer.drain()

    # ---------- PIN ----------
    def try_auth(self, ip, attempt):
        now = time.monotonic()
        count, until = self.failures.get(ip, (0, 0))
        if count >= MAX_FAILURES and until > now:
            return "locked"
        if hmac.compare_digest(attempt.strip().encode(), self.settings.pin.encode()):
            self.failures.pop(ip, None)
            self.log.info(f"Connected: {ip}")
            return "ok"
        count = (count if until > now else 0) + 1
        self.failures[ip] = (count, now + LOCKOUT)
        self.log.info(f"Wrong PIN from {ip} ({count}/{MAX_FAILURES})")
        return "locked" if count >= MAX_FAILURES else "no"


class Session:
    """One connected phone."""

    def __init__(self, server, reader, writer, ip):
        self.server, self.reader, self.writer, self.ip = server, reader, writer, ip
        self.authed = False
        self.held_buttons, self.held_keys = set(), set()
        self.gamepad = None
        self.gamepad_failed = False
        self.last_track = "\0"
        self.lock = asyncio.Lock()
        self.closed = False

    @property
    def inp(self):
        return self.server.input

    def close(self):
        self.closed = True
        try:
            self.writer.close()
        except Exception:
            pass

    # ---------- WebSocket framing ----------
    async def send(self, text):
        if self.closed:
            return
        data = text.encode()
        n = len(data)
        head = bytes([0x81, n]) if n < 126 else (struct.pack("!BBH", 0x81, 126, n) if n < 65536 else struct.pack("!BBQ", 0x81, 127, n))
        async with self.lock:
            try:
                self.writer.write(head + data)
                await self.writer.drain()
            except (ConnectionError, RuntimeError):
                self.closed = True

    async def _frame(self):
        b1, b2 = await self.reader.readexactly(2)
        n = b2 & 0x7F
        if n == 126:
            n = struct.unpack("!H", await self.reader.readexactly(2))[0]
        elif n == 127:
            n = struct.unpack("!Q", await self.reader.readexactly(8))[0]
        if n > MAX_MESSAGE or not b2 & 0x80:
            raise ConnectionError("bad frame")
        mask = await self.reader.readexactly(4)
        data = await self.reader.readexactly(n)
        if n:
            m = (mask * (n // 4 + 1))[:n]
            data = (int.from_bytes(data, "little") ^ int.from_bytes(m, "little")).to_bytes(n, "little")
        return b1 & 0x80, b1 & 0x0F, data

    async def run(self):
        parts = []
        try:
            while not self.closed:
                fin, op, data = await self._frame()
                if op == 8:      # close: answer it, then hang up
                    async with self.lock:
                        self.writer.write(b"\x88\x00")
                        await self.writer.drain()
                    break
                if op == 9:      # ping
                    async with self.lock:
                        self.writer.write(bytes([0x8A, len(data)]) + data)
                    continue
                if op in (0, 1, 2):
                    parts.append(data)
                    if sum(map(len, parts)) > MAX_MESSAGE:
                        break
                    if fin:
                        msg = b"".join(parts).decode("utf-8", "replace")
                        parts = []
                        await self.handle(msg)
        except (asyncio.IncompleteReadError, ConnectionError, OSError):
            pass
        finally:
            self.cleanup()

    def cleanup(self):
        if self.inp:
            for b in self.held_buttons:
                self.inp.button(b, False)
            for k in self.held_keys:
                self.inp.key(k, False)
        self.held_buttons.clear()
        self.held_keys.clear()
        if self.gamepad:
            self.gamepad.close()
            self.gamepad = None
        if self.authed:
            self.server.log.info(f"Disconnected: {self.ip}")
        self.closed = True

    # ---------- messages ----------
    async def send_shortcuts(self):
        if self.authed:
            names = [name for name, _, _ in SHORTCUTS[self.server.mode]]
            await self.send("sc " + json.dumps(names))

    async def handle(self, msg):
        cmd, _, rest = msg.partition(" ")
        if not self.authed:
            if cmd != "a":
                await self.send("auth")
                return
            result = self.server.try_auth(self.ip, rest)
            await self.send(result)
            if result == "ok":
                self.authed = True
                await self.send("dev Steam Deck")
                url = self.server.https_url
                if url and self.writer.get_extra_info("sslcontext") is None:
                    await self.send("https " + url)   # the phone can switch over for the clipboard button
                await self.send_shortcuts()
            return
        try:
            await self.dispatch(cmd, rest)
        except (ValueError, IndexError, KeyError):
            pass   # malformed frame
        except Exception as e:
            self.server.log.warning(f'"{cmd}" failed: {e}')   # one bad command must not drop the phone

    async def dispatch(self, cmd, rest):
        inp, desk = self.inp, self.server.desktop
        p = rest.split(" ")
        if cmd == "m":
            inp.move(int(p[0]), int(p[1]))
        elif cmd == "s":
            inp.scroll(int(p[0]), int(p[1]))
        elif cmd == "c":
            inp.click(rest[0])
        elif cmd == "d":
            self.held_buttons.add(rest[0])
            inp.button(rest[0], True)
        elif cmd == "u":
            self.held_buttons.discard(rest[0])
            inp.button(rest[0], False)
        elif cmd in ("kd", "ku", "k"):
            code = keys.VK.get(int(p[0], 16))
            if code is None:
                return
            if cmd == "k":
                inp.tap(code)
            else:
                (self.held_keys.add if cmd == "kd" else self.held_keys.discard)(code)
                inp.key(code, cmd == "kd")
        elif cmd == "b":
            inp.tap(keys.KEY_BACKSPACE, max(0, min(500, int(p[0]))))
        elif cmd == "t":
            await self.type_text(rest)
        elif cmd == "x":
            await self.shortcut(int(p[0]))
        elif cmd == "cs":
            await desk.set_clipboard(rest)
        elif cmd == "cp":
            if await desk.set_clipboard(rest):
                inp.combo([keys.KEY_LEFTCTRL, keys.KEY_V])
            else:
                await self.type_text(rest)   # no clipboard here (Game Mode): type it instead
        elif cmd == "cg":
            text = await desk.get_clipboard()
            await self.send("cb " + (text or ""))
        elif cmd == "mg":
            await self.send_media()
        elif cmd == "mc":
            await desk.media_command(p[0], self.media_key)
        elif cmd == "vs":
            await desk.set_volume(int(p[0]))
        elif cmd == "vm":
            await desk.toggle_mute()
        elif cmd == "g":
            if self.gamepad is None:
                if self.gamepad_failed:
                    return
                try:
                    self.gamepad = Gamepad()
                    self.server.log.info("Gamepad plugged in")
                    await self.send("gp ok")
                except OSError as e:
                    self.gamepad_failed = True
                    self.server.log.error(f"Gamepad couldn't be created: {e}")
                    await self.send("gp failed")
                    return
            self.gamepad.set(p)
        elif cmd == "g0":
            if self.gamepad:
                self.gamepad.close()
                self.gamepad = None
                self.server.log.info("Gamepad unplugged")
            self.gamepad_failed = False
        elif cmd == "p":
            await self.send("p " + rest)

    async def type_text(self, text):
        shift = keys.KEY_LEFTSHIFT in self.held_keys
        missed = self.inp.type_text(text, shift_held=shift)
        if missed:
            # Emoji and accents aren't on a US keyboard. In Desktop Mode, paste them through the clipboard.
            joined = "".join(missed)
            if self.server.mode == "desktop" and await self.server.desktop.set_clipboard(joined):
                self.inp.combo([keys.KEY_LEFTCTRL, keys.KEY_V])

    def media_key(self, cmd):
        code = {"play": 164, "next": 163, "prev": 165, "stop": 166}.get(cmd)
        if code:
            self.inp.tap(code)

    async def send_media(self):
        state, art_url = await self.server.desktop.media()
        await self.send("media " + json.dumps(state))
        track = f"{state['app']}|{state['title']}|{state['artist']}"
        if track != self.last_track:
            self.last_track = track
            await self.send("art " + (await self.server.desktop.art(art_url) if state["hasSession"] else ""))

    async def shortcut(self, index):
        items = SHORTCUTS[self.server.mode]
        if not 0 <= index < len(items):
            return
        name, kind, arg = items[index]
        self.server.log.info(f"Shortcut: {name}")
        if kind == "keys":
            self.inp.combo(keys.combo(arg))
        elif kind == "switch":
            await self.server.desktop.switch_to(arg)
        elif kind == "launch":
            await self.server.desktop.launch(arg)
        elif kind == "sleep":
            await self.server.desktop.sleep()


def local_ips():
    """This device's LAN addresses, best first."""
    ips = []
    try:
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as s:
            s.connect(("10.255.255.255", 1))   # no packet is sent; this just picks the outgoing interface
            ips.append(s.getsockname()[0])
    except OSError:
        pass
    try:
        for info in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET):
            ip = info[4][0]
            if ip not in ips and not ip.startswith("127."):
                ips.append(ip)
    except OSError:
        pass
    return ips
