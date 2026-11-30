package com.couchpad.tv.helper;

import java.io.IOException;

/**
 * A virtual gamepad for one phone (player 2, 3...). It's a plain USB HID gamepad: Linux turns its
 * buttons into BTN_A/B/X/Y/TL/TR/SELECT/START/MODE/THUMBL/THUMBR, which Android maps to the standard
 * gamepad buttons, so any game or Moonlight sees a normal controller.
 */
final class Gamepad {
    private static final int PRODUCT = 0xC0C2;
    private static final byte[] DESCRIPTOR = Hid.bytes(
            0x05, 0x01, 0x09, 0x05, 0xA1, 0x01,
            // 15 buttons: usage n becomes BTN_GAMEPAD + n - 1
            0x05, 0x09, 0x19, 0x01, 0x29, 0x0F, 0x15, 0x00, 0x25, 0x01, 0x75, 0x01, 0x95, 0x0F, 0x81, 0x02,
            0x75, 0x01, 0x95, 0x01, 0x81, 0x01,
            // D-pad as a hat switch (1-8, 0 = centred), then 4 bits padding
            0x05, 0x01, 0x09, 0x39, 0x15, 0x01, 0x25, 0x08, 0x35, 0x00, 0x46, 0x3B, 0x01, 0x65, 0x14,
            0x75, 0x04, 0x95, 0x01, 0x81, 0x42, 0x65, 0x00, 0x75, 0x04, 0x95, 0x01, 0x81, 0x01,
            // Sticks: X, Y (left), Z, Rz (right), signed 16-bit
            0x09, 0x30, 0x09, 0x31, 0x09, 0x32, 0x09, 0x35, 0x16, 0x00, 0x80, 0x26, 0xFF, 0x7F,
            0x75, 0x10, 0x95, 0x04, 0x81, 0x02,
            // Triggers: Brake (left), Accelerator (right), 0-255
            0x05, 0x02, 0x09, 0xC5, 0x09, 0xC4, 0x15, 0x00, 0x26, 0xFF, 0x00, 0x75, 0x08, 0x95, 0x02, 0x81, 0x02,
            0xC0);

    // XInput button bit -> HID button number (1-based). 1=A 2=B 4=X 5=Y 7=LB 8=RB 11=Back 12=Start 13=Guide 14=LS 15=RS
    private static final int[][] BITS = {{0x1000, 1}, {0x2000, 2}, {0x4000, 4}, {0x8000, 5}, {0x0100, 7}, {0x0200, 8},
            {0x0020, 11}, {0x0010, 12}, {0x0400, 13}, {0x0040, 14}, {0x0080, 15}};
    // Hat value for up/down/left/right bits (XInput: 1 up, 2 down, 4 left, 8 right)
    private static final int[] HAT = new int[16];

    static {
        int[][] dirs = {{1, 1}, {1 | 8, 2}, {8, 3}, {2 | 8, 4}, {2, 5}, {2 | 4, 6}, {4, 7}, {1 | 4, 8}};
        for (int[] d : dirs) HAT[d[0]] = d[1];
    }

    private final Hid hid;

    Gamepad(int player) throws IOException {
        hid = new Hid("CouchPad Controller " + player, PRODUCT, DESCRIPTOR);
    }

    /** p = [buttons, lx, ly, rx, ry, lt, rt] with XInput conventions (stick up is positive). */
    void set(String[] p) {
        int b = Integer.parseInt(p[0]);
        int buttons = 0;
        for (int[] m : BITS) if ((b & m[0]) != 0) buttons |= 1 << (m[1] - 1);
        int hat = HAT[b & 0xF];
        int lx = stick(p[1]), ly = stick("" + -Integer.parseInt(p[2])), rx = stick(p[3]), ry = stick("" + -Integer.parseInt(p[4]));
        hid.send(Hid.bytes(buttons & 0xFF, buttons >> 8, hat,
                lx & 0xFF, lx >> 8, ly & 0xFF, ly >> 8, rx & 0xFF, rx >> 8, ry & 0xFF, ry >> 8,
                trigger(p[5]), trigger(p[6])));
    }

    private static int stick(String s) {
        return Math.max(-32767, Math.min(32767, Integer.parseInt(s)));
    }

    private static int trigger(String s) {
        return Math.max(0, Math.min(255, Integer.parseInt(s)));
    }

    void close() {
        hid.close();
    }
}
