# CouchPad for Steam Deck

Your phone as a touchpad, keyboard, media remote and extra controller for a Steam Deck. It's a
[Decky Loader](https://github.com/SteamDeckHomebrew/decky-loader) plugin, and it works in **both Game Mode
and Desktop Mode**: Decky keeps the plugin's background part running in either mode. The phone uses the
same page as the Windows version.

## What works
- **Touchpad and keyboard** in Game Mode and Desktop Mode, including Steam's text boxes. Typing uses
  a US keyboard layout. In Desktop Mode, emoji and accented letters are pasted through the clipboard.
- **★ buttons for the Deck:**
  - In Game Mode: Steam menu, Quick Access, switch to Desktop Mode, Sleep.
  - In Desktop Mode: Konsole, Screenshot, back to Game Mode, Sleep.
  - The row updates by itself when you switch modes.
- **Key bar volume buttons** work like the Deck's own volume buttons.
- **Gamepad (🎮):** the phone becomes an extra Xbox 360 controller (player 2, 3...) for couch co-op.
  No driver needed.
- **Remote (♫):** now playing from any media player (MPRIS), play/pause/skip/seek, and the Deck's volume.
- **Clipboard (📋):** in Desktop Mode it works both ways. In Game Mode there's no clipboard, so **Paste**
  types the text instead.
- **One-tap paste (📥):** pastes whatever is on your phone's clipboard straight onto the Deck. Phones only
  let a page read the clipboard over HTTPS, so this needs [Tailscale](https://tailscale.com) on the Deck
  and the phone, with **HTTPS Certificates** turned on for your tailnet (admin console → DNS). CouchPad
  then gets a free certificate by itself and serves `https://your-deck.your-tailnet.ts.net:7172`, and
  the QR code uses that address. On the plain http page, 📥 hops over to it first. iPhones show a small
  **Paste** bubble the first time; tap it.

## Install
You need [Decky Loader](https://decky.xyz) and a sudo password on the Deck. If you've never set one,
run `passwd` in Konsole; Decky's own installer needs it too.

**Easiest:** in Desktop Mode, download **CouchPad-Deck-Installer.desktop** from the
[latest release](https://github.com/Simplifiarr/CouchPad/releases/latest) and double-click it. Type your
sudo password when asked.

**Or in one line:** in Desktop Mode, open Konsole and paste:
```sh
curl -fsSL https://raw.githubusercontent.com/Simplifiarr/CouchPad/main/deck/scripts/get.sh | bash
```
Run either one again any time to update; your PIN and settings are kept.

**Or by hand:** download `CouchPad-Deck.zip`. In Game Mode open Quick Access (…) → Decky ⚙, turn on
**Developer mode**, and use **Developer → Install Plugin from ZIP file**.

Then open **CouchPad** in the Decky menu and scan the QR code with your phone.

From a Windows PC with this repo, `scripts\install-to-deck.ps1 -DeckHost <deck-ip>` builds and installs
over SSH.

## Build
Needs Node.js, pnpm and Python on Windows:
```powershell
deck\scripts\build.ps1
```
The result is `deck\out\CouchPad.zip`.

## Run without Decky
The server is plain Python 3 with no extra packages. On the Deck in Desktop Mode, or on another Linux PC:
```sh
cd deck/py_modules && python3 -m couchpad_deck --web ../../wwwroot
```
On SteamOS the signed-in user can already create virtual input devices. On other distros, run it
as root or give your user access to `/dev/uinput`.

## Notes
- Port 7171, plain HTTP. The phone and Deck must be on the same network (or Tailscale).
- The PIN is in `~/homebrew/settings/CouchPad/settings.json`. **New PIN** in the panel changes it and
  disconnects paired phones.
- Under Decky the backend runs as root, which it needs for `/dev/uinput`. Desktop commands (volume,
  media, clipboard, switching modes) run as the Deck's own user.
