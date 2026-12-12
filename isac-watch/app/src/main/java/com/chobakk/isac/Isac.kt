package com.chobakk.isac

import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.SharedPreferences
import android.graphics.Color
import android.os.BatteryManager

/** Shared constants, preferences and small helpers. */
object Isac {
    const val AMBER = 0xFFFF8A00.toInt()
    const val AMBER_DIM = 0x4DFF8A00
    const val RED = 0xFFFF2A2A.toInt()
    const val TEAL = 0xFF00D1B2.toInt()
    const val WHITE = Color.WHITE

    const val EXTRA_ACTION = "action"
    const val ACTION_SCAN = "scan"
    const val ACTION_LISTEN = "listen"

    // Preference keys
    const val P_VOICE = "voice_enabled"
    const val P_NOTIFS = "announce_notifications"
    const val P_DETAILS = "read_details"
    const val P_HAPTICS = "haptics_enabled"
    const val P_GREET = "greet_on_boot"
    const val P_PITCH = "tts_pitch"
    const val P_RATE = "tts_rate"
    const val P_LAST = "last_transmission"

    fun prefs(ctx: Context): SharedPreferences =
        ctx.getSharedPreferences("isac", Context.MODE_PRIVATE)

    fun flag(ctx: Context, key: String, default: Boolean = true) = prefs(ctx).getBoolean(key, default)

    data class Battery(val percent: Int, val charging: Boolean)

    fun battery(ctx: Context): Battery {
        val i: Intent? = ctx.applicationContext.registerReceiver(null, IntentFilter(Intent.ACTION_BATTERY_CHANGED))
        val level = i?.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) ?: -1
        val scale = i?.getIntExtra(BatteryManager.EXTRA_SCALE, 100) ?: 100
        val status = i?.getIntExtra(BatteryManager.EXTRA_STATUS, -1) ?: -1
        val pct = if (level >= 0 && scale > 0) level * 100 / scale else 0
        val charging = status == BatteryManager.BATTERY_STATUS_CHARGING || status == BatteryManager.BATTERY_STATUS_FULL
        return Battery(pct, charging)
    }

    /** Numbers spoken the ISAC way: digits, no filler. */
    fun spokenTime(h: Int, m: Int): String =
        if (m == 0) "$h hundred hours" else String.format("%d %02d", h, m)
}
