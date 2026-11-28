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
- **Pairing PIN** so only your devices can control the PC. Five wrong tries locks that device out for a minute.

## Requirements
- Windows 10 or 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download) to build
- Phone or tablet on the same network as the PC (or a VPN such as Tailscale)

## Build and run
```powershell
git clone https://github.com/Simplifiarr/CouchPad.git
cd CouchPad
dotnet build -c Release -o bin\app
bin\app\CouchPad.exe
```

The window shows your **pairing PIN** and the addresses to open on your phone, such as
`http://192.168.1.20:7171`. Allow CouchPad through Windows Firewall when asked (private networks).

On the phone, open the address, enter the PIN once, and optionally use **Share → Add to Home Screen**
for a full-screen app.

The PIN is stored in `%APPDATA%\CouchPad\settings.json`. Delete that file to get a new one.

## Security notes
- CouchPad can type and click anything on your PC. Only run it on networks you trust, and never
  forward port 7171 to the internet. Use a VPN such as Tailscale for remote access.
- Traffic is plain HTTP on the local network. Over Tailscale it is encrypted by the VPN.
- Windows doesn't let normal programs type into admin windows. Run CouchPad as administrator if you need that.

## Protocol
See [PLAN.md](PLAN.md) for the design and the WebSocket message format.

## License
[MIT](LICENSE)
