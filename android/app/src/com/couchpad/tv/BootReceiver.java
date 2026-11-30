package com.couchpad.tv;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.util.Log;

/** Starts the helper after the box boots, and restarts it with the new code after CouchPad updates. */
public class BootReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context context, Intent intent) {
        PendingResult result = goAsync();
        Context app = context.getApplicationContext();
        new Thread(() -> {
            try {
                // Right after boot the debugging service can take a moment to come up.
                for (int i = 0; i < 8; i++) {
                    try {
                        Starter.ensure(app, null);
                        Log.i("CouchPad", "helper running");
                        return;
                    } catch (Exception e) {
                        Log.w("CouchPad", "helper not started yet: " + e.getMessage());
                        Thread.sleep(5000);
                    }
                }
            } catch (InterruptedException ignored) {
            } finally {
                result.finish();
            }
        }, "couchpad-boot").start();
    }
}
