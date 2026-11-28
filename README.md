# CouchPad

Use your phone or tablet as a touchpad and keyboard for a Windows PC. It runs in the browser
(iPhone Safari included), with no app to install and no video stream.

Built for couch setups where the PC is already on the TV (for example through Sunshine and Moonlight)
and you just want to point, click and type from your phone without opening a second stream.

## Features
- **Touchpad:** one finger moves, tap clicks, two-finger tap right-clicks, three-finger tap middle-clicks,
  two-finger drag scrolls, tap-then-drag or press-and-hold-then-drag drags.
- **Your phone's own keyboard:** autocorrect, swipe typing, dictation and emoji all work.
- **Key bar:** Esc, Tab, Win, sticky Ctrl/Alt/Shift (so Ctrl then `c` sends Ctrl+C), arrows, Enter,
  Backspace, Delete, Alt+Tab, Home/End, PgUp/PgDn, volume and play/pause.
- **Low latency:** every touch is sent the moment it happens over a WebSocket and injected with
  Windows `SendInput`, the same input path Sunshine uses. The page shows live round-trip time.
- **Shortcuts row (★):** one-tap buttons you define on the PC: key combos, links or programs, and Lock.
- **Tablet layout:** in landscape the touchpad sits beside the keys and shortcuts.
- **Pairing:** scan the QR code from the tray and you're paired. Or type the 6-digit PIN.
  Five wrong tries locks that device out for a minute.
- **Tray app** that can start with Windows, with admin rights so it also works in admin windows.

## Requirements
- Windows 10 or 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download) to build
- Phone or tablet on the same network as the PC (or a VPN such as Tailscale)

## Install (starts automatically)
Open PowerShell **as administrator** and run:
```powershell
git clone https://github.com/Simplifiarr/CouchPad.git
cd CouchPad
powershell -ExecutionPolicy Bypass -File scripts\install.ps1
```
This builds CouchPad into `C:\Program Files\CouchPad`, allows port 7171 through Windows Firewall on
Private networks, and adds a logon task that starts it with admin rights, so it also works in admin
windows. Re-run the script after `git pull` to update. `scripts\uninstall.ps1` removes it all.

If your home network is marked Public in Windows, add `-AllowPublicNetworks` (or switch the network to Private).

## Use
CouchPad lives in the system tray. Click its icon for your **pairing PIN** and the address to open on
your phone, such as `http://192.168.1.20:7171`. The tray menu can also make a new PIN and open the log.

On the phone, open the address, enter the PIN once, and optionally use **Share → Add to Home Screen**
for a full-screen app.

## Shortcuts
Tray menu → **Edit shortcuts…** opens `settings.json`. Each shortcut has a `Name` and one of:

| Field | Example | Does |
|---|---|---|
| `Keys` | `"Ctrl+Shift+Esc"`, `"Win+D"`, `"Alt+F4"` | presses the combo |
| `Open` | `"steam://open/bigpicture"`, `"https://example.com"`, `"C:\\Tools\\app.exe"` | opens it as you (not as admin) |
| `Action` | `"lock"` | locks the PC |

```json
"Shortcuts": [
  { "Name": "Desktop", "Keys": "Win+D" },
  { "Name": "Big Picture", "Open": "steam://open/bigpicture" },
  { "Name": "Lock", "Action": "lock" }
]
```
Save the file, then reload the page on your phone. Phones can only pick a shortcut from this list;
they can't run anything else.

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
- Traffic is plain HTTP on the local network. Over Tailscale it is encrypted by the VPN.
- Windows doesn't let normal programs type into admin windows; the installer runs CouchPad with admin rights
  to cover that. The UAC consent screen itself still can't be controlled.

## Protocol
See [PLAN.md](PLAN.md) for the design and the WebSocket message format.

## License
[MIT](LICENSE)
