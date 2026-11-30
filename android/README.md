# CouchPad for Android TV

Your phone as a touchpad, keyboard, TV remote, media remote and extra controller for an Android TV or
Google TV box. It uses the same phone page as the Windows and Steam Deck versions. No root needed.

## What works
- **Touchpad and keyboard:** a real mouse pointer on the TV, clicks and scrolling, and typing from your
  phone's keyboard into any app's text box. Typing uses a US keyboard layout. Emoji and accented
  letters are pasted through the clipboard instead.
- **Remote keys:** the key bar's arrows, Enter, Esc (Back), Tab and volume work like a keyboard
  plugged into the box. The ★ row has Home, Back, Recent apps, Settings and Sleep.
- **Gamepad (🎮):** each phone becomes its own controller for games and Moonlight.
- **Remote (♫):** now playing with album art, play/pause/skip/seek, from any app that shows media
  controls.
- **Clipboard (📋):** works both ways.

## How it works
Android doesn't let a normal app press keys in other apps. So the first time you open CouchPad on the TV, it
connects to the box's own **network debugging** port and starts a small helper. Android lets that helper
do what a keyboard, mouse or controller plugged into the box does. To the TV, CouchPad looks like
a USB keyboard, mouse and gamepad. The keyboard and mouse only exist while a phone is connected, so the
TV's own on-screen keyboard keeps working for the remote.

The helper starts again by itself after the box restarts and after CouchPad updates.

## Install
1. On the TV: **Settings → System → About**, select **Android TV OS build** 7 times to turn on
   Developer options. Then in **Developer options**, turn on **USB debugging**.
2. Turn on network debugging on port 5555. From a computer with
   [adb](https://developer.android.com/tools/releases/platform-tools), on the same network:
   ```sh
   adb connect <tv-ip>
   adb tcpip 5555
   ```
   (Some boxes keep this after a restart; on others you may have to run it again after a restart.)
3. Install **CouchPad-TV.apk** from the [latest release](https://github.com/Simplifiarr/CouchPad/releases/latest),
   for example with `adb install CouchPad-TV.apk`, or with a downloader app on the TV.
4. Open **CouchPad** on the TV. Android asks **"Allow USB debugging?"**: keep **Always allow** ticked and
   choose **Allow**. That's the only time it asks.
5. Scan the QR code with your phone.

## Notes
- Port 7171, plain HTTP. The phone and TV must be on the same network (or Tailscale).
- The PIN and the helper's log are in `/data/local/tmp/couchpad/` on the box. **New PIN** on the TV
  screen changes it and disconnects paired phones.
- Allowing debugging gives CouchPad's helper the same rights `adb shell` has. Only paired phones can
  use it, and it only accepts the keys, clicks and commands of the CouchPad protocol.
- Tested on an onn 4K Streaming Device (Google TV, Android 14). Android 9 and up should work.
  If the phone pairs but nothing moves on the TV, check the log: "Can't create the keyboard/mouse" means
  that box's Android doesn't let the shell user create input devices.

## Build
Needs the Android SDK (platform 34, build-tools 34+), a JDK 17+ and Python:
```sh
python android/tools/build.py            # android/build/CouchPad-TV.apk
python android/tools/build.py install    # and adb install it
```
The build signs with `android/couchpad.keystore`, which it creates the first time. Keep it: updates
must be signed with the same key.
