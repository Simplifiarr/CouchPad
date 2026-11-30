package com.couchpad.tv.helper;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.BufferedInputStream;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.NetworkInterface;
import java.net.ServerSocket;
import java.net.Socket;
import java.net.URLDecoder;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.security.MessageDigest;
import java.security.SecureRandom;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;
import java.util.zip.ZipEntry;
import java.util.zip.ZipFile;

/**
 * Serves the phone page and the WebSocket (same protocol as Windows and the Steam Deck, see PLAN.md in
 * the CouchPad repo), plus a few /tv/ endpoints the TV app uses on 127.0.0.1 with its secret token.
 */
final class Server {
    static final int MAX_FAILURES = 5;
    static final long LOCKOUT_MS = 60_000;

    /** The phone's ★ row: name, then the shell command that does it. */
    static final String[][] SHORTCUTS = {
            {"Home", "input keyevent KEYCODE_HOME"},
            {"Back", "input keyevent KEYCODE_BACK"},
            {"Recent apps", "input keyevent KEYCODE_APP_SWITCH"},
            {"Settings", "am start -a android.settings.SETTINGS"},
            {"Sleep", "input keyevent KEYCODE_SLEEP"},
    };

    private static final Map<String, String> TYPES = new HashMap<>();

    static {
        TYPES.put("html", "text/html; charset=utf-8");
        TYPES.put("js", "text/javascript; charset=utf-8");
        TYPES.put("css", "text/css; charset=utf-8");
        TYPES.put("png", "image/png");
        TYPES.put("svg", "image/svg+xml");
        TYPES.put("ico", "image/x-icon");
        TYPES.put("webmanifest", "application/manifest+json");
        TYPES.put("json", "application/json");
        TYPES.put("txt", "text/plain; charset=utf-8");
    }

    final int port;
    final String apk;
    private final byte[] token;
    private final ZipFile zip;
    private final File settingsFile = new File(Main.DIR, "settings.json");
    private String pin;
    final Set<Session> sessions = ConcurrentHashMap.newKeySet();
    private final Map<String, long[]> failures = new HashMap<>();   // ip -> {count, until}
    final Droid droid = new Droid();
    private Input input;
    private int users;
    private String clip;
    private final long started = System.currentTimeMillis();

    Server(int port, String apk, String token) throws IOException {
        this.port = port;
        this.apk = apk;
        this.token = token.getBytes(StandardCharsets.UTF_8);
        this.zip = new ZipFile(apk);
        loadPin();
    }

    void run() throws IOException {
        ServerSocket ss = new ServerSocket();
        ss.setReuseAddress(true);
        try {
            ss.bind(new InetSocketAddress(port));
        } catch (IOException e) {
            Main.Log.e("Port " + port + " is busy: " + e.getMessage());
            System.exit(3);
        }
        Main.Log.i("CouchPad TV helper " + Main.VERSION + " listening on port " + port + " (" + apk + ")");
        Thread w = new Thread(this::watch, "watch");
        w.setDaemon(true);
        w.start();
        while (true) {
            Socket s = ss.accept();
            new Thread(() -> client(s), "client").start();
        }
    }

    // ---------- PIN ----------
    private void loadPin() {
        try {
            JSONObject j = new JSONObject(new String(Files.readAllBytes(settingsFile.toPath()), StandardCharsets.UTF_8));
            String p = j.optString("pin");
            if (p.matches("\\d{6}")) {
                pin = p;
                return;
            }
        } catch (Exception ignored) {
        }
        newPin();
    }

    synchronized void newPin() {
        pin = String.format("%06d", new SecureRandom().nextInt(1_000_000));
        try {
            File tmp = new File(settingsFile.getPath() + ".tmp");
            try (FileOutputStream o = new FileOutputStream(tmp)) {
                o.write(new JSONObject().put("pin", pin).toString(2).getBytes(StandardCharsets.UTF_8));
            }
            tmp.setReadable(false, false);
            tmp.setReadable(true, true);
            tmp.renameTo(settingsFile);
        } catch (Exception e) {
            Main.Log.e("Can't save settings: " + e);
        }
        for (Session s : sessions) s.close();   // paired phones must enter the new PIN
    }

    synchronized String tryAuth(String ip, String attempt) {
        long now = System.currentTimeMillis();
        long[] f = failures.get(ip);
        if (f != null && f[0] >= MAX_FAILURES && f[1] > now) return "locked";
        if (MessageDigest.isEqual(attempt.trim().getBytes(StandardCharsets.UTF_8), pin.getBytes(StandardCharsets.UTF_8))) {
            failures.remove(ip);
            Main.Log.i("Connected: " + ip);
            return "ok";
        }
        long count = (f != null && f[1] > now ? f[0] : 0) + 1;
        failures.put(ip, new long[]{count, now + LOCKOUT_MS});
        Main.Log.i("Wrong PIN from " + ip + " (" + count + "/" + MAX_FAILURES + ")");
        return count >= MAX_FAILURES ? "locked" : "no";
    }

    // ---------- the shared keyboard + mouse ----------
    /** A paired phone is using the keyboard/mouse: plug it in if it isn't yet. */
    synchronized Input acquire() {
        users++;
        if (input == null) {
            try {
                input = new Input();
                Main.Log.i("Keyboard and mouse plugged in");
            } catch (IOException e) {
                Main.Log.e("Can't create the keyboard/mouse (/dev/uhid): " + e.getMessage());
            }
        }
        return input;
    }

    synchronized Input input() {
        return input;
    }

    /** Last phone gone: unplug, so the TV's on-screen keyboard works again for the remote. */
    synchronized void release() {
        users = Math.max(0, users - 1);
        if (users == 0 && input != null) {
            input.close();
            input = null;
            Main.Log.i("Keyboard and mouse unplugged");
        }
    }

    // ---------- background ----------
    /** Sends text copied on the TV to the phones. */
    private void watch() {
        while (true) {
            try {
                Thread.sleep(1500);
                boolean any = false;
                for (Session s : sessions) any |= s.authed;
                if (!any) {
                    clip = null;
                    continue;
                }
                String text = droid.getClipboard();
                if (text != null && !text.equals(clip)) {
                    boolean first = clip == null;
                    clip = text;
                    if (!first && !text.isEmpty()) for (Session s : sessions) if (s.authed) s.send("cb " + text);
                }
            } catch (Throwable e) {
                Main.Log.e("watch: " + e);
            }
        }
    }

    // ---------- HTTP ----------
    private void client(Socket s) {
        String ip = s.getInetAddress().getHostAddress();
        try {
            s.setTcpNoDelay(true);   // every touch goes out right away
            s.setSoTimeout(15_000);
            InputStream in = new BufferedInputStream(s.getInputStream());
            OutputStream out = s.getOutputStream();
            String head = readHead(in);
            if (head == null) return;
            String[] lines = head.split("\r\n");
            String[] first = lines[0].split(" ");
            if (first.length < 2) return;
            String method = first[0], target = first[1];
            Map<String, String> headers = new HashMap<>();
            for (int i = 1; i < lines.length; i++) {
                int c = lines[i].indexOf(':');
                if (c > 0) headers.put(lines[i].substring(0, c).trim().toLowerCase(), lines[i].substring(c + 1).trim());
            }
            int q = target.indexOf('?');
            String path = q < 0 ? target : target.substring(0, q);
            Map<String, String> query = q < 0 ? Collections.emptyMap() : parseQuery(target.substring(q + 1));

            if (path.equals("/ws") && headers.getOrDefault("upgrade", "").equalsIgnoreCase("websocket")) {
                String key = headers.getOrDefault("sec-websocket-key", "");
                byte[] sha = MessageDigest.getInstance("SHA-1")
                        .digest((key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").getBytes(StandardCharsets.US_ASCII));
                out.write(("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                        + "Sec-WebSocket-Accept: " + java.util.Base64.getEncoder().encodeToString(sha) + "\r\n\r\n")
                        .getBytes(StandardCharsets.US_ASCII));
                out.flush();
                s.setSoTimeout(0);
                Session session = new Session(this, s, in, out, ip);
                sessions.add(session);
                try {
                    session.run();
                } finally {
                    sessions.remove(session);
                }
                return;
            }
            if (!method.equals("GET") && !method.equals("HEAD")) {
                respond(out, 405, "text/plain", "Method not allowed".getBytes(), false);
                return;
            }
            if (path.startsWith("/tv/")) {
                tv(s, out, path, query);
                return;
            }
            String rel = path.equals("/") || path.isEmpty() ? "index.html" : path.substring(1);
            staticFile(out, "assets/www/" + rel, method.equals("HEAD"));
        } catch (IOException ignored) {
        } catch (Exception e) {
            Main.Log.e("request from " + ip + ": " + e);
        } finally {
            try {
                s.close();
            } catch (IOException ignored) {
            }
        }
    }

    /** The TV app's own endpoints: only from this box, and only with the app's token. */
    private void tv(Socket s, OutputStream out, String path, Map<String, String> query) throws Exception {
        InetAddress from = s.getInetAddress();
        boolean page = path.equals("/tv/index.html") || path.equals("/tv/qrcode.js");   // no secrets in these
        boolean ok = from.isLoopbackAddress() && (page
                || MessageDigest.isEqual(query.getOrDefault("token", "").getBytes(StandardCharsets.UTF_8), token));
        if (!ok) {
            respond(out, 404, "text/plain", "Not found".getBytes(), false);
            return;
        }
        switch (path) {
            case "/tv/status":
                respond(out, 200, TYPES.get("json"), status().toString().getBytes(StandardCharsets.UTF_8), false);
                return;
            case "/tv/newpin":
                newPin();
                Main.Log.i("New PIN made on the TV");
                respond(out, 200, TYPES.get("json"), status().toString().getBytes(StandardCharsets.UTF_8), false);
                return;
            case "/tv/log":
                File log = new File(Main.DIR, "couchpad.log");
                byte[] all = log.exists() ? Files.readAllBytes(log.toPath()) : new byte[0];
                int from0 = Math.max(0, all.length - 16 * 1024);
                byte[] tail = new byte[all.length - from0];
                System.arraycopy(all, from0, tail, 0, tail.length);
                respond(out, 200, TYPES.get("txt"), tail, false);
                return;
            case "/tv/quit":
                respond(out, 200, "text/plain", "bye".getBytes(), false);
                Main.Log.i("Quitting (asked by the TV app)");
                out.flush();
                System.exit(0);
                return;
            default:
                staticFile(out, "assets" + path, false);   // /tv/index.html, /tv/qrcode.js
        }
    }

    JSONObject status() throws Exception {
        List<String> ips = localIps();
        JSONArray urls = new JSONArray();
        for (String ip : ips) urls.put("http://" + ip + ":" + port + "/");
        int phones = 0;
        for (Session x : sessions) if (x.authed) phones++;
        return new JSONObject().put("running", true).put("version", Main.VERSION).put("apk", apk).put("port", port)
                .put("pin", pin).put("ips", new JSONArray(ips)).put("urls", urls).put("phones", phones)
                .put("keyboard", input() != null).put("uptime", (System.currentTimeMillis() - started) / 1000);
    }

    private void staticFile(OutputStream out, String name, boolean headOnly) throws IOException {
        if (name.contains("..")) {
            respond(out, 404, "text/plain", "Not found".getBytes(), false);
            return;
        }
        ZipEntry e = zip.getEntry(name);
        if (e == null || e.isDirectory()) {
            respond(out, 404, "text/plain", "Not found".getBytes(), false);
            return;
        }
        ByteArrayOutputStream b = new ByteArrayOutputStream();
        try (InputStream in = zip.getInputStream(e)) {
            byte[] buf = new byte[16384];
            int n;
            while ((n = in.read(buf)) > 0) b.write(buf, 0, n);
        }
        String ext = name.substring(name.lastIndexOf('.') + 1);
        respond(out, 200, TYPES.getOrDefault(ext, "application/octet-stream"), b.toByteArray(), headOnly);
    }

    private static void respond(OutputStream out, int code, String type, byte[] body, boolean headOnly) throws IOException {
        String reason = code == 200 ? "OK" : code == 404 ? "Not Found" : "Method Not Allowed";
        out.write(("HTTP/1.1 " + code + " " + reason + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.length
                + "\r\nCache-Control: no-cache\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n")
                .getBytes(StandardCharsets.US_ASCII));
        if (!headOnly) out.write(body);
        out.flush();
    }

    private static String readHead(InputStream in) throws IOException {
        ByteArrayOutputStream b = new ByteArrayOutputStream();
        int state = 0;
        while (b.size() < 16384) {
            int c = in.read();
            if (c < 0) return null;
            b.write(c);
            state = (c == '\r' && (state == 0 || state == 2)) ? state + 1 : (c == '\n' && (state == 1 || state == 3)) ? state + 1 : 0;
            if (state == 4) return new String(b.toByteArray(), StandardCharsets.ISO_8859_1);
        }
        return null;
    }

    private static Map<String, String> parseQuery(String q) {
        Map<String, String> m = new HashMap<>();
        for (String part : q.split("&")) {
            int e = part.indexOf('=');
            try {
                if (e > 0) m.put(URLDecoder.decode(part.substring(0, e), "UTF-8"), URLDecoder.decode(part.substring(e + 1), "UTF-8"));
            } catch (Exception ignored) {
            }
        }
        return m;
    }

    /** This box's addresses, best first: Wi-Fi/Ethernet, then others such as Tailscale. */
    static List<String> localIps() {
        List<String> lan = new ArrayList<>(), other = new ArrayList<>();
        try {
            for (NetworkInterface ni : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!ni.isUp() || ni.isLoopback()) continue;
                for (InetAddress a : Collections.list(ni.getInetAddresses())) {
                    if (!(a instanceof Inet4Address)) continue;
                    String n = ni.getName();
                    (n.startsWith("wlan") || n.startsWith("eth") ? lan : other).add(a.getHostAddress());
                }
            }
        } catch (Exception ignored) {
        }
        lan.addAll(other);
        return lan;
    }
}
