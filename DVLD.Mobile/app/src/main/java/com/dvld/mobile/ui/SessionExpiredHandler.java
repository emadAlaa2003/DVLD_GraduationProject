package com.dvld.mobile.ui;

import android.app.Activity;
import android.content.Intent;
import com.dvld.mobile.MainActivity;
import com.dvld.mobile.chat.ChatRuntime;
import com.dvld.mobile.network.ApiClient;

/** Only authentication failures return to login; network/server errors keep Retry. */
public final class SessionExpiredHandler {
    private SessionExpiredHandler() { }

    public static void redirectToLogin(Activity activity) {
        if (activity.isFinishing() || activity.isDestroyed()) return;
        ApiClient.clearSession();
        ChatRuntime.get(activity.getApplicationContext()).onSessionExpired();
        Intent login = new Intent(activity, MainActivity.class)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TASK)
                .putExtra(MainActivity.EXTRA_SESSION_EXPIRED, true);
        activity.startActivity(login);
        activity.finish();
    }
}
