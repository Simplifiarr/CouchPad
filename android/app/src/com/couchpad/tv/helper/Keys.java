package com.couchpad.tv.helper;

import java.util.HashMap;
import java.util.Map;

/**
 * The phone sends Windows virtual-key codes (the protocol started on Windows). These map them, and plain
 * text, to USB HID keyboard usages on a US layout, which Android turns into its own key codes.
 */
final class Keys {
    static final int CONSUMER = 0x10000;   // flag: a consumer-page usage (media keys, Home, Back)
    static final int SHIFT = 0x100;        // flag in CHAR: needs Shift

    static final int LCTRL = 0xE0, LSHIFT = 0xE1, LALT = 0xE2, BACKSPACE = 0x2A, V = 0x19;
    static final int VOLUME_UP = CONSUMER | 0xE9, VOLUME_DOWN = CONSUMER | 0xEA, MUTE = CONSUMER | 0xE2;
    static final int PLAY_PAUSE = CONSUMER | 0xCD, NEXT = CONSUMER | 0xB5, PREV = CONSUMER | 0xB6, STOP = CONSUMER | 0xB7;

    static final Map<Integer, Integer> VK = new HashMap<>();
    static final int[] CHAR = new int[128];

    static {
        for (int i = 0; i < 26; i++) VK.put(0x41 + i, 0x04 + i);              // A-Z
        for (int i = 1; i <= 9; i++) VK.put(0x30 + i, 0x1E + i - 1);          // 1-9
        VK.put(0x30, 0x27);                                                   // 0
        for (int i = 0; i < 12; i++) VK.put(0x70 + i, 0x3A + i);              // F1-F12
        int[][] pairs = {
                {0x0D, 0x28}, {0x1B, 0x29}, {0x08, 0x2A}, {0x09, 0x2B}, {0x20, 0x2C},
                {0xBD, 0x2D}, {0xBB, 0x2E}, {0xDB, 0x2F}, {0xDD, 0x30}, {0xDC, 0x31}, {0xBA, 0x33}, {0xDE, 0x34},
                {0xC0, 0x35}, {0xBC, 0x36}, {0xBE, 0x37}, {0xBF, 0x38}, {0x14, 0x39},
                {0x2C, 0x46}, {0x91, 0x47}, {0x13, 0x48}, {0x2D, 0x49}, {0x24, 0x4A}, {0x21, 0x4B}, {0x2E, 0x4C},
                {0x23, 0x4D}, {0x22, 0x4E}, {0x27, 0x4F}, {0x25, 0x50}, {0x28, 0x51}, {0x26, 0x52}, {0x5D, 0x65},
                {0x10, 0xE1}, {0xA0, 0xE1}, {0xA1, 0xE5}, {0x11, 0xE0}, {0xA2, 0xE0}, {0xA3, 0xE4},
                {0x12, 0xE2}, {0xA4, 0xE2}, {0xA5, 0xE6}, {0x5B, 0xE3}, {0x5C, 0xE7},
                {0xAD, MUTE}, {0xAE, VOLUME_DOWN}, {0xAF, VOLUME_UP},
                {0xB0, NEXT}, {0xB1, PREV}, {0xB2, STOP}, {0xB3, PLAY_PAUSE},
        };
        for (int[] p : pairs) VK.put(p[0], p[1]);

        for (int i = 0; i < 26; i++) {
            CHAR['a' + i] = 0x04 + i;
            CHAR['A' + i] = (0x04 + i) | SHIFT;
        }
        for (int i = 1; i <= 9; i++) CHAR['0' + i] = 0x1E + i - 1;
        CHAR['0'] = 0x27;
        String shifted = "!@#$%^&*()";
        for (int i = 0; i < 10; i++) CHAR[shifted.charAt(i)] = CHAR["1234567890".charAt(i)] | SHIFT;
        CHAR[' '] = 0x2C;
        CHAR['\n'] = 0x28;
        CHAR['\r'] = 0x28;
        CHAR['\t'] = 0x2B;
        String plain = "-=[]\\;'`,./", shift = "_+{}|:\"~<>?";
        int[] usage = {0x2D, 0x2E, 0x2F, 0x30, 0x31, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38};
        for (int i = 0; i < plain.length(); i++) {
            CHAR[plain.charAt(i)] = usage[i];
            CHAR[shift.charAt(i)] = usage[i] | SHIFT;
        }
    }

    /** iPhone "smart punctuation" and friends, so they still type on a US keyboard. */
    static String normalize(String s) {
        StringBuilder b = new StringBuilder(s.length());
        for (int i = 0; i < s.length(); i++) {
            char c = s.charAt(i);
            switch (c) {
                case '‘': case '’': case '‚': b.append('\''); break;
                case '“': case '”': case '„': b.append('"'); break;
                case '–': case '—': case '−': b.append('-'); break;
                case ' ': b.append(' '); break;
                case '…': b.append("..."); break;
                default: b.append(c);
            }
        }
        return b.toString();
    }

    private Keys() {}
}
