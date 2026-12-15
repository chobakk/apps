package com.chobakk.isac

import android.content.Context
import android.media.AudioAttributes
import android.media.MediaPlayer
import android.media.ToneGenerator
import android.media.AudioManager
import android.os.Handler
import android.os.Looper
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import android.util.Log
import java.io.File
import java.util.Locale

/**
 * Isac's voice. For every event it first looks for a recorded clip the user put on the watch
 * (Android/data/com.chobakk.isac/files/voice/<event>.ogg|mp3|wav|m4a, or <event>_2.ogg etc. for
 * variants picked at random). If there is none, it speaks the line with the watch's TTS engine,
 * tuned lower and flatter to sound like a field AI.
 */
class Voice private constructor(private val ctx: Context) : TextToSpeech.OnInitListener {

    companion object {
        private const val TAG = "IsacVoice"
        @Volatile private var instance: Voice? = null
        fun get(ctx: Context): Voice =
            instance ?: synchronized(this) { instance ?: Voice(ctx.applicationContext).also { instance = it } }

        const val MAX_CLIP_MS = 9_000L

        val EXTENSIONS = listOf("ogg", "mp3", "wav", "m4a", "opus", "aac")

        /** Event keys with the default spoken line. Clip file names use these keys. */
        val EVENTS: LinkedHashMap<String, String> = linkedMapOf(
            "boot" to "ISAC online. Systems nominal.",
            "listen" to "",
            "affirmative" to "Affirmative.",
            "unknown" to "Command not recognized.",
            "scan_start" to "",
            "identify" to "ISAC. Intelligent System Analytic Computer. Assigned to this agent.",
            "echo" to "Replaying last transmission.",
            "scan_complete" to "Scan complete.",
            "message" to "Incoming transmission.",
            "call" to "Incoming call.",
            "battery_low" to "Warning. Power reserves low.",
            "battery_critical" to "Critical. Power failing. Charge now.",
            "charging" to "External power connected.",
            "charged" to "Power fully restored.",
            "heart_high" to "Warning. Heart rate elevated.",
            "timer" to "Timer set.",
            "alarm" to "Alarm set.",
            "voice_off" to "Voice output disabled. Haptics only.",
            "voice_on" to "Voice output restored.",
            "error" to "Module unavailable.",
        )
    }

    private val main = Handler(Looper.getMainLooper())
    private var tts: TextToSpeech? = null
    private var ttsReady = false
    private val pending = ArrayList<String>()
    private var player: MediaPlayer? = null

    private val attrs: AudioAttributes = AudioAttributes.Builder()
        .setUsage(AudioAttributes.USAGE_ASSISTANT)
        .setContentType(AudioAttributes.CONTENT_TYPE_SPEECH)
        .build()

    init {
        initTts()
    }

    private fun initTts() {
        try {
            tts = TextToSpeech(ctx, this)
        } catch (e: Exception) {
            Log.w(TAG, "TTS unavailable", e)
        }
    }

    override fun onInit(status: Int) {
        val t = tts ?: return
        if (status != TextToSpeech.SUCCESS) {
            Log.w(TAG, "TTS init failed: $status")
            return
        }
        t.language = Locale.US
        val p = Isac.prefs(ctx)
        t.setPitch(p.getFloat(Isac.P_PITCH, 0.8f))
        t.setSpeechRate(p.getFloat(Isac.P_RATE, 1.05f))
        t.setAudioAttributes(attrs)
        // Prefer a male-sounding US voice when the engine offers one.
        try {
            t.voices?.filter { it.locale.language == "en" && !it.isNetworkConnectionRequired }
                ?.firstOrNull { it.name.contains("male", true) && !it.name.contains("female", true) }
                ?.let { t.voice = it }
        } catch (_: Exception) { }
        ttsReady = true
        val queued = ArrayList(pending)
        pending.clear()
        queued.forEach { speakText(it) }
    }

    fun voiceDir(): File = File(ctx.getExternalFilesDir(null), "voice").apply { mkdirs() }

    /** All clip files for an event key, e.g. scan_complete.ogg, scan_complete_2.mp3. */
    fun clipsFor(key: String): List<File> {
        val dir = voiceDir()
        val files = dir.listFiles() ?: return emptyList()
        return files.filter { f ->
            val base = f.nameWithoutExtension.lowercase()
            f.extension.lowercase() in EXTENSIONS &&
                (base == key || (base.startsWith(key + "_") && base.removePrefix(key + "_").all { it.isDigit() }))
        }
    }

    fun hasClip(key: String): Boolean = clipsFor(key).isNotEmpty()

    fun clipCount(): Int = voiceDir().listFiles()?.count { it.extension.lowercase() in EXTENSIONS } ?: 0

    /**
     * Announce an event. [detail] is spoken after the clip or line (for example the sender of a message).
     */
    fun say(key: String, detail: String? = null, line: String? = null) {
        if (!Isac.flag(ctx, Isac.P_VOICE)) return
        main.post {
            val clips = clipsFor(key)
            if (clips.isNotEmpty() && line == null) {
                playClip(clips.random()) { if (!detail.isNullOrBlank()) speakText(detail) }
            } else {
                val text = listOfNotNull(line ?: EVENTS[key]?.takeIf { it.isNotEmpty() }, detail)
                    .joinToString(" ")
                if (text.isNotBlank()) speakText(text)
            }
        }
    }

    /** Speak free text with TTS (used for answers). */
    fun speak(text: String) {
        if (!Isac.flag(ctx, Isac.P_VOICE)) return
        main.post { speakText(text) }
    }

    private fun speakText(text: String) {
        val t = tts
        if (t == null) { initTts(); pending.add(text); return }
        if (!ttsReady) { pending.add(text); return }
        t.speak(text, TextToSpeech.QUEUE_ADD, null, "isac-" + System.nanoTime())
    }

    private fun playClip(file: File, then: () -> Unit) {
        try {
            player?.release()
            player = MediaPlayer().apply {
                setAudioAttributes(attrs)
                setDataSource(file.absolutePath)
                setOnCompletionListener { it.release(); if (player === it) player = null; then() }
                setOnErrorListener { mp, _, _ -> mp.release(); if (player === mp) player = null; then(); true }
                prepare()
                start()
            }
            val p = player
            main.postDelayed({
                if (player === p && p != null) {
                    try { p.stop() } catch (_: Exception) { }
                    p.release(); player = null; then()
                }
            }, MAX_CLIP_MS)
        } catch (e: Exception) {
            Log.w(TAG, "Clip failed: $file", e)
            then()
        }
    }

    /** Short synthetic tones: info chirp, warning double pulse, alert. */
    fun tone(kind: String) {
        if (!Isac.flag(ctx, Isac.P_VOICE)) return
        try {
            val tg = ToneGenerator(AudioManager.STREAM_MUSIC, 70)
            val (t, ms) = when (kind) {
                "warn" -> ToneGenerator.TONE_PROP_BEEP2 to 300
                "alert" -> ToneGenerator.TONE_CDMA_HIGH_L to 500
                "listen" -> ToneGenerator.TONE_PROP_ACK to 150
                else -> ToneGenerator.TONE_PROP_BEEP to 150
            }
            tg.startTone(t, ms)
            main.postDelayed({ tg.release() }, ms + 200L)
        } catch (e: Exception) {
            Log.w(TAG, "tone failed", e)
        }
    }

    fun stop() {
        tts?.stop()
        player?.let { try { it.stop() } catch (_: Exception) { }; it.release() }
        player = null
    }

    fun applyTuning() {
        val p = Isac.prefs(ctx)
        tts?.setPitch(p.getFloat(Isac.P_PITCH, 0.8f))
        tts?.setSpeechRate(p.getFloat(Isac.P_RATE, 1.05f))
    }

    fun setListener(l: UtteranceProgressListener) { tts?.setOnUtteranceProgressListener(l) }
}
