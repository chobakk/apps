package com.chobakk.isac

import android.Manifest
import android.content.Context
import android.content.pm.PackageManager
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.os.Handler
import android.os.Looper

/** One-shot heart-rate read with a timeout. Calls back on the main thread with bpm or null. */
object Vitals {
    fun readHeartRate(ctx: Context, timeoutMs: Long = 12_000, cb: (Int?) -> Unit) {
        if (ctx.checkSelfPermission(Manifest.permission.BODY_SENSORS) != PackageManager.PERMISSION_GRANTED) {
            cb(null); return
        }
        val sm = ctx.getSystemService(Context.SENSOR_SERVICE) as? SensorManager
        val sensor = sm?.getDefaultSensor(Sensor.TYPE_HEART_RATE)
        if (sm == null || sensor == null) { cb(null); return }
        val main = Handler(Looper.getMainLooper())
        var done = false
        val listener = object : SensorEventListener {
            override fun onSensorChanged(e: SensorEvent) {
                val bpm = e.values.firstOrNull()?.toInt() ?: 0
                if (bpm > 30 && !done) {
                    done = true
                    sm.unregisterListener(this)
                    main.post { cb(bpm) }
                }
            }
            override fun onAccuracyChanged(s: Sensor?, a: Int) {}
        }
        sm.registerListener(listener, sensor, SensorManager.SENSOR_DELAY_FASTEST)
        main.postDelayed({
            if (!done) { done = true; sm.unregisterListener(listener); cb(null) }
        }, timeoutMs)
    }
}
