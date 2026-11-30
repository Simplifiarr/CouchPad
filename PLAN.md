# CouchPad

Control a Windows PC from a phone or tablet browser (iOS Safari works; no app install, no video stream).
Same input path as Sunshine: phone -> tiny packets -> Windows `SendInput`.

## Why not fork Moonlight
- Moonlight talks to Sunshine over UDP/ENet with encrypted control packets. Browsers can't open UDP sockets.
- Browser relays (moonlight-web-stream) still open a full Sunshine session, which still encodes video.
- Forking Sunshine means maintaining a big C++ fork across every Sunshine update.
- Moonlight's "no lag" is just: send each event immediately, inject with SendInput. We copy that.

## Design
- **Server:** C# / .NET 10, ASP.NET Core (Kestrel), port **7171**, LAN + tailnet.
  - Serves the web page from `wwwroot/`, input over WebSocket `/ws` (TCP_NODELAY is Kestrel's default).
  - Pairing PIN (6 digits) generated on first run, stored in `%APPDATA%\CouchPad\settings.json`, shown in the console.
    5 wrong PINs from one IP = 60 s lockout.
  - Releases any held keys/buttons when a phone disconnects.
- **Page:** plain HTML/JS, add to Home Screen for full screen.
  - Touchpad: 1 finger move (with acceleration), tap = left click, 2-finger tap = right click,
    3-finger tap = middle click, 2-finger drag = scroll, tap-then-drag = drag.
  - Keyboard: the phone's own keyboard via a hidden text box, diffed so autocorrect, swipe,
    dictation and the iOS double-space period all come through correctly.
  - Key bar: Esc, Tab, Win, sticky Ctrl/Alt/Shift, arrows, Enter, Backspace, Delete, Alt+Tab, volume, play/pause.
  - Live round-trip time display, to compare against Moonlight.

## Wire protocol (text frames)
| Frame | Meaning |
|---|---|
| `a <pin>` | auth, server replies `ok` / `no` / `locked`; after `ok` it sends `sc ["names"]` (shortcut list) |
| `m dx dy` | relative mouse move |
| `s v h` | scroll, wheel units (120 = one notch) |
| `c l\|r\|m` | click |
| `d l\|r\|m` / `u l\|r\|m` | button down / up |
| `t <text>` | type text (Unicode; real keys when Ctrl/Alt/Win are held) |
| `b n` | backspace n times |
| `kd vk` / `ku vk` / `k vk` | key down / up / tap (hex VK code) |
| `x i` | run shortcut number i (defined only on the PC) |
| `cs <text>` / `cp <text>` | set the PC clipboard / set it and press Ctrl+V |
| `cg` | ask for the PC clipboard; server replies `cb <text>` (also sent unasked when the PC copies text) |
| `mg` | remote panel poll; server replies `media {json}` (volume, mute, title, artist, app, playing, pos, dur) and `art <data URL>` when the track changes |
| `mc play\|next\|prev\|stop\|fwd\|back` | media command (Windows media controls, media keys as fallback) |
| `vs n` / `vm` | set PC volume 0-100 / toggle mute |
| `g b lx ly rx ry lt rt` | gamepad state (Xbox button bits, sticks ±32767, triggers 0-255); first one plugs in a virtual Xbox 360 pad, server replies `gp ok` / `gp nodriver` / `gp failed` |
| `g0` | unplug this phone's gamepad |
| `p <id>` | ping, echoed back |
| `dev <name>` | server → phone after `ok`: the device's name for the page's wording (Steam Deck sends `dev Steam Deck`; Windows sends nothing, so the page says "PC") |
| `https <url>` | server → phone after `ok` on a plain http connection: the same page over HTTPS, where 📥 can read the phone clipboard |

## Done
- 1.0 touchpad, phone keyboard, key bar, PIN. 1.1 tray app + autostart installer (admin windows).
- 1.2 icon, QR pairing. 1.3 shortcuts row, tablet/landscape layout. 1.4 shortcut editor window.
- 1.5 send-text box (paste / type / copy) and two-way clipboard.
- 1.6 remote mode: now playing with album art, transport, seek, real PC volume slider.
- 1.7 optional HTTPS on port 7172 with a Tailscale certificate (tray: Set up HTTPS), renewed automatically.
- 1.8 gamepad mode: virtual Xbox 360 controller per phone through ViGEmBus, floating sticks, slide-across D-pad and face buttons.
- 1.9 UAC prompts and lock screen: optional "CouchPadSecure" SYSTEM service keeps a helper on the secure
  desktop; the tray app forwards keyboard/mouse frames to it over a named pipe (SYSTEM + elevated admins
  only, and the tray checks the pipe really belongs to CouchPad.exe) whenever the secure desktop is up.
- 1.10 Steam Deck: Decky plugin (deck/), Python standard library only, uinput mouse/keyboard/Xbox 360 pad,
  runs in Game Mode and Desktop Mode. Deck-specific ★ buttons per mode, MPRIS remote, PipeWire volume,
  KDE clipboard. The page now uses the device's name (`dev`) instead of always saying "PC".
- 1.11 One-tap paste (📥) of the phone's clipboard (needs HTTPS for navigator.clipboard.readText). The Deck
  serves HTTPS on port+1 with a Tailscale certificate when it can get one, and tells http phones about it
  with an `https <url>` frame so 📥 can hop over, keeping the pairing in the #fragment. Deck: Konsole button.
- 2.0 Installers. Windows: CouchPad-Setup.exe (.NET Framework 4.8 stub, self-contained app packed inside,
  runs scripts\install.ps1 -From; adds Start and Settings > Apps entries) and the `scripts/get.ps1`
  one-liner. Deck: the `deck/scripts/get.sh` one-liner and CouchPad-Deck-Installer.desktop. The Deck
  plugin shares the Windows version number.

- Android TV (android/): the app starts a helper through the box's own network debugging port (its own
  ADB client, one "Allow USB debugging?" on the TV); the helper runs as the shell user (app_process) and
  makes virtual USB HID devices through /dev/uhid (keyboard + media keys + mouse while a phone is
  connected, one gamepad per phone). Media sessions and clipboard through the system services. The
  phone page gets `dev TV`.

## Later
- WebRTC data channel (UDP-like) if WebSocket isn't snappy enough.
