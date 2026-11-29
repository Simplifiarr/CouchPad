"""Run CouchPad without Decky (Desktop Mode, testing, or another Linux PC):

    python3 -m couchpad_deck [--port 7171] [--web DIR] [--settings DIR]

Needs write access to /dev/uinput. On SteamOS the signed-in user has it; elsewhere add a udev rule or
run as root."""

import argparse
import asyncio
import logging
import os

from .server import Server

here = os.path.dirname(os.path.abspath(__file__))
ap = argparse.ArgumentParser(prog="couchpad_deck")
ap.add_argument("--port", type=int, default=7171)
ap.add_argument("--web", default=os.path.join(here, "..", "..", "web"))
ap.add_argument("--settings", default=os.path.join(os.path.expanduser("~"), ".config", "couchpad"))
args = ap.parse_args()

logging.basicConfig(level=logging.INFO, format="%(asctime)s %(message)s")
log = logging.getLogger("couchpad")


async def main():
    server = Server(args.web, args.settings, log, port=args.port)
    await server.start()
    if not server.running:
        return
    st = server.status()
    for url in st["urls"]:
        log.info(f"Open {url} on your phone. PIN: {st['pin']}")
    try:
        await asyncio.Event().wait()
    finally:
        await server.stop()

try:
    asyncio.run(main())
except KeyboardInterrupt:
    pass
