package com.couchpad.tv.helper;

import java.io.IOException;
import java.io.RandomAccessFile;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;

/**
 * A virtual USB HID device made through /dev/uhid. To Android it looks like a real keyboard, mouse or
 * gamepad plugged into the box: the mouse pointer shows, keys go to whatever app is in front, and games
 * see a controller. Only read() and write() are needed (no ioctl), so plain Java does it.
 * One open handle is one device.
 */
final class Hid {
    private static final int UHID_DESTROY = 1, UHID_CREATE2 = 11, UHID_INPUT2 = 12;
    private static final int BUS_USB = 0x03;
    static final int VENDOR = 0x1209;   // pid.codes, open-source test range

    private final RandomAccessFile dev;
    private final String name;
    private volatile boolean closed;

    Hid(String name, int product, byte[] descriptor) throws IOException {
        this.name = name;
        dev = new RandomAccessFile("/dev/uhid", "rw");
        ByteBuffer b = ByteBuffer.allocate(4 + 128 + 64 + 64 + 2 + 2 + 4 * 4 + descriptor.length).order(ByteOrder.LITTLE_ENDIAN);
        b.putInt(UHID_CREATE2);
        b.put(fixed(name, 128)).put(fixed("couchpad", 64)).put(fixed("", 64));
        b.putShort((short) descriptor.length).putShort((short) BUS_USB);
        b.putInt(VENDOR).putInt(product).putInt(0x0100).putInt(0);
        b.put(descriptor);
        try {
            dev.write(b.array());
        } catch (IOException e) {
            dev.close();
            throw e;
        }
        Thread t = new Thread(this::drain, "uhid-" + name);
        t.setDaemon(true);
        t.start();
    }

    private static byte[] fixed(String s, int n) {
        byte[] out = new byte[n];
        byte[] src = s.getBytes(StandardCharsets.UTF_8);
        System.arraycopy(src, 0, out, 0, Math.min(src.length, n - 1));
        return out;
    }

    /** The kernel queues events for us (start, open, keyboard LEDs...). None are needed; reading keeps the queue empty. */
    private void drain() {
        byte[] buf = new byte[4380];
        try {
            while (!closed && dev.read(buf) > 0) { /* ignored */ }
        } catch (IOException ignored) {
        }
    }

    synchronized void send(byte[] report) {
        if (closed) return;
        ByteBuffer b = ByteBuffer.allocate(4 + 2 + report.length).order(ByteOrder.LITTLE_ENDIAN);
        b.putInt(UHID_INPUT2).putShort((short) report.length).put(report);
        try {
            dev.write(b.array());
        } catch (IOException e) {
            Main.Log.e("uhid " + name + ": " + e.getMessage());
        }
    }

    synchronized void close() {
        if (closed) return;
        closed = true;
        try {
            dev.write(ByteBuffer.allocate(4).order(ByteOrder.LITTLE_ENDIAN).putInt(UHID_DESTROY).array());
        } catch (IOException ignored) {
        }
        try {
            dev.close();
        } catch (IOException ignored) {
        }
    }

    static byte[] bytes(int... v) {
        byte[] out = new byte[v.length];
        for (int i = 0; i < v.length; i++) out[i] = (byte) v[i];
        return out;
    }
}
