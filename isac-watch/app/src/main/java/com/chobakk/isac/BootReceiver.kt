package com.chobakk.isac

import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.service.notification.NotificationListenerService

class BootReceiver : BroadcastReceiver() {
    override fun onReceive(ctx: Context, intent: Intent) {
        if (intent.action != Intent.ACTION_BOOT_COMPLETED) return
        try {
            NotificationListenerService.requestRebind(ComponentName(ctx, IsacListenerService::class.java))
        } catch (_: Exception) { }
        if (Isac.flag(ctx, Isac.P_GREET)) {
            Haptics.scan(ctx)
            // The TTS engine needs a few seconds after boot; Voice queues until it is ready.
            Voice.get(ctx).say("boot")
        }
    }
}
