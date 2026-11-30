package com.couchpad.tv.helper;

import android.content.ClipData;
import android.content.Context;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.media.AudioManager;
import android.media.MediaMetadata;
import android.media.session.MediaController;
import android.media.session.MediaSession;
import android.media.session.PlaybackState;
import android.os.IBinder;
import android.os.SystemClock;
import android.util.Base64;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.InputStream;
import java.lang.reflect.Constructor;
import java.lang.reflect.Field;
import java.lang.reflect.Method;
import java.util.List;
import java.util.concurrent.TimeUnit;

/**
 * The box itself: media sessions, volume, clipboard, and shell commands. The helper isn't an app, so it
 * borrows the framework's system context (the same trick scrcpy uses) and calls services as "shell".
 */
final class Droid {
    private static final String SHELL = "com.android.shell";
    private Context ctx;
    private Object sessions;      // ISessionManager (MediaSessionManager needs app start-up hooks a helper lacks)
    private AudioManager audio;
    private Object clipboard;     // IClipboard

    Droid() {
        try {
            Class<?> at = Class.forName("android.app.ActivityThread");
            Constructor<?> c = at.getDeclaredConstructor();
            c.setAccessible(true);
            Object thread = c.newInstance();
            Field cur = at.getDeclaredField("sCurrentActivityThread");
            cur.setAccessible(true);
            cur.set(null, thread);
            Field sys = at.getDeclaredField("mSystemThread");
            sys.setAccessible(true);
            sys.setBoolean(thread, true);
            ctx = (Context) at.getDeclaredMethod("getSystemContext").invoke(thread);
            Class<?> sm = Class.forName("android.os.ServiceManager");
            IBinder b = (IBinder) sm.getMethod("getService", String.class).invoke(null, "media_session");
            sessions = Class.forName("android.media.session.ISessionManager$Stub").getMethod("asInterface", IBinder.class).invoke(null, b);
            audio = (AudioManager) ctx.getSystemService(Context.AUDIO_SERVICE);
        } catch (Throwable e) {
            Main.Log.e("No system context (remote panel off): " + e);
        }
        try {
            Class<?> sm = Class.forName("android.os.ServiceManager");
            IBinder b = (IBinder) sm.getMethod("getService", String.class).invoke(null, "clipboard");
            clipboard = Class.forName("android.content.IClipboard$Stub").getMethod("asInterface", IBinder.class).invoke(null, b);
        } catch (Throwable e) {
            Main.Log.e("No clipboard service: " + e);
        }
    }

    // ---------- shell ----------
    /** Runs a command as the shell user and returns its output (stdout + stderr), or null on failure. */
    static String sh(String... cmd) {
        try {
            Process p = new ProcessBuilder(cmd).redirectErrorStream(true).start();
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            try (InputStream in = p.getInputStream()) {
                byte[] buf = new byte[4096];
                int n;
                while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
            }
            if (!p.waitFor(10, TimeUnit.SECONDS)) p.destroy();
            return out.toString("UTF-8");
        } catch (Exception e) {
            Main.Log.e(String.join(" ", cmd) + ": " + e);
            return null;
        }
    }

    // ---------- media ----------
    private MediaController top() {
        if (sessions == null) return null;
        try {
            Object r = sessions.getClass().getMethod("getSessions", android.content.ComponentName.class, int.class)
                    .invoke(sessions, null, 0);
            if (!(r instanceof List)) r = r.getClass().getMethod("getList").invoke(r);   // ParceledListSlice on some versions
            MediaController best = null;
            for (Object token : (List<?>) r) {
                MediaController m = new MediaController(ctx, (MediaSession.Token) token);
                PlaybackState s = m.getPlaybackState();
                if (s != null && s.getState() == PlaybackState.STATE_PLAYING) return m;
                if (best == null) best = m;
            }
            return best;
        } catch (Throwable e) {
            Main.Log.e("media sessions: " + cause(e));
            sessions = null;   // no permission: stop asking
            return null;
        }
    }

    /** The remote panel's state: {vol, muted, title, artist, app, playing, pos, dur, hasSession}. */
    JSONObject media() throws Exception {
        JSONObject j = new JSONObject();
        int[] v = volume();
        j.put("vol", v[0]).put("muted", v[1] == 1).put("title", "").put("artist", "").put("app", "")
                .put("playing", false).put("pos", 0).put("dur", 0).put("hasSession", false);
        MediaController m = top();
        if (m == null) return j;
        MediaMetadata md = m.getMetadata();
        PlaybackState st = m.getPlaybackState();
        j.put("hasSession", true).put("app", label(m.getPackageName()));
        if (md != null) {
            String title = md.getString(MediaMetadata.METADATA_KEY_TITLE);
            if (title == null) title = md.getString(MediaMetadata.METADATA_KEY_DISPLAY_TITLE);
            String artist = md.getString(MediaMetadata.METADATA_KEY_ARTIST);
            if (artist == null) artist = md.getString(MediaMetadata.METADATA_KEY_DISPLAY_SUBTITLE);
            if (artist == null) artist = md.getString(MediaMetadata.METADATA_KEY_ALBUM_ARTIST);
            j.put("title", title == null ? "" : title).put("artist", artist == null ? "" : artist);
            long dur = md.getLong(MediaMetadata.METADATA_KEY_DURATION);
            if (dur > 0) j.put("dur", dur / 1000.0);
        }
        if (st != null) {
            boolean playing = st.getState() == PlaybackState.STATE_PLAYING;
            long pos = st.getPosition();
            if (playing && st.getLastPositionUpdateTime() > 0)
                pos += (long) ((SystemClock.elapsedRealtime() - st.getLastPositionUpdateTime()) * st.getPlaybackSpeed());
            j.put("playing", playing).put("pos", Math.max(0, pos) / 1000.0);
        }
        return j;
    }

    /** Album art of the current track as a data: URL ("" for none). */
    String art() {
        MediaController m = top();
        MediaMetadata md = m == null ? null : m.getMetadata();
        if (md == null) return "";
        Bitmap b = md.getBitmap(MediaMetadata.METADATA_KEY_ALBUM_ART);
        if (b == null) b = md.getBitmap(MediaMetadata.METADATA_KEY_ART);
        if (b == null) b = md.getBitmap(MediaMetadata.METADATA_KEY_DISPLAY_ICON);
        if (b == null) return "";
        int max = 600;
        if (b.getWidth() > max || b.getHeight() > max) {
            float s = Math.min(max / (float) b.getWidth(), max / (float) b.getHeight());
            b = Bitmap.createScaledBitmap(b, Math.round(b.getWidth() * s), Math.round(b.getHeight() * s), true);
        }
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        b.compress(Bitmap.CompressFormat.JPEG, 88, out);
        return "data:image/jpeg;base64," + Base64.encodeToString(out.toByteArray(), Base64.NO_WRAP);
    }

    /** play | next | prev | stop | fwd | back. Returns false when there's no media session to send it to. */
    boolean mediaCommand(String cmd) {
        MediaController m = top();
        if (m == null) return false;
        MediaController.TransportControls t = m.getTransportControls();
        PlaybackState st = m.getPlaybackState();
        switch (cmd) {
            case "play":
                if (st != null && st.getState() == PlaybackState.STATE_PLAYING) t.pause();
                else t.play();
                return true;
            case "next": t.skipToNext(); return true;
            case "prev": t.skipToPrevious(); return true;
            case "stop": t.stop(); return true;
            case "fwd":
            case "back":
                if (st == null) return true;
                long pos = st.getPosition();
                if (st.getState() == PlaybackState.STATE_PLAYING && st.getLastPositionUpdateTime() > 0)
                    pos += (long) ((SystemClock.elapsedRealtime() - st.getLastPositionUpdateTime()) * st.getPlaybackSpeed());
                t.seekTo(Math.max(0, pos + (cmd.equals("fwd") ? 10000 : -10000)));
                return true;
            default:
                return true;
        }
    }

    private String label(String pkg) {
        try {
            PackageManager pm = ctx.getPackageManager();
            return pm.getApplicationLabel(pm.getApplicationInfo(pkg, 0)).toString();
        } catch (Throwable e) {
            return pkg;
        }
    }

    // ---------- volume (media stream) ----------
    /** [percent 0-100, muted 0/1]. */
    int[] volume() {
        if (audio == null) return new int[]{0, 0};
        int max = Math.max(1, audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC));
        int cur = audio.getStreamVolume(AudioManager.STREAM_MUSIC);
        return new int[]{Math.round(cur * 100f / max), audio.isStreamMute(AudioManager.STREAM_MUSIC) ? 1 : 0};
    }

    void setVolume(int percent) {
        int max = audio == null ? 15 : Math.max(1, audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC));
        int index = Math.round(Math.max(0, Math.min(100, percent)) * max / 100f);
        // Changing volume checks the caller's package, so ask the shell's own command to do it.
        sh("cmd", "media_session", "volume", "--stream", "3", "--set", String.valueOf(index));
    }

    // ---------- clipboard ----------
    /** Calls an IClipboard method whatever its signature on this Android version: Strings get the shell's
     *  package name (then null for the attribution tag), ints get 0 (user 0, default device). */
    private Object clip(String name, Object first) throws Exception {
        for (Method m : clipboard.getClass().getMethods()) {
            if (!m.getName().equals(name)) continue;
            Class<?>[] types = m.getParameterTypes();
            Object[] args = new Object[types.length];
            int strings = 0, i = 0;
            if (first != null) args[i++] = first;
            for (; i < types.length; i++) {
                if (types[i] == String.class) args[i] = strings++ == 0 ? SHELL : null;
                else if (types[i] == int.class) args[i] = 0;
                else if (types[i] == boolean.class) args[i] = false;
            }
            return m.invoke(clipboard, args);
        }
        throw new NoSuchMethodException(name);
    }

    String getClipboard() {
        if (clipboard == null) return null;
        try {
            ClipData d = (ClipData) clip("getPrimaryClip", null);
            if (d == null || d.getItemCount() == 0) return "";
            CharSequence t = d.getItemAt(0).getText();
            return t == null ? "" : t.toString();
        } catch (Throwable e) {
            Main.Log.e("clipboard read: " + cause(e));
            clipboard = null;
            return null;
        }
    }

    boolean setClipboard(String text) {
        if (clipboard == null) return false;
        try {
            clip("setPrimaryClip", ClipData.newPlainText("CouchPad", text));
            return true;
        } catch (Throwable e) {
            Main.Log.e("clipboard write: " + cause(e));
            return false;
        }
    }

    static String cause(Throwable e) {
        while (e.getCause() != null) e = e.getCause();
        return e.toString();
    }
}
