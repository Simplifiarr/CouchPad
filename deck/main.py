"""Decky backend. Decky runs this as root in both Game Mode and Desktop Mode, so phones can control the
Deck in either one. The Quick Access panel (src/index.tsx) only shows the PIN and settings."""

import os

import decky  # provided by Decky Loader

from couchpad_deck.server import Server

_server = None


def _get():
    global _server
    if _server is None:
        _server = Server(web_dir=os.path.join(decky.DECKY_PLUGIN_DIR, "web"),
                         settings_dir=decky.DECKY_PLUGIN_SETTINGS_DIR,
                         log=decky.logger, user=decky.DECKY_USER)
    return _server


class Plugin:
    async def _main(self):
        server = _get()
        if server.settings.get("enabled", True):
            await server.start()

    async def _unload(self):
        if _server:
            await _server.stop()

    async def _uninstall(self):
        pass

    async def get_status(self):
        return _get().status()

    async def set_enabled(self, on):
        server = _get()
        server.settings.set("enabled", bool(on))
        if on:
            await server.start()
        else:
            await server.stop()
        return server.status()

    async def new_pin(self):
        server = _get()
        server.new_pin()
        return server.status()
