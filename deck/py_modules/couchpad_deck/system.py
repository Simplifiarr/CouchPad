"""Talks to the signed-in user's desktop: media players (MPRIS), volume (PipeWire), clipboard (KDE),
Game Mode vs Desktop Mode, and Deck actions. Under Decky the backend runs as root, so desktop commands
run as the Deck's user, with that user's session bus."""

import asyncio
import base64
import json
import mimetypes
import os
import pwd
import urllib.parse
import urllib.request


class Desktop:
    def __init__(self, user, log):
        self.log = log
        try:
            pw = pwd.getpwnam(user) if user else pwd.getpwuid(os.getuid())
        except KeyError:
            pw = pwd.getpwuid(1000)
        self.uid, self.gid, self.home, self.name = pw.pw_uid, pw.pw_gid, pw.pw_dir, pw.pw_name
        run = f"/run/user/{self.uid}"
        # A clean environment: Decky's own LD_LIBRARY_PATH breaks system programs.
        self.env = {"HOME": self.home, "USER": self.name, "LOGNAME": self.name, "PATH": "/usr/bin:/bin:/usr/sbin:/sbin",
                    "XDG_RUNTIME_DIR": run, "DBUS_SESSION_BUS_ADDRESS": f"unix:path={run}/bus",
                    "WAYLAND_DISPLAY": "wayland-0", "DISPLAY": ":0", "LANG": "C.UTF-8"}

    async def run(self, *args, as_user=True, timeout=3.0):
        """Runs a program; returns (exit code, stdout). Never raises."""
        kw = {}
        if as_user and os.getuid() == 0 and self.uid != 0:
            kw = {"user": self.uid, "group": self.gid, "extra_groups": []}
        env = self.env if as_user else {"PATH": self.env["PATH"], "LANG": "C.UTF-8"}
        try:
            p = await asyncio.create_subprocess_exec(*args, stdin=asyncio.subprocess.DEVNULL, stdout=asyncio.subprocess.PIPE,
                                                     stderr=asyncio.subprocess.DEVNULL, env=env, cwd="/", **kw)
        except (OSError, ValueError) as e:
            self.log.warning(f"{args[0]}: {e}")
            return -1, ""
        try:
            out, _ = await asyncio.wait_for(p.communicate(), timeout)
        except asyncio.TimeoutError:
            p.kill()
            await p.wait()
            return -1, ""
        return p.returncode, out.decode("utf-8", "replace")

    async def bus(self, *args):
        """busctl --user with JSON output. Returns the parsed lines, or None."""
        rc, out = await self.run("busctl", "--user", "--json=short", *args)
        if rc != 0:
            return None
        try:
            return [json.loads(line) for line in out.splitlines() if line.strip()]
        except ValueError:
            return None

    # ---------- Game Mode / Desktop Mode ----------
    @staticmethod
    def mode():
        """'game' while gamescope runs (Game Mode), 'desktop' while KDE runs, else ''."""
        found = ""
        for pid in os.listdir("/proc"):
            if not pid.isdigit():
                continue
            try:
                with open(f"/proc/{pid}/comm") as f:
                    comm = f.read().strip()
            except OSError:
                continue
            if comm.startswith("gamescope"):
                return "game"
            if comm in ("plasmashell", "kwin_x11", "kwin_wayland"):
                found = "desktop"
        return found

    # ---------- volume ----------
    async def volume(self):
        rc, out = await self.run("wpctl", "get-volume", "@DEFAULT_AUDIO_SINK@")
        # "Volume: 0.45" or "Volume: 0.45 [MUTED]"
        try:
            vol = round(float(out.split()[1]) * 100)
        except (IndexError, ValueError):
            return 0, False
        return max(0, min(100, vol)), "MUTED" in out

    async def set_volume(self, v):
        v = max(0, min(100, int(v)))
        await self.run("wpctl", "set-volume", "@DEFAULT_AUDIO_SINK@", f"{v / 100:.2f}")
        await self.run("wpctl", "set-mute", "@DEFAULT_AUDIO_SINK@", "0")

    async def toggle_mute(self):
        await self.run("wpctl", "set-mute", "@DEFAULT_AUDIO_SINK@", "toggle")

    # ---------- media players ----------
    MPRIS, PLAYER = "/org/mpris/MediaPlayer2", "org.mpris.MediaPlayer2.Player"

    async def _player(self):
        names = await self.bus("call", "org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "ListNames")
        if not names:
            return None
        players = [n for n in names[0]["data"][0] if n.startswith("org.mpris.MediaPlayer2.")]
        best = None
        for name in players:
            st = await self.bus("get-property", name, self.MPRIS, self.PLAYER, "PlaybackStatus")
            status = st[0]["data"] if st else ""
            if status == "Playing":
                return name
            if best is None or status == "Paused":
                best = name
        return best

    async def media(self):
        vol, muted = await self.volume()
        state = {"vol": vol, "muted": muted, "title": "", "artist": "", "app": "", "playing": False,
                 "pos": 0, "dur": 0, "hasSession": False}
        name = await self._player()
        if not name:
            return state, None
        props = await self.bus("get-property", name, self.MPRIS, self.PLAYER, "PlaybackStatus", "Metadata", "Position")
        ident = await self.bus("get-property", name, self.MPRIS, "org.mpris.MediaPlayer2", "Identity")
        if not props or len(props) < 2:
            return state, None
        meta = props[1].get("data", {})
        val = lambda k, d=None: meta.get(k, {}).get("data", d)
        artist = val("xesam:artist", [])
        state.update(hasSession=True, playing=props[0]["data"] == "Playing",
                     title=val("xesam:title", "") or "", artist=", ".join(artist) if isinstance(artist, list) else str(artist),
                     app=ident[0]["data"] if ident else name.split(".")[3].title(),
                     dur=(val("mpris:length", 0) or 0) / 1e6,
                     pos=(props[2]["data"] if len(props) > 2 else 0) / 1e6)
        return state, val("mpris:artUrl", "")

    async def media_command(self, cmd, fallback):
        name = await self._player()
        method = {"play": "PlayPause", "next": "Next", "prev": "Previous", "stop": "Stop"}.get(cmd)
        if name and method:
            await self.bus("call", name, self.MPRIS, self.PLAYER, method)
        elif name and cmd in ("fwd", "back"):
            await self.bus("call", name, self.MPRIS, self.PLAYER, "Seek", "x", str(10_000_000 if cmd == "fwd" else -10_000_000))
        else:
            fallback(cmd)   # no player found: press the media key instead

    async def art(self, url):
        """Album art as a data: URL, or ''."""
        if not url:
            return ""
        try:
            if url.startswith("file://"):
                path = urllib.parse.unquote(urllib.parse.urlparse(url).path)
                data = await asyncio.to_thread(_read_small, path)
                mime = mimetypes.guess_type(path)[0] or "image/jpeg"
            elif url.startswith(("http://", "https://")):
                data, mime = await asyncio.to_thread(_fetch_small, url)
            else:
                return ""
        except Exception as e:   # art is a nicety; never let it break the remote
            self.log.info(f"No album art: {e}")
            return ""
        return f"data:{mime};base64,{base64.b64encode(data).decode()}" if data else ""

    # ---------- clipboard (KDE, Desktop Mode only) ----------
    KLIPPER = ("org.kde.klipper", "/klipper", "org.kde.klipper.klipper")

    async def get_clipboard(self):
        r = await self.bus("call", *self.KLIPPER, "getClipboardContents")
        return r[0]["data"][0] if r else None

    async def set_clipboard(self, text):
        return await self.bus("call", *self.KLIPPER, "setClipboardContents", "s", text) is not None

    # ---------- Deck actions ----------
    async def sleep(self):
        await self.run("systemctl", "suspend", as_user=os.getuid() != 0)

    async def launch(self, *args):
        """Starts a desktop app through the user's systemd manager, which has the desktop's display
        environment (Plasma imports it there), so the app opens like one started from the menu."""
        await self.run("systemd-run", "--user", "--collect", "--quiet", *args)

    async def switch_to(self, session):
        """'plasma' for Desktop Mode, 'gamescope' for Game Mode (what Steam's own menu does)."""
        if session == "gamescope":
            # Leaving KDE goes back to Game Mode; this is what the "Return to Gaming Mode" icon runs.
            rc, _ = await self.run("qdbus", "org.kde.Shutdown", "/Shutdown", "org.kde.Shutdown.logout")
            if rc == 0:
                return
        # steamosctl opens the Deck's chosen desktop (Wayland on current SteamOS), like Steam's own menu.
        # "steamos-session-select plasma" always forces X11, which can hang on a blank screen.
        verb = "switch-to-desktop-mode" if session == "plasma" else "switch-to-game-mode"
        rc, _ = await self.run("steamosctl", verb, timeout=10)
        if rc != 0:   # older SteamOS without steamosctl
            await self.run("steamos-session-select", session, timeout=10)


def _read_small(path, limit=3_000_000):
    if os.path.getsize(path) > limit:
        return b""
    with open(path, "rb") as f:
        return f.read()


def _fetch_small(url, limit=3_000_000):
    req = urllib.request.Request(url, headers={"User-Agent": "CouchPad"})
    with urllib.request.urlopen(req, timeout=3) as r:
        data = r.read(limit + 1)
        mime = r.headers.get_content_type()
    return (b"" if len(data) > limit else data), mime
