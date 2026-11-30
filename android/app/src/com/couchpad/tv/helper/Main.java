package com.couchpad.tv.helper;

import android.os.Looper;

import java.io.File;
import java.io.FileOutputStream;
import java.io.PrintStream;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

/**
 * The CouchPad helper. The TV app starts it through the box's own debugging connection, so it runs as
 * the "shell" user, which Android lets create virtual input devices (/dev/uhid) and read media sessions.
 * A normal app can't do either.
 *
 *   CLASSPATH=<the app's base.apk> COUCHPAD_TOKEN=<secret> app_process / com.couchpad.tv.helper.Main
 */
public final class Main {
    public static final String VERSION = "2.0.0";
    static final File DIR = new File("/data/local/tmp/couchpad");

    public static void main(String[] args) throws Exception {
        DIR.mkdirs();
        DIR.setReadable(false, false);
        DIR.setReadable(true, true);
        DIR.setExecutable(false, false);
        DIR.setExecutable(true, true);
        Log.open(new File(DIR, "couchpad.log"));
        String apk = System.getenv("CLASSPATH");
        String token = System.getenv("COUCHPAD_TOKEN");
        if (apk == null || token == null || token.length() < 16) {
            Log.e("CLASSPATH and COUCHPAD_TOKEN must be set");
            System.exit(2);
        }
        int port = 7171;
        for (int i = 0; i + 1 < args.length; i++) if (args[i].equals("--port")) port = Integer.parseInt(args[i + 1]);
        Looper.prepareMainLooper();   // some framework classes want a Looper on the thread that builds them
        Thread.setDefaultUncaughtExceptionHandler((t, e) -> Log.e("Crash in " + t.getName() + ": " + Log.trace(e)));
        new Server(port, apk, token).run();
    }

    /** Small file log; the TV app shows its tail when something goes wrong. */
    static final class Log {
        private static PrintStream out = System.out;
        private static final SimpleDateFormat F = new SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.US);

        static void open(File f) {
            try {
                if (f.length() > 512 * 1024) f.renameTo(new File(f.getPath() + ".old"));
                out = new PrintStream(new FileOutputStream(f, true), true, "UTF-8");
            } catch (Exception e) {
                System.err.println("log: " + e);
            }
        }

        static synchronized void w(String level, String msg) {
            out.println(F.format(new Date()) + " " + level + " " + msg);
        }

        static void i(String msg) { w("INFO ", msg); }
        static void e(String msg) { w("ERROR", msg); }

        static String trace(Throwable e) {
            java.io.StringWriter sw = new java.io.StringWriter();
            e.printStackTrace(new java.io.PrintWriter(sw));
            return sw.toString();
        }
    }
}
