"""Optional HTTPS with a free Tailscale certificate, like the Windows version. Phones only let a page read
their clipboard over HTTPS, so this is what makes the one-tap "paste my phone's clipboard" button work.
Getting the certificate needs root (Decky runs the backend as root); on its own as the deck user it is
skipped and the page stays plain http."""

import json
import os
import shutil
import ssl
import subprocess

RENEW_EVERY = 24 * 3600   # tailscale cert only fetches a new one when the old one is close to expiring
RETRY_EVERY = 60          # until it works, e.g. Tailscale still connecting right after the Deck boots


def tailscale_exe():
    for p in ("/opt/tailscale/tailscale", "/usr/bin/tailscale", "/usr/local/bin/tailscale"):
        if os.access(p, os.X_OK):
            return p
    return shutil.which("tailscale")


def _run(*args, timeout=60):
    env = {"PATH": "/usr/bin:/bin:/usr/sbin:/sbin", "LANG": "C.UTF-8"}   # not Decky's LD_LIBRARY_PATH
    return subprocess.run(args, capture_output=True, text=True, timeout=timeout, env=env, cwd="/")


class Tls:
    def __init__(self, folder, log):
        self.folder, self.log = folder, log
        self.cert = os.path.join(folder, "tls.crt")
        self.key = os.path.join(folder, "tls.key")
        self.host = None      # e.g. steamdeck.your-tailnet.ts.net
        self.context = None   # ssl.SSLContext once a certificate is loaded
        self.why = None       # last reason HTTPS isn't on, logged once per change

    def _host(self, exe):
        """The Deck's Tailscale name if the tailnet can issue a certificate for it."""
        r = _run(exe, "status", "--json", timeout=10)
        if r.returncode != 0:
            return None
        d = json.loads(r.stdout)
        if d.get("BackendState") != "Running":
            return None
        name = (d.get("Self") or {}).get("DNSName", "").rstrip(".")
        return name if name and name in (d.get("CertDomains") or []) else None

    def refresh(self):
        """Fetches or renews the certificate and (re)loads it. Blocking; run it in a thread. True if HTTPS is ready."""
        exe = tailscale_exe()
        if not exe:
            return self._skip("Tailscale isn't installed")
        if os.getuid() != 0:
            return self._skip("needs root to get a certificate")
        try:
            host = self._host(exe)
            if not host:
                return self._skip("Tailscale isn't connected, or HTTPS certificates are off for the tailnet")
            r = _run(exe, "cert", "--cert-file", self.cert, "--key-file", self.key, host)
            if r.returncode != 0:
                self.log.warning(f"tailscale cert: {(r.stderr or r.stdout).strip()[:300]}")
                if not os.path.isfile(self.cert):
                    return False
            os.chmod(self.key, 0o600)
            ctx = self.context or ssl.create_default_context(ssl.Purpose.CLIENT_AUTH)
            ctx.load_cert_chain(self.cert, self.key)   # new connections pick up a renewed certificate
            self.context, self.host, self.why = ctx, host, None
            return True
        except (OSError, ValueError, ssl.SSLError, subprocess.SubprocessError) as e:
            return self._skip(str(e))

    def _skip(self, why):
        if why != self.why:
            self.why = why
            self.log.info(f"No HTTPS yet: {why}. Trying again every minute.")
        return False
