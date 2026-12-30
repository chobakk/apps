package com.chobakk.isac

import android.app.Activity
import android.content.ComponentName
import android.content.Intent
import android.os.Bundle
import android.provider.Settings
import android.view.Gravity
import android.view.View
import android.widget.Button
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView

/** Simple round-screen settings list. */
class SettingsActivity : Activity() {

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val pad = (resources.displayMetrics.widthPixels * 0.14f).toInt()
        val col = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(pad, pad / 2, pad, pad)
        }
        fun title(t: String) = TextView(this).apply {
            text = t; setTextColor(Isac.AMBER); textSize = 15f; gravity = Gravity.CENTER
            letterSpacing = 0.15f; setPadding(0, 16, 0, 8)
        }
        fun note(t: String) = TextView(this).apply {
            text = t; setTextColor(0xFFBBBBBB.toInt()); textSize = 11f; gravity = Gravity.CENTER
            setPadding(0, 4, 0, 8)
        }
        fun toggle(label: String, key: String) = Switch(this).apply {
            text = label; setTextColor(0xFFFFFFFF.toInt()); textSize = 13f
            isChecked = Isac.flag(this@SettingsActivity, key)
            setPadding(0, 10, 0, 10)
            setOnCheckedChangeListener { _, on -> Isac.prefs(this@SettingsActivity).edit().putBoolean(key, on).apply() }
        }
        fun button(label: String, onClick: () -> Unit) = Button(this).apply {
            text = label; setTextColor(0xFF000000.toInt()); setBackgroundColor(Isac.AMBER)
            setOnClickListener { onClick() }
            layoutParams = LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT)
                .apply { topMargin = 10 }
        }

        col.addView(title("ISAC SETTINGS"))
        col.addView(toggle("Voice", Isac.P_VOICE))
        col.addView(toggle("Haptics", Isac.P_HAPTICS))
        col.addView(toggle("Announce notifications", Isac.P_NOTIFS))
        col.addView(toggle("Read sender and title", Isac.P_DETAILS))
        col.addView(toggle("Greet after restart", Isac.P_GREET))

        col.addView(title("VOICE"))
        val pitch = TextView(this).apply { setTextColor(0xFFFFFFFF.toInt()); gravity = Gravity.CENTER }
        fun showPitch() {
            val p = Isac.prefs(this)
            pitch.text = String.format("Pitch %.2f · Rate %.2f", p.getFloat(Isac.P_PITCH, 0.8f), p.getFloat(Isac.P_RATE, 1.05f))
        }
        showPitch()
        col.addView(pitch)
        val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER }
        fun adj(label: String, key: String, def: Float, d: Float) = Button(this).apply {
            text = label; textSize = 11f
            setOnClickListener {
                val p = Isac.prefs(this@SettingsActivity)
                val v = (p.getFloat(key, def) + d).coerceIn(0.4f, 2.0f)
                p.edit().putFloat(key, v).apply()
                Voice.get(this@SettingsActivity).applyTuning()
                showPitch()
                Voice.get(this@SettingsActivity).say("boot")
            }
        }
        row.addView(adj("P−", Isac.P_PITCH, 0.8f, -0.05f))
        row.addView(adj("P+", Isac.P_PITCH, 0.8f, 0.05f))
        row.addView(adj("R−", Isac.P_RATE, 1.05f, -0.05f))
        row.addView(adj("R+", Isac.P_RATE, 1.05f, 0.05f))
        col.addView(row)
        col.addView(button("Test voice") { Voice.get(this).say("battery_low") })

        val voice = Voice.get(this)
        col.addView(note("${voice.clipCount()} recorded clips loaded.\nFolder: Android/data/$packageName/files/voice"))

        col.addView(title("LINK"))
        val enabled = (Settings.Secure.getString(contentResolver, "enabled_notification_listeners") ?: "")
            .contains(ComponentName(this, IsacListenerService::class.java).flattenToString())
        col.addView(note(if (enabled) "Notification link: ACTIVE" else "Notification link: OFF"))
        if (!enabled) {
            col.addView(button("Grant access") {
                try { startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)) }
                catch (e: Exception) { }
            })
            col.addView(note("If that screen doesn't open, run:\nadb shell cmd notification allow_listener $packageName/${IsacListenerService::class.java.name}"))
        }

        val scroll = ScrollView(this).apply {
            setBackgroundColor(0xFF000000.toInt())
            isVerticalScrollBarEnabled = false
            addView(col)
        }
        setContentView(scroll)
        scroll.requestFocus()
        scroll.isFocusableInTouchMode = true
        scroll.overScrollMode = View.OVER_SCROLL_NEVER
    }
}
