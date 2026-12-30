# Isac for Galaxy Watch

An agent-watch assistant for round Wear OS watches, built for a Galaxy Watch4 (SM-R870, Wear OS 6). It is a fan project inspired by the field AI in a well-known game. It ships no game assets: the voice is the watch's own text-to-speech unless you add clips yourself.

Two APKs:

| APK | What it is |
|---|---|
| `isac-watch.apk` (`com.chobakk.isac`) | The assistant: ring screen, voice commands, spoken alerts, haptics, status tile |
| `isac-watchface.apk` (`com.chobakk.isac.watchface`) | "ISAC Agent" watch face (Watch Face Format): battery ring, steps arc, heart rate, time |

## What Isac does

- **Talk to it.** Tap the middle of the ring (or set it as the assistant, below) and say a command: `scan`, `time`, `date`, `battery`, `heart rate`, `timer 5 minutes`, `alarm 7 30`, `open <app>`, `echo` (repeat last notification), `quiet mode` / `voice on`, `who are you`, `help`.
- **Pulse scan.** Tap the bottom of the ring or the tile's PULSE button: radar animation, haptic sweep, then a spoken report (time, power, heart rate; warns when power is low or heart rate is above 120).
- **Spoken alerts.** Notifications ("Incoming transmission. Telegram. Ali."), calls, battery low (15%) and critical (5%), charger connected, fully charged. Do Not Disturb keeps it to haptics.
- **Haptics.** One tap info, two taps warning, long buzz critical.
- **Ring color.** Amber normal, red alert, teal listening.
- **Settings.** Tap the top of the ring: voice, haptics, notification announcements, reading sender names, boot greeting, voice pitch and rate.

## Install

```sh
adb install isac-watch.apk
adb install isac-watchface.apk

# Let Isac hear notifications (Wear OS has no settings screen for this)
adb shell cmd notification allow_listener com.chobakk.isac/com.chobakk.isac.IsacListenerService

# Grant sensors and mic without tapping through prompts
adb shell pm grant com.chobakk.isac android.permission.RECORD_AUDIO
adb shell pm grant com.chobakk.isac android.permission.BODY_SENSORS
adb shell pm grant com.chobakk.isac android.permission.POST_NOTIFICATIONS
```

Then pick the **ISAC Agent** face (long-press the face, swipe to the end, +) and add the **ISAC status** tile.

## Make Isac the watch's assistant (no root)

Isac answers the system "assist" action. Try, in order:

```sh
# 1. Give Isac the assistant role
adb shell cmd role add-role-holder android.app.role.ASSISTANT com.chobakk.isac
adb shell cmd role get-role-holders android.app.role.ASSISTANT

# 2. On the watch: Settings > Advanced features > Customize keys >
#    Home key "Press and hold" or "Double press" > ISAC
```

If the key menu only offers Bixby, set **Double press** to open the ISAC app instead. Rooting is not needed for any of this.

To take Bixby out of the way without root (reversible), find its package and disable it:

```sh
adb shell pm list packages | grep -i bixby
adb shell pm disable-user --user 0 <package-from-the-list>
# undo: adb shell pm enable <package-from-the-list>
```

Voice commands need a speech recognizer on the watch (Google's or Samsung's). Keep the Google app or Samsung's speech service installed even if you disable Bixby or the Assistant.

## Add your own voice clips

Isac plays a recorded clip for an event when it finds one, and uses text-to-speech otherwise. Clips stay on your watch; don't commit them here.

```sh
adb shell mkdir -p /sdcard/Android/data/com.chobakk.isac/files/voice
adb push scan_complete.ogg /sdcard/Android/data/com.chobakk.isac/files/voice/
```

File names are the event key plus `.ogg`, `.mp3`, `.wav` or `.m4a`. Add `_2`, `_3` for variants picked at random (`message_2.ogg`).

| Key | When |
|---|---|
| `boot` | First launch and after a restart |
| `scan_complete` | End of a pulse scan (the report is spoken after it) |
| `message` | Notification (sender spoken after it) |
| `call` | Incoming call |
| `battery_low` / `battery_critical` | 15% / 5% |
| `charging` / `charged` | Charger connected / full |
| `heart_high` | Heart rate over 120 |
| `scan_start` | Start of a pulse scan (a tone if missing) |
| `identify` | "Who are you" |
| `echo` | "Echo" command: replays the last notification |
| `timer` / `alarm` | Timer or alarm set |
| `affirmative` / `unknown` / `error` | Command done / not understood / module missing |
| `voice_on` / `voice_off` | Quiet mode toggled |

## Build

GitHub Actions builds both APKs on every push to `isac-watch/` (`.github/workflows/isac-watch.yml`, artifact `isac-watch-apks`). Locally:

```sh
cd isac-watch
gradle assembleDebug   # Gradle 8.11, JDK 17, Android SDK 35
```

APKs are signed with the committed debug key `isac-debug.keystore`, so new builds install over old ones.
