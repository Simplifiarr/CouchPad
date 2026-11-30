package com.couchpad.tv.helper;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.DataInputStream;
import java.io.EOFException;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.HashSet;
import java.util.Set;
import java.util.concurrent.atomic.AtomicInteger;

/** One connected phone. */
final class Session {
    private static final int MAX_MESSAGE = 64 * 1024;
    private static final AtomicInteger players = new AtomicInteger(1);

    private final Server server;
    private final Socket socket;
    private final DataInputStream in;
    private final OutputStream out;
    private final String ip;
    volatile boolean authed;
    private volatile boolean closed;
    private Input input;
    private final Set<Character> heldButtons = new HashSet<>();
    private final Set<Integer> heldKeys = new HashSet<>();
    private Gamepad gamepad;
    private boolean gamepadFailed;
    private String lastTrack = "\0";

    Session(Server server, Socket socket, InputStream in, OutputStream out, String ip) {
        this.server = server;
        this.socket = socket;
        this.in = new DataInputStream(in);
        this.out = out;
        this.ip = ip;
    }

    void close() {
        closed = true;
        try {
            socket.close();
        } catch (IOException ignored) {
        }
    }

    // ---------- WebSocket framing ----------
    synchronized void send(String text) {
        if (closed) return;
        byte[] data = text.getBytes(StandardCharsets.UTF_8);
        int n = data.length;
        try {
            if (n < 126) out.write(new byte[]{(byte) 0x81, (byte) n});
            else if (n < 65536) out.write(new byte[]{(byte) 0x81, 126, (byte) (n >> 8), (byte) n});
            else {
                out.write(new byte[]{(byte) 0x81, 127, 0, 0, 0, 0, (byte) (n >> 24), (byte) (n >> 16), (byte) (n >> 8), (byte) n});
            }
            out.write(data);
            out.flush();
        } catch (IOException e) {
            closed = true;
        }
    }

    private synchronized void control(int op, byte[] data) throws IOException {
        out.write(new byte[]{(byte) (0x80 | op), (byte) data.length});
        out.write(data);
        out.flush();
    }

    void run() {
        ByteArrayOutputStream parts = new ByteArrayOutputStream();
        try {
            while (!closed) {
                int b1 = in.readUnsignedByte(), b2 = in.readUnsignedByte();
                long n = b2 & 0x7F;
                if (n == 126) n = in.readUnsignedShort();
                else if (n == 127) n = in.readLong();
                if (n > MAX_MESSAGE || (b2 & 0x80) == 0) break;   // too big, or not masked
                byte[] mask = new byte[4];
                in.readFully(mask);
                byte[] data = new byte[(int) n];
                in.readFully(data);
                for (int i = 0; i < data.length; i++) data[i] ^= mask[i & 3];
                int op = b1 & 0x0F;
                if (op == 8) {           // close: answer it, then hang up
                    control(8, new byte[0]);
                    break;
                }
                if (op == 9) {           // ping
                    control(10, data);
                    continue;
                }
                if (op == 0 || op == 1 || op == 2) {
                    parts.write(data);
                    if (parts.size() > MAX_MESSAGE) break;
                    if ((b1 & 0x80) != 0) {
                        String msg = new String(parts.toByteArray(), StandardCharsets.UTF_8);
                        parts.reset();
                        handle(msg);
                    }
                }
            }
        } catch (EOFException ignored) {
        } catch (IOException ignored) {
        } finally {
            cleanup();
        }
    }

    private void cleanup() {
        if (input != null) {
            for (char b : heldButtons) input.button(b, false);
            for (int k : heldKeys) input.key(k, false);
        }
        heldButtons.clear();
        heldKeys.clear();
        if (gamepad != null) {
            gamepad.close();
            gamepad = null;
            players.decrementAndGet();
        }
        if (authed) {
            server.release();
            Main.Log.i("Disconnected: " + ip);
        }
        authed = false;
        input = null;
        close();
    }

    // ---------- messages ----------
    private void handle(String msg) {
        int sp = msg.indexOf(' ');
        String cmd = sp < 0 ? msg : msg.substring(0, sp);
        String rest = sp < 0 ? "" : msg.substring(sp + 1);
        if (!authed) {
            if (!cmd.equals("a")) {
                send("auth");
                return;
            }
            String result = server.tryAuth(ip, rest);
            send(result);
            if (result.equals("ok")) {
                authed = true;
                input = server.acquire();
                send("dev TV");
                JSONArray names = new JSONArray();
                for (String[] s : Server.SHORTCUTS) names.put(s[0]);
                send("sc " + names);
            }
            return;
        }
        try {
            dispatch(cmd, rest);
        } catch (NumberFormatException | IndexOutOfBoundsException ignored) {
            // malformed frame
        } catch (Exception e) {
            Main.Log.e("\"" + cmd + "\" failed: " + e);   // one bad command must not drop the phone
        }
    }

    private void dispatch(String cmd, String rest) throws Exception {
        String[] p = rest.split(" ");
        Input inp = input;
        switch (cmd) {
            case "m":
                if (inp != null) inp.move(Integer.parseInt(p[0]), Integer.parseInt(p[1]));
                break;
            case "s":
                if (inp != null) inp.scroll(Integer.parseInt(p[0]), Integer.parseInt(p[1]));
                break;
            case "c":
                if (inp != null) {
                    inp.button(rest.charAt(0), true);
                    inp.button(rest.charAt(0), false);
                }
                break;
            case "d":
            case "u":
                if (inp != null) {
                    boolean down = cmd.equals("d");
                    if (down) heldButtons.add(rest.charAt(0));
                    else heldButtons.remove(rest.charAt(0));
                    inp.button(rest.charAt(0), down);
                }
                break;
            case "kd":
            case "ku":
            case "k": {
                Integer usage = Keys.VK.get(Integer.parseInt(p[0], 16));
                if (usage == null || inp == null) break;
                if (cmd.equals("k")) inp.tap(usage, 1);
                else {
                    boolean down = cmd.equals("kd");
                    if (down) heldKeys.add(usage);
                    else heldKeys.remove(usage);
                    inp.key(usage, down);
                }
                break;
            }
            case "b":
                if (inp != null) inp.tap(Keys.BACKSPACE, Math.max(0, Math.min(500, Integer.parseInt(p[0]))));
                break;
            case "t":
                typeText(rest);
                break;
            case "x": {
                int i = Integer.parseInt(p[0]);
                if (i >= 0 && i < Server.SHORTCUTS.length) {
                    Main.Log.i("Shortcut: " + Server.SHORTCUTS[i][0]);
                    Droid.sh(Server.SHORTCUTS[i][1].split(" "));
                }
                break;
            }
            case "cs":
                server.droid.setClipboard(rest);
                break;
            case "cp":
                if (server.droid.setClipboard(rest) && inp != null) inp.combo(Keys.LCTRL, Keys.V);
                else typeText(rest);
                break;
            case "cg": {
                String t = server.droid.getClipboard();
                send("cb " + (t == null ? "" : t));
                break;
            }
            case "mg":
                sendMedia();
                break;
            case "mc":
                if (!server.droid.mediaCommand(p[0]) && inp != null) {   // no media session: press the media key
                    Integer key = p[0].equals("play") ? Keys.PLAY_PAUSE : p[0].equals("next") ? Keys.NEXT
                            : p[0].equals("prev") ? Keys.PREV : p[0].equals("stop") ? Keys.STOP : null;
                    if (key != null) inp.tap(key, 1);
                }
                break;
            case "vs":
                server.droid.setVolume(Integer.parseInt(p[0]));
                break;
            case "vm":
                if (inp != null) inp.tap(Keys.MUTE, 1);
                break;
            case "g":
                if (gamepad == null) {
                    if (gamepadFailed) break;
                    try {
                        gamepad = new Gamepad(players.incrementAndGet());
                        Main.Log.i("Gamepad plugged in");
                        send("gp ok");
                    } catch (IOException e) {
                        gamepadFailed = true;
                        Main.Log.e("Gamepad couldn't be created: " + e.getMessage());
                        send("gp failed");
                        break;
                    }
                }
                gamepad.set(p);
                break;
            case "g0":
                if (gamepad != null) {
                    gamepad.close();
                    gamepad = null;
                    players.decrementAndGet();
                    Main.Log.i("Gamepad unplugged");
                }
                gamepadFailed = false;
                break;
            case "p":
                send("p " + rest);
                break;
            default:
                break;
        }
    }

    private void typeText(String text) {
        if (input == null) return;
        // Typed on a US keyboard; emoji and accents aren't on one, so those runs are pasted through the clipboard.
        String t = Keys.normalize(text);
        StringBuilder run = new StringBuilder();
        boolean typeable = true;
        for (int i = 0; i < t.length(); ) {
            int cp = t.codePointAt(i);
            i += Character.charCount(cp);
            boolean ok = cp < 128 && Keys.CHAR[cp] != 0;
            if (run.length() > 0 && ok != typeable) {
                typeRun(run.toString(), typeable);
                run.setLength(0);
            }
            typeable = ok;
            run.appendCodePoint(cp);
        }
        if (run.length() > 0) typeRun(run.toString(), typeable);
    }

    private void typeRun(String run, boolean typeable) {
        if (typeable) input.type(run);
        else if (server.droid.setClipboard(run)) input.combo(Keys.LCTRL, Keys.V);
    }

    private void sendMedia() throws Exception {
        JSONObject state = server.droid.media();
        send("media " + state);
        String track = state.optString("app") + "|" + state.optString("title") + "|" + state.optString("artist");
        if (!track.equals(lastTrack)) {
            lastTrack = track;
            send("art " + (state.optBoolean("hasSession") ? server.droid.art() : ""));
        }
    }
}
