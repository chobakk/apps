package com.chobakk.isac

import android.content.Context
import android.os.Build
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager

/** Patterned vibrations: one tap info, two taps warning, long buzz critical. */
object Haptics {
    private fun vibrator(ctx: Context): Vibrator? =
        if (Build.VERSION.SDK_INT >= 31) {
            (ctx.getSystemService(Context.VIBRATOR_MANAGER_SERVICE) as? VibratorManager)?.defaultVibrator
        } else {
            @Suppress("DEPRECATION")
            ctx.getSystemService(Context.VIBRATOR_SERVICE) as? Vibrator
        }

    private fun play(ctx: Context, timings: LongArray, amps: IntArray) {
        if (!Isac.flag(ctx, Isac.P_HAPTICS)) return
        val v = vibrator(ctx) ?: return
        if (!v.hasVibrator()) return
        v.vibrate(VibrationEffect.createWaveform(timings, amps, -1))
    }

    fun info(ctx: Context) = play(ctx, longArrayOf(0, 40), intArrayOf(0, 200))
    fun tick(ctx: Context) = play(ctx, longArrayOf(0, 15), intArrayOf(0, 120))
    fun warn(ctx: Context) = play(ctx, longArrayOf(0, 60, 90, 60), intArrayOf(0, 255, 0, 255))
    fun critical(ctx: Context) = play(ctx, longArrayOf(0, 450, 120, 120), intArrayOf(0, 255, 0, 255))
    fun scan(ctx: Context) = play(
        ctx,
        longArrayOf(0, 20, 180, 20, 180, 20, 180, 60),
        intArrayOf(0, 90, 0, 140, 0, 190, 0, 255),
    )
}
