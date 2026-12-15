package com.chobakk.isac

import android.content.Context
import android.graphics.Canvas
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Typeface
import android.text.Layout
import android.text.StaticLayout
import android.text.TextPaint
import android.view.View
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import kotlin.math.cos
import kotlin.math.min
import kotlin.math.sin

/**
 * The agent-watch face of the app: a segmented amber ring (battery), an inner scanner ring,
 * the time, a status word and Isac's last line.
 */
class RingView(ctx: Context) : View(ctx) {

    enum class Mode { IDLE, LISTENING, SCANNING, THINKING, ALERT }

    var mode = Mode.IDLE
        set(v) { field = v; invalidate() }
    var battery = 0
    var charging = false
    var heart: Int? = null
    var status = "ONLINE"
    var message = ""
    var level = 0f // live mic level 0..1 while listening

    private var phase = 0f
    private var scanStart = 0L

    private val ring = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeCap = Paint.Cap.BUTT }
    private val thin = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.FILL }
    private val timePaint = TextPaint(Paint.ANTI_ALIAS_FLAG).apply {
        typeface = Typeface.create("sans-serif-light", Typeface.NORMAL); textAlign = Paint.Align.CENTER
    }
    private val label = TextPaint(Paint.ANTI_ALIAS_FLAG).apply {
        typeface = Typeface.create("sans-serif-condensed", Typeface.BOLD); textAlign = Paint.Align.CENTER
        letterSpacing = 0.15f
    }
    private val msgPaint = TextPaint(Paint.ANTI_ALIAS_FLAG).apply {
        typeface = Typeface.create("sans-serif-condensed", Typeface.NORMAL)
        letterSpacing = 0.05f
    }
    private val fmt = SimpleDateFormat("HH:mm", Locale.US)
    private val rect = RectF()

    fun beginScan() { scanStart = System.currentTimeMillis(); mode = Mode.SCANNING }

    private fun accent(): Int = when (mode) {
        Mode.ALERT -> Isac.RED
        Mode.LISTENING -> Isac.TEAL
        else -> if (battery in 1..15 && !charging) Isac.RED else Isac.AMBER
    }

    override fun onDraw(c: Canvas) {
        val w = width.toFloat(); val h = height.toFloat()
        val cx = w / 2; val cy = h / 2
        val r = min(w, h) / 2
        val color = accent()
        c.drawColor(0xFF000000.toInt())

        // Outer segmented ring: 4 segments, the filled part shows battery.
        val stroke = r * 0.055f
        ring.strokeWidth = stroke
        val ro = r - stroke
        rect.set(cx - ro, cy - ro, cx + ro, cy + ro)
        val gap = 6f
        val segSweep = 90f - gap
        val filledDeg = 360f * battery / 100f
        for (i in 0 until 4) {
            val start = -90f + i * 90f + gap / 2
            ring.color = (color and 0x00FFFFFF) or 0x40000000
            c.drawArc(rect, start, segSweep, false, ring)
            val segFrom = i * 90f
            val segFill = (filledDeg - segFrom).coerceIn(0f, segSweep)
            if (segFill > 0) {
                ring.color = color
                c.drawArc(rect, start, segFill, false, ring)
            }
        }

        // Tick marks inside the ring.
        thin.color = (color and 0x00FFFFFF) or 0x80000000.toInt()
        thin.strokeWidth = r * 0.008f
        for (i in 0 until 60) {
            val a = Math.toRadians(i * 6.0 - 90)
            val r1 = ro - stroke * 1.1f
            val r2 = r1 - if (i % 5 == 0) r * 0.05f else r * 0.025f
            c.drawLine(cx + (r1 * cos(a)).toFloat(), cy + (r1 * sin(a)).toFloat(),
                cx + (r2 * cos(a)).toFloat(), cy + (r2 * sin(a)).toFloat(), thin)
        }

        // Inner scanner ring.
        val ri = r * 0.70f
        rect.set(cx - ri, cy - ri, cx + ri, cy + ri)
        thin.strokeWidth = r * 0.012f
        thin.color = (color and 0x00FFFFFF) or 0x55000000
        c.drawCircle(cx, cy, ri, thin)
        ring.strokeWidth = r * 0.03f
        ring.color = color
        when (mode) {
            Mode.SCANNING -> {
                // Radar sweep plus an expanding pulse wave.
                val t = ((System.currentTimeMillis() - scanStart) % 1600) / 1600f
                fill.color = (color and 0x00FFFFFF) or ((1f - t) * 90).toInt().shl(24)
                c.drawCircle(cx, cy, ri * t, fill)
                c.drawArc(rect, phase * 3f, 60f, false, ring)
            }
            Mode.LISTENING -> {
                val sweep = 40f + 280f * level.coerceIn(0f, 1f)
                c.drawArc(rect, -90f - sweep / 2, sweep, false, ring)
            }
            Mode.THINKING -> {
                c.drawArc(rect, phase * 4f, 90f, false, ring)
                c.drawArc(rect, phase * 4f + 180f, 90f, false, ring)
            }
            else -> {
                c.drawArc(rect, phase, 24f, false, ring)
                c.drawArc(rect, phase + 120f, 8f, false, ring)
                c.drawArc(rect, phase + 240f, 8f, false, ring)
            }
        }

        // Header and time.
        label.color = color
        label.textSize = r * 0.085f
        c.drawText("ISAC", cx, cy - r * 0.38f, label)

        timePaint.color = color
        timePaint.textSize = r * 0.34f
        c.drawText(fmt.format(Date()), cx, cy + r * 0.05f, timePaint)

        label.textSize = r * 0.075f
        c.drawText(status, cx, cy + r * 0.19f, label)

        // Vitals row.
        label.textSize = r * 0.065f
        label.color = (color and 0x00FFFFFF) or 0xB0000000.toInt()
        val hr = heart?.let { "♥ $it" } ?: "♥ --"
        c.drawText("$hr   ⚡ $battery%${if (charging) "+" else ""}", cx, cy - r * 0.24f, label)

        // Isac's last line, under the time.
        if (message.isNotEmpty()) {
            msgPaint.color = 0xFFFFFFFF.toInt()
            msgPaint.textSize = r * 0.07f
            val lw = (r * 1.1f).toInt()
            val layout = StaticLayout.Builder.obtain(message, 0, message.length, msgPaint, lw)
                .setAlignment(Layout.Alignment.ALIGN_CENTER).setMaxLines(3)
                .setEllipsize(android.text.TextUtils.TruncateAt.END).build()
            c.save()
            c.translate(cx - lw / 2f, cy + r * 0.27f)
            layout.draw(c)
            c.restore()
        }

        // Bottom hint.
        label.textSize = r * 0.06f
        label.color = (color and 0x00FFFFFF) or 0x99000000.toInt()
        c.drawText("▲ PULSE", cx, cy + r * 0.80f, label)

        phase = (phase + 2f) % 360f
        postInvalidateDelayed(if (mode == Mode.IDLE) 50 else 16)
    }
}
