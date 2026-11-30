package com.couchpad.tv.helper;

import java.io.IOException;
import java.util.ArrayList;
import java.util.List;

/**
 * One virtual keyboard + mouse + media-keys device, shared by every phone. It exists only while a phone
 * is connected: while a keyboard is plugged in, Android hides the on-screen keyboard, and the TV remote
 * should still get it when nobody is using CouchPad.
 */
final class Input {
    private static final int PRODUCT = 0xC0C1;
    private static final int ID_KBD = 1, ID_CONSUMER = 2, ID_MOUSE = 3;

    private static final byte[] DESCRIPTOR = Hid.bytes(
            // Keyboard (report 1): modifier bits, reserved byte, 6 key slots
            0x05, 0x01, 0x09, 0x06, 0xA1, 0x01, 0x85, ID_KBD,
            0x05, 0x07, 0x19, 0xE0, 0x29, 0xE7, 0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x08, 0x81, 0x02,
            0x95, 0x01, 0x75, 0x08, 0x81, 0x01,
            0x95, 0x06, 0x75, 0x08, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x05, 0x07, 0x19, 0x00, 0x2A, 0xFF, 0x00, 0x81, 0x00,
            0xC0,
            // Consumer control (report 2): one bit each for just the keys in CONSUMER_KEYS. (A whole usage
            // range would make Linux report axes too, and Android would call the keyboard a joystick.)
            0x05, 0x0C, 0x09, 0x01, 0xA1, 0x01, 0x85, ID_CONSUMER,
            0x09, 0xE9, 0x09, 0xEA, 0x09, 0xE2, 0x09, 0xCD, 0x09, 0xB5, 0x09, 0xB6, 0x09, 0xB7,
            0x0A, 0x23, 0x02, 0x0A, 0x24, 0x02, 0x09, 0x41,
            0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x0A, 0x81, 0x02, 0x95, 0x06, 0x81, 0x01,
            0xC0,
            // Mouse (report 3): 3 buttons, 16-bit relative X/Y, wheel, horizontal wheel (AC Pan)
            0x05, 0x01, 0x09, 0x02, 0xA1, 0x01, 0x85, ID_MOUSE, 0x09, 0x01, 0xA1, 0x00,
            0x05, 0x09, 0x19, 0x01, 0x29, 0x03, 0x15, 0x00, 0x25, 0x01, 0x95, 0x03, 0x75, 0x01, 0x81, 0x02,
            0x95, 0x01, 0x75, 0x05, 0x81, 0x01,
            0x05, 0x01, 0x09, 0x30, 0x09, 0x31, 0x16, 0x01, 0x80, 0x26, 0xFF, 0x7F, 0x75, 0x10, 0x95, 0x02, 0x81, 0x06,
            0x09, 0x38, 0x15, 0x81, 0x25, 0x7F, 0x75, 0x08, 0x95, 0x01, 0x81, 0x06,
            0x05, 0x0C, 0x0A, 0x38, 0x02, 0x15, 0x81, 0x25, 0x7F, 0x75, 0x08, 0x95, 0x01, 0x81, 0x06,
            0xC0, 0xC0);

    /** Consumer usages in the order of their report bits. */
    private static final int[] CONSUMER_KEYS = {0xE9, 0xEA, 0xE2, 0xCD, 0xB5, 0xB6, 0xB7, 0x223, 0x224, 0x41};
    // 0x41 (Menu Pick) is Android's D-pad OK. With it, Android counts the keyboard as having a D-pad.

    private final Hid hid;
    private int consumer;                               // consumer key bits held
    private int mods;                                   // keyboard modifier bits
    private final List<Integer> down = new ArrayList<>();   // keyboard usages held
    private int buttons;
    private final int[] wheel = new int[2];             // leftover wheel units toward a whole notch

    Input() throws IOException {
        hid = new Hid("CouchPad", PRODUCT, DESCRIPTOR);
    }

    void close() {
        hid.close();
    }

    // ---------- mouse ----------
    synchronized void move(int dx, int dy) {
        // Large jumps are split so nothing is clipped to 16 bits.
        while (dx != 0 || dy != 0) {
            int x = Math.max(-32767, Math.min(32767, dx)), y = Math.max(-32767, Math.min(32767, dy));
            mouse(x, y, 0, 0);
            dx -= x;
            dy -= y;
        }
    }

    /** Wheel units like Windows: 120 is one notch, positive vertical is up, positive horizontal is right. */
    synchronized void scroll(int v, int h) {
        int[] notches = new int[2];
        int[] amount = {v, h};
        for (int i = 0; i < 2; i++) {
            wheel[i] += amount[i];
            notches[i] = wheel[i] / 120;
            wheel[i] -= notches[i] * 120;
        }
        if (notches[0] != 0 || notches[1] != 0)
            mouse(0, 0, clamp8(notches[0]), clamp8(notches[1]));
    }

    synchronized void button(char b, boolean pressed) {
        int bit = b == 'l' ? 1 : b == 'r' ? 2 : b == 'm' ? 4 : 0;
        if (bit == 0) return;
        buttons = pressed ? buttons | bit : buttons & ~bit;
        mouse(0, 0, 0, 0);
    }

    private void mouse(int dx, int dy, int wheelV, int wheelH) {
        hid.send(Hid.bytes(ID_MOUSE, buttons, dx & 0xFF, (dx >> 8) & 0xFF, dy & 0xFF, (dy >> 8) & 0xFF, wheelV, wheelH));
    }

    private static int clamp8(int v) {
        return Math.max(-127, Math.min(127, v));
    }

    // ---------- keyboard ----------
    /** usage: a keyboard-page usage (0x04-0xE7), or Keys.CONSUMER | usage for a media/Home/Back key. */
    synchronized void key(int usage, boolean pressed) {
        if ((usage & Keys.CONSUMER) != 0) {
            for (int i = 0; i < CONSUMER_KEYS.length; i++) {
                if (CONSUMER_KEYS[i] != (usage & 0xFFFF)) continue;
                consumer = pressed ? consumer | 1 << i : consumer & ~(1 << i);
                hid.send(Hid.bytes(ID_CONSUMER, consumer & 0xFF, consumer >> 8));
            }
            return;
        }
        if (usage >= 0xE0 && usage <= 0xE7) {
            int bit = 1 << (usage - 0xE0);
            mods = pressed ? mods | bit : mods & ~bit;
        } else if (pressed) {
            if (!down.contains(usage)) {
                if (down.size() == 6) down.remove(0);
                down.add(usage);
            }
        } else {
            down.remove((Integer) usage);
        }
        keyboard(mods);
    }

    synchronized void tap(int usage, int times) {
        for (int i = 0; i < times; i++) {
            key(usage, true);
            key(usage, false);
        }
    }

    /** Presses keys in order, then lets go in reverse: combo(LCTRL, V) is Ctrl+V. */
    synchronized void combo(int... usages) {
        for (int u : usages) key(u, true);
        for (int i = usages.length - 1; i >= 0; i--) key(usages[i], false);
    }

    /** Types text on a US layout. Returns the characters that aren't on it (emoji, accents). */
    synchronized String type(String text) {
        StringBuilder missed = new StringBuilder();
        text = Keys.normalize(text);
        for (int i = 0; i < text.length(); ) {
            int cp = text.codePointAt(i);
            i += Character.charCount(cp);
            int k = cp < 128 ? Keys.CHAR[cp] : 0;
            if (k == 0) {
                missed.appendCodePoint(cp);
                continue;
            }
            int usage = k & 0xFF;
            // Shifted characters add Shift for this key only (a sticky Shift from the key bar stays as it is).
            int m = (k & Keys.SHIFT) != 0 ? mods | 0x02 : mods;
            keyboard(m, usage);
            keyboard(m);
        }
        return missed.toString();
    }

    private void keyboard(int modifiers, int... extra) {
        byte[] r = new byte[9];
        r[0] = ID_KBD;
        r[1] = (byte) modifiers;
        int n = 3;
        for (int u : down) if (n < 9) r[n++] = (byte) u;
        for (int u : extra) if (n < 9) r[n++] = (byte) u;
        hid.send(r);
    }

    /** Lets go of everything (a phone disconnected while holding a key or button). */
    synchronized void releaseAll() {
        mods = 0;
        down.clear();
        buttons = 0;
        consumer = 0;
        keyboard(0);
        mouse(0, 0, 0, 0);
        hid.send(Hid.bytes(ID_CONSUMER, 0, 0));
    }
}
