package com.chobakk.isac

import android.Manifest
import android.app.Activity
import android.content.ComponentName
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.speech.RecognitionListener
import android.speech.RecognizerIntent
import android.speech.SpeechRecognizer
import android.view.MotionEvent
import android.view.WindowManager
import java.util.Calendar
import java.util.Locale

class MainActivity : Activity(), Commands.Ui {

    companion object {
        private const val REQ_PERMS = 1
        private const val REQ_SPEECH = 2
    }

    private lateinit var ring: RingView
    private lateinit var commands: Commands
    private val voice by lazy { Voice.get(this) }
    private val main = Handler(Looper.getMainLooper())
    private var recognizer: SpeechRecognizer? = null
    private var scanning = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        ring = RingView(this)
        setContentView(ring)
        commands = Commands(this, this)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)

        ring.setOnTouchListener { v, e ->
            if (e.action == MotionEvent.ACTION_UP) {
                val y = e.y / v.height
                when {
                    y > 0.82f -> startScan()
                    y < 0.16f -> startActivity(Intent(this, SettingsActivity::class.java))
                    else -> listen()
                }
            }
            true
        }
        ring.setOnLongClickListener { startActivity(Intent(this, SettingsActivity::class.java)); true }

        requestNeededPermissions()
        if (savedInstanceState == null) {
            val prefs = Isac.prefs(this)
            if (!prefs.getBoolean("greeted", false)) {
                prefs.edit().putBoolean("greeted", true).apply()
                show("ISAC ONLINE. TAP TO SPEAK. ▲ FOR PULSE.")
                Haptics.scan(this)
                voice.say("boot")
            }
            handleIntent(intent)
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleIntent(intent)
    }

    private fun handleIntent(i: Intent?) {
        val action = i?.action
        val extra = i?.getStringExtra(Isac.EXTRA_ACTION)
        when {
            extra == Isac.ACTION_SCAN -> main.postDelayed({ startScan() }, 300)
            extra == Isac.ACTION_LISTEN ||
                action == Intent.ACTION_ASSIST ||
                action == Intent.ACTION_VOICE_COMMAND ||
                action == Intent.ACTION_SEARCH_LONG_PRESS -> main.postDelayed({ listen() }, 300)
        }
    }

    override fun onResume() {
        super.onResume()
        refreshVitals()
        if (!listenerEnabled()) {
            ring.status = "LINK PENDING"
            if (ring.message.isEmpty()) ring.message = "GRANT NOTIFICATION ACCESS IN SETTINGS"
        }
    }

    override fun onDestroy() {
        recognizer?.destroy()
        super.onDestroy()
    }

    private fun refreshVitals() {
        val b = Isac.battery(this)
        ring.battery = b.percent
        ring.charging = b.charging
        ring.status = when {
            b.charging -> "CHARGING"
            b.percent <= 15 -> "LOW POWER"
            else -> "ONLINE"
        }
    }

    private fun listenerEnabled(): Boolean {
        val flat = Settings.Secure.getString(contentResolver, "enabled_notification_listeners") ?: return false
        return flat.contains(ComponentName(this, IsacListenerService::class.java).flattenToString())
    }

    private fun requestNeededPermissions() {
        val wanted = arrayOf(
            Manifest.permission.RECORD_AUDIO,
            Manifest.permission.BODY_SENSORS,
            Manifest.permission.POST_NOTIFICATIONS,
        ).filter { checkSelfPermission(it) != PackageManager.PERMISSION_GRANTED }
        if (wanted.isNotEmpty()) requestPermissions(wanted.toTypedArray(), REQ_PERMS)
    }

    // ---- Commands.Ui ----

    override fun show(text: String) {
        ring.message = text
        if (ring.mode != RingView.Mode.SCANNING) ring.mode = RingView.Mode.IDLE
        ring.invalidate()
    }

    override fun startScan() {
        if (scanning) return
        scanning = true
        voice.stop()
        ring.beginScan()
        ring.status = "SCANNING"
        ring.message = ""
        Haptics.scan(this)
        if (voice.hasClip("scan_start")) voice.say("scan_start") else voice.tone("info")
        val started = System.currentTimeMillis()
        Vitals.readHeartRate(this, 9_000) { bpm ->
            val wait = (2_200 - (System.currentTimeMillis() - started)).coerceAtLeast(0)
            main.postDelayed({ finishScan(bpm) }, wait)
        }
    }

    private fun finishScan(bpm: Int?) {
        scanning = false
        refreshVitals()
        ring.heart = bpm
        val b = Isac.battery(this)
        val c = Calendar.getInstance()
        val parts = ArrayList<String>()
        parts += "Time ${Isac.spokenTime(c.get(Calendar.HOUR_OF_DAY), c.get(Calendar.MINUTE))}."
        parts += "Power ${b.percent} percent."
        if (bpm != null) parts += "Heart rate $bpm."
        val alert = (b.percent <= 15 && !b.charging) || (bpm != null && bpm > 120)
        if (b.percent <= 15 && !b.charging) parts += "Power low."
        if (bpm != null && bpm > 120) parts += "Heart rate elevated."
        if (alert) {
            ring.mode = RingView.Mode.ALERT
            Haptics.warn(this)
            main.postDelayed({ if (ring.mode == RingView.Mode.ALERT) ring.mode = RingView.Mode.IDLE }, 4000)
        } else {
            ring.mode = RingView.Mode.IDLE
            Haptics.info(this)
        }
        val summary = parts.joinToString(" ")
        ring.message = summary.uppercase(Locale.US)
        voice.say("scan_complete", summary)
    }

    // ---- Speech ----

    private fun listen() {
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(arrayOf(Manifest.permission.RECORD_AUDIO), REQ_PERMS)
            return
        }
        voice.stop()
        Haptics.tick(this)
        if (SpeechRecognizer.isRecognitionAvailable(this)) {
            listenInline()
        } else {
            // Fall back to whatever speech activity the watch has (Samsung or Google).
            try {
                startActivityForResult(recognizerIntent(), REQ_SPEECH)
                ring.mode = RingView.Mode.LISTENING
            } catch (e: Exception) {
                show("VOICE MODULE UNAVAILABLE. TAP ▲ FOR PULSE.")
                voice.say("error")
            }
        }
    }

    private fun recognizerIntent() = Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
        .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
        .putExtra(RecognizerIntent.EXTRA_LANGUAGE, "en-US")
        .putExtra(RecognizerIntent.EXTRA_PROMPT, "ISAC listening")
        .putExtra(RecognizerIntent.EXTRA_MAX_RESULTS, 3)

    private fun listenInline() {
        recognizer?.destroy()
        val r = SpeechRecognizer.createSpeechRecognizer(this)
        recognizer = r
        r.setRecognitionListener(object : RecognitionListener {
            override fun onReadyForSpeech(params: Bundle?) {
                ring.mode = RingView.Mode.LISTENING
                ring.status = "LISTENING"
                ring.message = ""
                voice.tone("listen")
            }
            override fun onBeginningOfSpeech() {}
            override fun onRmsChanged(rmsdB: Float) { ring.level = ((rmsdB + 2f) / 12f).coerceIn(0f, 1f) }
            override fun onBufferReceived(buffer: ByteArray?) {}
            override fun onEndOfSpeech() { ring.mode = RingView.Mode.THINKING; ring.status = "PROCESSING" }
            override fun onError(error: Int) {
                refreshVitals()
                ring.mode = RingView.Mode.IDLE
                when (error) {
                    SpeechRecognizer.ERROR_NO_MATCH, SpeechRecognizer.ERROR_SPEECH_TIMEOUT -> show("NO INPUT DETECTED.")
                    SpeechRecognizer.ERROR_INSUFFICIENT_PERMISSIONS -> show("MICROPHONE ACCESS DENIED.")
                    SpeechRecognizer.ERROR_NETWORK, SpeechRecognizer.ERROR_NETWORK_TIMEOUT -> show("UPLINK LOST. VOICE NEEDS A CONNECTION.")
                    else -> {
                        // Inline recognizer failed: try the system speech screen instead.
                        try { startActivityForResult(recognizerIntent(), REQ_SPEECH) }
                        catch (e: Exception) { show("VOICE MODULE ERROR $error.") }
                    }
                }
            }
            override fun onResults(results: Bundle?) {
                refreshVitals()
                ring.mode = RingView.Mode.IDLE
                val text = results?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)?.firstOrNull()
                commands.handle(text ?: "")
            }
            override fun onPartialResults(partialResults: Bundle?) {
                partialResults?.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)?.firstOrNull()
                    ?.let { ring.message = it.uppercase(Locale.US) }
            }
            override fun onEvent(eventType: Int, params: Bundle?) {}
        })
        r.startListening(recognizerIntent().putExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, true))
    }

    @Deprecated("Activity result API is not available without AndroidX")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode == REQ_SPEECH) {
            refreshVitals()
            ring.mode = RingView.Mode.IDLE
            val text = data?.getStringArrayListExtra(RecognizerIntent.EXTRA_RESULTS)?.firstOrNull()
            if (resultCode == RESULT_OK && text != null) commands.handle(text) else show("NO INPUT DETECTED.")
        }
    }
}
