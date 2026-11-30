package com.couchpad.tv;

import android.app.Activity;
import android.graphics.Color;
import android.os.Bundle;
import android.view.Gravity;
import android.view.View;
import android.webkit.WebView;
import android.widget.FrameLayout;
import android.widget.TextView;

/**
 * CouchPad's screen on the TV: starts the helper if needed, then shows the helper's status page
 * (QR code, address, PIN, connected phones).
 */
public class MainActivity extends Activity {
    private WebView web;
    private TextView msg;
    private volatile boolean starting;

    @Override
    protected void onCreate(Bundle state) {
        super.onCreate(state);
        FrameLayout root = new FrameLayout(this);
        root.setBackgroundColor(Color.rgb(11, 16, 32));
        web = new WebView(this);
        web.getSettings().setJavaScriptEnabled(true);
        web.setBackgroundColor(Color.rgb(11, 16, 32));
        web.setVisibility(View.INVISIBLE);
        root.addView(web, new FrameLayout.LayoutParams(-1, -1));
        msg = new TextView(this);
        msg.setTextColor(Color.WHITE);
        msg.setTextSize(24);
        msg.setGravity(Gravity.CENTER);
        msg.setPadding(120, 60, 120, 60);
        root.addView(msg, new FrameLayout.LayoutParams(-1, -1));
        setContentView(root);
    }

    @Override
    protected void onResume() {
        super.onResume();
        if (starting) return;
        starting = true;
        say("Starting CouchPad…");
        new Thread(() -> {
            try {
                Starter.ensure(this, () -> say("Allow CouchPad to start its helper:\n\nchoose Allow on the "
                        + "\"Allow USB debugging?\" box, with \"Always allow from this computer\" ticked, so it "
                        + "isn't asked again."));
                runOnUiThread(() -> {
                    msg.setVisibility(View.GONE);
                    web.setVisibility(View.VISIBLE);
                    web.loadUrl(Starter.url(this, "/tv/index.html"));
                    web.requestFocus();
                });
            } catch (Starter.Problem p) {
                say(p.getMessage());
            } catch (Exception e) {
                say("CouchPad couldn't start: " + e);
            } finally {
                starting = false;
            }
        }, "couchpad-start").start();
    }

    private void say(String text) {
        runOnUiThread(() -> {
            web.setVisibility(View.INVISIBLE);
            msg.setVisibility(View.VISIBLE);
            msg.setText(text);
        });
    }
}
