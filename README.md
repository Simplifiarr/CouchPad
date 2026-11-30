# CouchPad

Use your phone or tablet as a touchpad and keyboard for a Windows PC. It runs in the browser
(iPhone Safari included), with no app to install and no video stream.

Built for couch setups where the PC is already on the TV (for example through Sunshine and Moonlight)
and you just want to point, click and type from your phone without opening a second stream.

**Steam Deck:** there's also a Decky plugin that works in Game Mode and Desktop Mode. See [deck/README.md](deck/README.md).

**Android TV / Google TV:** there's an app for TV boxes too, with a real mouse pointer, remote keys and gamepads, no root needed. See [android/README.md](android/README.md).

## Features
- **Touchpad:** one finger moves, tap clicks, two-finger tap right-clicks, three-finger tap middle-clicks,
  two-finger drag scrolls, tap-then-drag or press-and-hold-then-drag drags.
- **Your phone's own keyboard:** autocorrect, swipe typing, dictation and emoji all work.
- **Key bar:** Esc, Tab, Win, sticky Ctrl/Alt/Shift (so Ctrl then `c` sends Ctrl+C), arrows, Enter,
  Backspace, Delete, Alt+Tab, Home/End, PgUp/PgDn, volume and play/pause.
- **Low latency:** every touch is sent the moment it happens over a WebSocket and injected with
  Windows `SendInput`, the same input path Sunshine uses. The page shows live round-trip time.
- **Remote mode (♫):** what's playing on the PC with album art, play/pause, skip, ±10 s, and a slider
  for the PC's real volume. Works with anything that shows in the Windows media overlay (Spotify,
  YouTube in a browser, and so on).
- **Gamepad mode (🎮):** turn the phone sideways and it's an Xbox controller: two sticks that centre
  wherever your thumb lands, D-pad, A/B/X/Y, bumpers, triggers, Start/Back/Guide. Each phone is its own
  controller, so two people can play. Needs the free ViGEmBus driver (see Requirements).
- **Send text and clipboard (📋):** paste a whole block of text into the PC at once, or have it typed
  key by key. Text you copy on the PC shows up on the phone, one tap to copy it there.
- **One-tap paste (📥):** pastes whatever is on your phone's clipboard straight into the PC. Phones only
  let a page read the clipboard over HTTPS, so this needs HTTPS turned on (see below); on plain http it
  opens the 📋 box instead.
- **Shortcuts row (★):** one-tap buttons you define on the PC: key combos, links or programs, and Lock.
- **Tablet layout:** in landscape the touchpad sits beside the keys and shortcuts.
- **Pairing:** scan the QR code from the tray and you're paired. Or type the 6-digit PIN.
  Five wrong tries locks that device out for a minute.
- **Tray app** that can start with Windows, with admin rights so it also works in admin windows.

## Requirements
- Windows 10 or 11 (64-bit). Nothing else: the installer includes everything CouchPad needs.
- Phone or tablet on the same network as the PC (or a VPN such as Tailscale)
- For gamepad mode only: the [ViGEmBus driver](https://github.com/nefarius/ViGEmBus/releases). If you use
  Sunshine you most likely have it already.

## Install
**Easiest:** download **CouchPad-Setup.exe** from the [latest release](https://github.com/Simplifiarr/CouchPad/releases/latest)
and run it. Windows may say "Windows protected your PC" because the installer isn't code-signed: click
**More info → Run anyway**.

**Or in one line:** paste this into PowerShell. It downloads the same installer and runs it:
```powershell
irm https://raw.githubusercontent.com/Simplifiarr/CouchPad/main/scripts/get.ps1 | iex
```
Run either one again any time to update; your PIN and settings are kept.

CouchPad goes into `C:\Program Files\CouchPad`, port 7171 is allowed through Windows Firewall on
Private networks, and a logon task starts it with admin rights, so it also works in admin windows. It
shows up in Start and in **Settings → Apps**, where you can uninstall it.

**From source:** with the [.NET 10 SDK](https://dotnet.microsoft.com/download), open PowerShell **as administrator** and run:
```powershell
git clone https://github.com/Simplifiarr/CouchPad.git
cd CouchPad
powershell -ExecutionPolicy Bypass -File scripts\install.ps1
```
Re-run the script after `git pull` to update; `scripts\uninstall.ps1` removes it all.
`scripts\build-setup.ps1` builds `out\CouchPad-Setup.exe`.

If your home network is marked Public in Windows, add `-AllowPublicNetworks` (or switch the network to Private).

**UAC prompts and the lock screen (optional):** tick the box in the installer (or add `-SecureDesktop`
to `install.ps1`) to also install a small helper service. Windows shows UAC prompts and the lock screen on a protected "secure desktop" that even admin
programs can't send input to; the helper runs as SYSTEM there (the same approach Sunshine uses). With it
you can click Yes on a UAC prompt or type your password on the lock screen from the couch. Re-runs keep
it; `-RemoveSecureDesktop` takes it out.

## Use
CouchPad lives in the system tray. Click its icon for your **pairing PIN** and the address to open on
your phone, such as `http://192.168.1.20:7171`. The tray menu can also make a new PIN and open the log.

On the phone, open the address, enter the PIN once, and optionally use **Share → Add to Home Screen**
for a full-screen app.

## HTTPS with Tailscale (optional)
If the PC and phone are on [Tailscale](https://tailscale.com) and your tailnet has **HTTPS Certificates**
turned on (admin console → DNS), choose **Set up HTTPS (Tailscale)…** in the tray menu. CouchPad gets a
free certificate from Tailscale, restarts, and also serves the page at
`https://your-pc.your-tailnet.ts.net:7172`. Scan the new QR code to pair over it.

Over HTTPS the phone trusts the page with no warnings, the clipboard buttons work directly, and it
works from anywhere your phone has Tailscale on. The certificate renews by itself. The plain http
address keeps working.

## Shortcuts
Tray menu → **Edit shortcuts…** opens a window where you can add, edit, remove and reorder the
phone's ★ buttons. Each one can:

- **Press keys:** tick Win/Ctrl/Alt/Shift and pick a key, or click the box and press the combo.
- **Open a website, app or file:** type a link such as `steam://open/bigpicture`, or Browse to a program.
  It opens as you, not with CouchPad's admin rights.
- **Lock the PC.**

Saved changes show up on connected phones right away. Phones can only pick a shortcut from this
list; they can't run anything else. (The list is stored in `%APPDATA%\CouchPad\settings.json`.)

## Run without installing
```powershell
dotnet build -c Release -o bin\app
bin\app\CouchPad.exe
```
Started this way it runs without admin rights, so admin windows (Task Manager, installers) ignore it.

Settings and the log live in `%APPDATA%\CouchPad`. Delete `settings.json` there to reset the PIN.

## Security notes
- CouchPad can type and click anything on your PC. Only run it on networks you trust, and never
  forward port 7171 to the internet. Use a VPN such as Tailscale for remote access.
- Traffic is plain HTTP on the local network unless you turn on HTTPS (above). Over Tailscale it is encrypted by the VPN either way.
- Windows doesn't let normal programs type into admin windows; the installer runs CouchPad with admin rights
  to cover that. UAC prompts and the lock screen need the optional `-SecureDesktop` helper. With it, a
  paired phone can type on the lock screen, just like a keyboard plugged into the PC. Only the PIN
  protects that, so keep the PIN private and the port off the internet.
- The helper only takes input from CouchPad itself: its pipe is open to SYSTEM and elevated admins only.

## Protocol
See [PLAN.md](PLAN.md) for the design and the WebSocket message format.

## License
[MIT](LICENSE)
