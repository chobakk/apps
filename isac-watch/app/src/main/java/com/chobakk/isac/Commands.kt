package com.chobakk.isac

import android.content.Context
import android.content.Intent
import android.provider.AlarmClock
import java.util.Calendar
import java.util.Locale

/**
 * Isac's command brain: turns recognized speech into an action and a short reply.
 * Everything runs on the watch; no network or cloud model is used.
 */
class Commands(private val ctx: Context, private val ui: Ui) {

    interface Ui {
        fun startScan()
        fun show(text: String)
    }

    private val voice = Voice.get(ctx)

    private val numberWords = mapOf(
        "one" to 1, "two" to 2, "three" to 3, "four" to 4, "five" to 5, "six" to 6, "seven" to 7,
        "eight" to 8, "nine" to 9, "ten" to 10, "eleven" to 11, "twelve" to 12, "fifteen" to 15,
        "twenty" to 20, "thirty" to 30, "forty" to 40, "forty-five" to 45, "fifty" to 50, "sixty" to 60,
        "a" to 1, "an" to 1,
    )

    fun handle(raw: String) {
        val s = raw.lowercase(Locale.US).trim()
        when {
            s.isEmpty() -> reply("unknown")
            has(s, "scan", "pulse", "status", "report", "sitrep") -> ui.startScan()
            has(s, "heart", "vitals", "bpm") -> heart()
            has(s, "battery", "power", "charge") -> battery()
            has(s, "timer", "countdown") -> timer(s)
            has(s, "alarm", "wake me") -> alarm(s)
            has(s, "date", "what day", "today") -> date()
            has(s, "time", "clock") -> time()
            s.startsWith("open ") || s.startsWith("launch ") || s.startsWith("start ") || s.startsWith("run ") -> open(s)
            has(s, "quiet", "silent", "mute", "voice off", "stop talking") -> voiceOff()
            has(s, "unmute", "voice on", "speak again", "talk to me") -> voiceOn()
            has(s, "who are you", "identify", "your name") -> reply("identify")
            has(s, "echo", "replay", "repeat", "last message", "last notification") -> echo()
            has(s, "help", "what can you do", "commands") -> answer(
                "Commands: scan. time. date. battery. heart rate. timer. alarm. open app. echo. quiet mode."
            )
            has(s, "thank") -> answer("Acknowledged.")
            else -> {
                ui.show("UNKNOWN: \"$raw\"")
                Haptics.warn(ctx)
                voice.say("unknown")
            }
        }
    }

    private fun has(s: String, vararg words: String) = words.any { s.contains(it) }

    private fun answer(text: String) {
        ui.show(text.uppercase(Locale.US))
        Haptics.info(ctx)
        voice.speak(text)
    }

    private fun reply(key: String, detail: String? = null) {
        val line = listOfNotNull(Voice.EVENTS[key]?.takeIf { it.isNotEmpty() }, detail).joinToString(" ")
        ui.show(line.uppercase(Locale.US))
        Haptics.info(ctx)
        voice.say(key, detail)
    }

    private fun time() {
        val c = Calendar.getInstance()
        answer("Time. " + Isac.spokenTime(c.get(Calendar.HOUR_OF_DAY), c.get(Calendar.MINUTE)) + ".")
    }

    private fun date() {
        val c = Calendar.getInstance()
        val day = c.getDisplayName(Calendar.DAY_OF_WEEK, Calendar.LONG, Locale.US)
        val month = c.getDisplayName(Calendar.MONTH, Calendar.LONG, Locale.US)
        answer("$day. $month ${c.get(Calendar.DAY_OF_MONTH)}.")
    }

    private fun battery() {
        val b = Isac.battery(ctx)
        val state = if (b.charging) " External power connected." else ""
        answer("Power at ${b.percent} percent.$state")
    }

    private fun heart() {
        ui.show("READING VITALS…")
        Haptics.tick(ctx)
        Vitals.readHeartRate(ctx) { bpm ->
            if (bpm == null) answer("Vitals unavailable. Check sensor contact.")
            else if (bpm > 120) { Haptics.warn(ctx); answer("Heart rate $bpm. Elevated.") }
            else answer("Heart rate $bpm. Nominal.")
        }
    }

    /** First number in the phrase, digits or words. */
    private fun number(s: String): Int? {
        Regex("\\d+").find(s)?.let { return it.value.toInt() }
        val tokens = s.split(Regex("[\\s]+"))
        for (t in tokens) numberWords[t]?.let { return it }
        return null
    }

    private fun timer(s: String) {
        val n = number(s) ?: run { answer("Specify duration."); return }
        val secs = when {
            s.contains("hour") -> n * 3600
            s.contains("second") -> n
            else -> n * 60
        }
        val unit = when {
            s.contains("hour") -> if (n == 1) "hour" else "hours"
            s.contains("second") -> "seconds"
            else -> if (n == 1) "minute" else "minutes"
        }
        val i = Intent(AlarmClock.ACTION_SET_TIMER)
            .putExtra(AlarmClock.EXTRA_LENGTH, secs)
            .putExtra(AlarmClock.EXTRA_MESSAGE, "ISAC")
            .putExtra(AlarmClock.EXTRA_SKIP_UI, true)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        if (launch(i)) reply("timer", "$n $unit.") else answer("Timer module unavailable.")
    }

    private fun alarm(s: String) {
        val m = Regex("(\\d{1,2})(?:[:. ](\\d{2}))?").find(s)
        if (m == null) { answer("Specify alarm time."); return }
        var hour = m.groupValues[1].toInt()
        val minute = m.groupValues[2].takeIf { it.isNotEmpty() }?.toInt() ?: 0
        if ((s.contains("pm") || s.contains("p.m") || s.contains("evening") || s.contains("night")) && hour < 12) hour += 12
        if ((s.contains("am") || s.contains("a.m")) && hour == 12) hour = 0
        val i = Intent(AlarmClock.ACTION_SET_ALARM)
            .putExtra(AlarmClock.EXTRA_HOUR, hour % 24)
            .putExtra(AlarmClock.EXTRA_MINUTES, minute)
            .putExtra(AlarmClock.EXTRA_MESSAGE, "ISAC")
            .putExtra(AlarmClock.EXTRA_SKIP_UI, true)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        if (launch(i)) reply("alarm", String.format(Locale.US, "%02d %02d.", hour % 24, minute))
        else answer("Alarm module unavailable.")
    }

    private fun open(s: String) {
        val name = s.substringAfter(' ').trim()
        val pm = ctx.packageManager
        val apps = pm.queryIntentActivities(
            Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER), 0
        )
        val best = apps.map { it to it.loadLabel(pm).toString().lowercase(Locale.US) }
            .sortedBy { (_, label) ->
                when {
                    label == name -> 0
                    label.startsWith(name) -> 1
                    label.contains(name) -> 2
                    name.contains(label) -> 3
                    else -> 9
                }
            }
            .firstOrNull { (_, label) -> label == name || label.contains(name) || name.contains(label) }
        if (best == null) { answer("Application $name not found."); return }
        val info = best.first.activityInfo
        val i = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
            .setClassName(info.packageName, info.name)
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        if (launch(i)) reply("affirmative", "Opening ${best.second}.")
        else answer("Unable to open ${best.second}.")
    }

    private fun echo() {
        val last = Isac.prefs(ctx).getString(Isac.P_LAST, null)
        if (last.isNullOrBlank()) { answer("No transmissions logged."); return }
        reply("echo", last)
    }

    private fun voiceOff() {
        ui.show("VOICE OFF · HAPTICS ONLY")
        voice.say("voice_off")
        Isac.prefs(ctx).edit().putBoolean(Isac.P_VOICE, false).apply()
        Haptics.warn(ctx)
    }

    private fun voiceOn() {
        Isac.prefs(ctx).edit().putBoolean(Isac.P_VOICE, true).apply()
        reply("voice_on")
    }

    private fun launch(i: Intent): Boolean = try {
        ctx.startActivity(i); true
    } catch (e: Exception) { false }
}
