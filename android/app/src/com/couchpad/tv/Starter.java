package com.couchpad.tv;

import android.content.Context;
import android.content.SharedPreferences;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.net.ConnectException;
import java.net.HttpURLConnection;
import java.net.URL;
import java.security.SecureRandom;

/** Starts the helper (see helper/Main.java) through the box's own debugging port, and talks to it. */
final class Starter {
    static final int PORT = 7171, ADB_PORT = 5555;

    /** What went wrong, in words for the TV screen. */
    static final class Problem extends Exception {
        Problem(String msg) {
            super(msg);
        }
    }

    static String token(Context c) {
        SharedPreferences p = c.getSharedPreferences("couchpad", Context.MODE_PRIVATE);
        String t = p.getString("token", null);
        if (t == null) {
            byte[] b = new byte[24];
            new SecureRandom().nextBytes(b);
            StringBuilder s = new StringBuilder();
            for (byte x : b) s.append(String.format("%02x", x));
            t = s.toString();
            p.edit().putString("token", t).apply();
        }
        return t;
    }

    static String url(Context c, String path) {
        return "http://127.0.0.1:" + PORT + path + "?token=" + token(c);
    }

    /** The helper's status, or null when it isn't running (or isn't ours). */
    static JSONObject status(Context c) {
        try {
            return new JSONObject(get(url(c, "/tv/status")));
        } catch (Exception e) {
            return null;
        }
    }

    static String get(String url) throws Exception {
        HttpURLConnection h = (HttpURLConnection) new URL(url).openConnection();
        h.setConnectTimeout(1500);
        h.setReadTimeout(3000);
        try (InputStream in = h.getInputStream()) {
            ByteArrayOutputStream b = new ByteArrayOutputStream();
            byte[] buf = new byte[8192];
            int n;
            while ((n = in.read(buf)) > 0) b.write(buf, 0, n);
            return b.toString("UTF-8");
        } finally {
            h.disconnect();
        }
    }

    /** Makes sure the helper from this exact app version is running. */
    static void ensure(Context c, Adb.Prompt prompt) throws Exception {
        String apk = c.getApplicationInfo().sourceDir;
        JSONObject s = status(c);
        if (s != null && apk.equals(s.optString("apk"))) return;

        Adb adb;
        try {
            adb = Adb.connect(c.getFilesDir(), ADB_PORT, prompt);
        } catch (ConnectException e) {
            throw new Problem("Network debugging is off.\n\nTurn on Developer options → USB debugging, then run "
                    + "\"adb tcpip 5555\" once from a computer (it stays on after restarts).");
        } catch (java.net.SocketTimeoutException e) {
            throw new Problem("Debugging permission wasn't given.\n\nOpen CouchPad again and choose Allow "
                    + "(tick \"Always allow\").");
        } catch (java.io.EOFException e) {
            throw new Problem("Debugging permission was refused.\n\nOpen CouchPad again and choose Allow "
                    + "(tick \"Always allow\").");
        }
        try {
            if (s != null) {   // an older version is running: ask it to quit and wait for the port to free up
                try {
                    get(url(c, "/tv/quit"));
                } catch (Exception ignored) {
                }
                for (int i = 0; i < 20 && status(c) != null; i++) Thread.sleep(150);
            }
            // The sleep lets setsid detach the helper before the session ends (adbd kills what's left in it).
            adb.shell("CLASSPATH=" + apk + " COUCHPAD_TOKEN=" + token(c)
                    + " setsid nohup app_process / com.couchpad.tv.helper.Main </dev/null >/dev/null 2>&1 & sleep 1");
        } finally {
            adb.close();
        }
        for (int i = 0; i < 40; i++) {
            Thread.sleep(250);
            s = status(c);
            if (s != null && apk.equals(s.optString("apk"))) return;
        }
        throw new Problem("CouchPad's helper didn't start. Is something else using port " + PORT + "?");
    }
}
