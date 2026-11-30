#!/usr/bin/env python3
"""Builds app/ into build/CouchPad-TV.apk with plain Android SDK tools (no Gradle).

The phone page is copied from the repo's wwwroot/, so Windows, Steam Deck and Android TV serve the same page.
Needs the Android SDK (platform 34 + build-tools; ANDROID_HOME, or the default %LOCALAPPDATA%\Android\Sdk)
and a JDK 17+ (JAVA_HOME, or javac on PATH).

Usage: python android/tools/build.py [install]
  install = adb install -r on the connected box (set ANDROID_SERIAL if more than one device is connected)
Signing: android/couchpad.keystore (made on first build; keep it, updates must use the same key).
"""
import glob
import os
import shutil
import subprocess
import sys
import zipfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
SDK = os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT") or os.path.join(os.environ.get("LOCALAPPDATA", ""), "Android", "Sdk")
_bts = sorted(glob.glob(os.path.join(SDK, "build-tools", "3[4-9]*")))
if not _bts:
    sys.exit(f"No Android build-tools 34+ in {SDK}")
BT = _bts[-1]
JAR = os.path.join(SDK, "platforms", "android-34", "android.jar")
JBIN = os.path.join(os.environ["JAVA_HOME"], "bin") if os.environ.get("JAVA_HOME") else os.path.dirname(shutil.which("javac") or "")
BAT = ".bat" if os.name == "nt" else ""
APP, B = os.path.join(ROOT, "app"), os.path.join(ROOT, "build")
WWW = os.path.join(ROOT, "..", "wwwroot")
OUT = os.path.join(B, "CouchPad-TV.apk")


def run(*a):
    r = subprocess.run(list(a), capture_output=True, text=True)
    if r.returncode:
        sys.exit(f"FAILED: {' '.join(a[:2])}\n{r.stdout}{r.stderr}")
    return r.stdout


shutil.rmtree(B, ignore_errors=True)
for d in ("cls", "gen"):
    os.makedirs(os.path.join(B, d))
assets = os.path.join(B, "assets")
shutil.copytree(os.path.join(APP, "assets"), assets)
shutil.copytree(WWW, os.path.join(assets, "www"))

aapt2 = os.path.join(BT, "aapt2")
run(aapt2, "compile", "--dir", os.path.join(APP, "res"), "-o", os.path.join(B, "res.zip"))
run(aapt2, "link", "-I", JAR, "--manifest", os.path.join(APP, "AndroidManifest.xml"),
    "--java", os.path.join(B, "gen"), "-o", os.path.join(B, "base.apk"), os.path.join(B, "res.zip"))
srcs = (glob.glob(os.path.join(APP, "src", "**", "*.java"), recursive=True)
        + glob.glob(os.path.join(B, "gen", "**", "*.java"), recursive=True))
run(os.path.join(JBIN, "javac"), "--release", "8", "-encoding", "UTF-8", "-Xlint:-options",
    "-cp", JAR, "-d", os.path.join(B, "cls"), *srcs)
classes = glob.glob(os.path.join(B, "cls", "**", "*.class"), recursive=True)
run(os.path.join(BT, "d8" + BAT), "--min-api", "28", "--lib", JAR, "--output", B, *classes)
shutil.copy(os.path.join(B, "base.apk"), os.path.join(B, "unsigned.apk"))
# Added here, not with aapt2 -A: aapt2 on Windows stores asset paths with backslashes.
with zipfile.ZipFile(os.path.join(B, "unsigned.apk"), "a", zipfile.ZIP_DEFLATED) as z:
    z.write(os.path.join(B, "classes.dex"), "classes.dex")
    for folder, _, files in os.walk(assets):
        for f in files:
            full = os.path.join(folder, f)
            z.write(full, "assets/" + os.path.relpath(full, assets).replace(os.sep, "/"))
ks = os.path.join(ROOT, "couchpad.keystore")
if not os.path.exists(ks):
    run(os.path.join(JBIN, "keytool"), "-genkeypair", "-keystore", ks, "-storepass", "android",
        "-keypass", "android", "-alias", "k", "-keyalg", "RSA", "-keysize", "2048",
        "-validity", "36500", "-dname", "CN=CouchPad")
run(os.path.join(BT, "zipalign"), "-f", "4", os.path.join(B, "unsigned.apk"), os.path.join(B, "aligned.apk"))
run(os.path.join(BT, "apksigner" + BAT), "sign", "--ks", ks, "--ks-pass", "pass:android", "--key-pass", "pass:android",
    "--out", OUT, os.path.join(B, "aligned.apk"))
print("built", OUT)
if "install" in sys.argv:
    adb = shutil.which("adb") or os.path.join(SDK, "platform-tools", "adb")
    model = subprocess.run([adb, "shell", "getprop", "ro.product.model"], capture_output=True, text=True).stdout.strip()
    print(f"Installing on {model or 'the connected device'}...")
    r = subprocess.run([adb, "install", "-r", OUT], capture_output=True, text=True)
    print(r.stdout.strip() or r.stderr.strip())
