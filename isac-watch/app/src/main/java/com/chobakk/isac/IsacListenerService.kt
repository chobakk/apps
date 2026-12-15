package com.chobakk.isac

import android.app.Notification
import android.app.NotificationManager
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.BatteryManager
import android.service.notification.NotificationListenerService
import android.service.notification.StatusBarNotification
import androidx.wear.tiles.TileService

/**
 * Isac's always-on core. The system keeps a notification listener bound, so this service
 * announces notifications, calls and power events without a foreground service.
 */
class IsacListenerService : NotificationListenerService() {

    private var lastLevelBucket = -1 // 0: critical (<=5), 1: low (<=15), 2: ok
    private var lastPlugged: Boolean? = null
    private var announcedFull = false
    private val recent = HashMap<String, Long>()
    private var registered = false

    private val power = object : BroadcastReceiver() {
        override fun onReceive(ctx: Context, i: Intent) {
            when (i.action) {
                Intent.ACTION_POWER_CONNECTED -> {
                    Haptics.info(ctx); Voice.get(ctx).say("charging"); announcedFull = false
                }
                Intent.ACTION_POWER_DISCONNECTED -> Haptics.tick(ctx)
                Intent.ACTION_BATTERY_CHANGED -> onBattery(ctx, i)
            }
            requestTileUpdate(ctx)
        }
    }

    override fun onListenerConnected() {
        super.onListenerConnected()
        if (!registered) {
            val f = IntentFilter().apply {
                addAction(Intent.ACTION_POWER_CONNECTED)
                addAction(Intent.ACTION_POWER_DISCONNECTED)
                addAction(Intent.ACTION_BATTERY_CHANGED)
            }
            registerReceiver(power, f)
            registered = true
        }
    }

    override fun onListenerDisconnected() {
        if (registered) { try { unregisterReceiver(power) } catch (_: Exception) { }; registered = false }
        super.onListenerDisconnected()
    }

    private fun onBattery(ctx: Context, i: Intent) {
        val level = i.getIntExtra(BatteryManager.EXTRA_LEVEL, -1)
        val scale = i.getIntExtra(BatteryManager.EXTRA_SCALE, 100)
        if (level < 0 || scale <= 0) return
        val pct = level * 100 / scale
        val plugged = i.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0
        val bucket = when { pct <= 5 -> 0; pct <= 15 -> 1; else -> 2 }
        if (!plugged && lastLevelBucket != -1 && bucket < lastLevelBucket) {
            if (bucket == 0) { Haptics.critical(ctx); Voice.get(ctx).say("battery_critical") }
            else { Haptics.warn(ctx); Voice.get(ctx).say("battery_low", "$pct percent.") }
        }
        if (plugged && pct >= 100 && !announcedFull && lastPlugged == true) {
            announcedFull = true
            Haptics.info(ctx); Voice.get(ctx).say("charged")
        }
        lastLevelBucket = bucket
        lastPlugged = plugged
    }

    override fun onNotificationPosted(sbn: StatusBarNotification) {
        val ctx = applicationContext
        if (sbn.packageName == packageName) return
        val n = sbn.notification ?: return
        val isCall = n.category == Notification.CATEGORY_CALL
        if (!isCall) {
            if (!Isac.flag(ctx, Isac.P_NOTIFS)) return
            if (sbn.isOngoing || !sbn.isClearable) return
            if (n.flags and Notification.FLAG_GROUP_SUMMARY != 0) return
            if (n.flags and Notification.FLAG_ONLY_ALERT_ONCE != 0 && recent.containsKey(sbn.key)) return
        }
        // De-duplicate bursts (same notification updated several times).
        val now = System.currentTimeMillis()
        val last = recent[sbn.key]
        recent[sbn.key] = now
        if (recent.size > 200) recent.entries.removeIf { now - it.value > 600_000 }
        if (last != null && now - last < 4_000) return

        val extras = n.extras
        val title = extras?.getCharSequence(Notification.EXTRA_TITLE)?.toString()?.take(40)
        val appLabel = try {
            packageManager.getApplicationLabel(packageManager.getApplicationInfo(sbn.packageName, 0)).toString()
        } catch (_: Exception) { "" }

        val logged = listOf(appLabel, title).filter { !it.isNullOrBlank() }.distinct().joinToString(". ")
        if (logged.isNotBlank()) Isac.prefs(ctx).edit().putString(Isac.P_LAST, logged).apply()

        // Respect Do Not Disturb: haptics only.
        val quiet = currentInterruptionFilter > NotificationManager.INTERRUPTION_FILTER_ALL
        if (isCall) {
            Haptics.critical(ctx)
            if (!quiet) Voice.get(ctx).say("call", if (Isac.flag(ctx, Isac.P_DETAILS)) title else null)
        } else {
            Haptics.info(ctx)
            if (!quiet) {
                val detail = if (Isac.flag(ctx, Isac.P_DETAILS)) {
                    listOf(appLabel, title).filter { !it.isNullOrBlank() }.distinct().joinToString(". ")
                } else appLabel
                Voice.get(ctx).say("message", detail.ifBlank { null })
            }
        }
    }

    companion object {
        fun requestTileUpdate(ctx: Context) {
            try { TileService.getUpdater(ctx).requestUpdate(IsacTileService::class.java) } catch (_: Exception) { }
        }
    }
}
