# v2rayNG for Galaxy Watch (Wear OS)

A watch-sized build of [v2rayNG](https://github.com/2dust/v2rayNG) 2.3.15 for round Wear OS watches. It was built and tested on a Galaxy Watch4 (SM-R870, Android 16, 32-bit `armeabi-v7a`).

<img src="screenshot.png" width="300" alt="Main screen on a Galaxy Watch4">

## What's different from stock v2rayNG

- **Proxy-only.** Wear OS has no VPN system service, so stock v2rayNG crashes when it asks for VPN permission (`VpnService.prepare`). This build always runs the core as a local proxy: SOCKS and HTTP both on `127.0.0.1:10808`.
- **Main screen for a round display.** It has a start/stop button, the status (tap it to test the connection), the selected server (tap it to jump to that server in the list) and the proxy address. Below those are round buttons for updating the subscription, testing all servers and opening settings, then a group switcher and the server list. All sizes are a share of the screen width, so the layout keeps its proportions at any display density.
- **The rotating bezel or crown scrolls the list.**
- **Opens on the group of the selected server.**
- **Separate app ID** `com.v2ray.ang.watch`, so it installs beside the stock app.
- Declares itself a standalone watch app (`android.hardware.type.watch` and `com.google.android.wearable.standalone`).

The core, subscriptions and config handling are unchanged.

## Install

Download the APK from [Releases](../../releases) and install it with adb:

```sh
adb install v2rayNG-watch_2.3.15_armeabi-v7a.apk
```

Add your subscription with a deep link (URL-encode the link first):

```sh
adb shell am start -a android.intent.action.VIEW -n com.v2ray.ang.watch/com.v2ray.ang.ui.UrlSchemeActivity -d "v2rayng://install-sub?url=<url-encoded-subscription-link>"
```

Then tap ↻ in the app to download the servers and ▶ to connect. Allow notifications when asked: the proxy runs as a foreground service.

Other apps use the proxy only if the watch's system proxy points at it:

```sh
adb shell settings put global http_proxy 127.0.0.1:10808   # on
adb shell settings put global http_proxy :0                # off
```

With the system proxy on, other apps have no internet while the v2rayNG proxy is stopped.

The APK is debug-signed.

## Build from source

`v2rayng-watch.patch` applies to upstream tag `2.3.15`:

```sh
git clone --branch 2.3.15 https://github.com/2dust/v2rayNG.git
cd v2rayNG
git apply ../v2rayng-watch.patch
```

Then follow upstream's build steps (`.github/workflows/build.yml`). Put `libv2ray.aar` from [AndroidLibXrayLite v26.10.31](https://github.com/2dust/AndroidLibXrayLite/releases/tag/v26.10.31) and the hev-socks5-tunnel libraries in `V2rayNG/app/libs/`, then build:

```sh
cd V2rayNG
./gradlew assemblePlaystoreDebug -PABI_FILTERS=armeabi-v7a
```

The patch adds the Aliyun mirror of Google's Maven repository to `settings.gradle.kts`, because `dl.google.com` was unreachable where this was built. You can drop that block if Google's servers work for you. It also pins `buildToolsVersion = "37.0.0"`.

## License

GPL-3.0, the same as upstream v2rayNG. See [LICENSE](LICENSE).
