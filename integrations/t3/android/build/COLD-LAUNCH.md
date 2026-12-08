# COLD-LAUNCH — reproducible baseline cold-launch invocation (Android)

Card **N0 / Runbook N**: "Show a phone/emulator cold launch of the baseline native client and
record the reproducible invocation." This file is the recorded invocation. The device check
itself is **blocked** on this host for this attempt (§5).

"Baseline native client" = the upstream-pinned mobile client built from the verified pin
`9b6695525cfd2e4a44b29ac9d91ebf2dc7e9d0cb` with project identity applied
([APP-IDENTITY.md](APP-IDENTITY.md)) — before N1 UI work — in release mode so it runs with no
dev server ([SIGNING.md](SIGNING.md) §7).

## 1. Emulator variant (baseline proof)

```bat
rem one-time: tools per TOOLCHAIN.md (JAVA_HOME, ANDROID_HOME on F:)
set "JAVA_HOME=F:\Tools\jdk\jdk-17.0.21.1+2"
set "PATH=%JAVA_HOME%\bin;%ANDROID_HOME%\platform-tools;%ANDROID_HOME%\cmdline-tools\latest\bin;%PATH%"

rem one-time: system image (Google APIs x86_64 image for API 36) — ~1.6 GB download
sdkmanager --install "emulator" "platform-tools" "system-images;android-36;google_apis;x86_64"

rem one-time: create the AVD
avdmanager create avd --name ch-api36 --package "system-images;android-36;google_apis;x86_64" --device pixel_7

rem per run: boot cold and unlock
emulator -avd ch-api36 -no-snapshot-load
adb wait-for-device
adb shell input keyevent 82

rem install the signed baseline APK (universal or x86_64 artifact)
adb install -r app-release.apk

rem launch (cold: process is not running)
adb shell monkey -p com.frankensteinharness.mobile -c android.intent.category.LAUNCHER 1
rem equivalent explicit form once the launcher activity name is known from the build:
rem adb shell am start -n com.frankensteinharness.mobile/.MainActivity
```

What the cold launch of the baseline native client **proves** (Runbook N / M4-15 basis):

1. The pinned workspace builds a real, installable native client on this host (prebuild +
   Gradle + NDK chain works end to end with project identity).
2. The APK signature is valid and stable across reinstalls (`adb install -r` succeeds twice).
3. The app process starts, initializes its native modules (the journey-critical ones:
   expo-notifications/t3-agent-notifications, reanimated, screens, sqlite, secure-store,
   Clerk bootstrap) without a Metro connection — release bundle embedded.
4. The app reaches a first screen and the Android process persists in
   `adb shell dumpsys window | findstr /i "mCurrentFocus"` / `dumpsys activity processes`.
5. Deep links work: `adb shell am start -a android.intent.action.VIEW -d "customharness:///threads/x/y"`
   routes (scheme wiring proof for [NOTIFICATIONS.md](NOTIFICATIONS.md) §6).

**Process-death / relaunch check** (Runbook N: "Check process death/relaunch"):

```bat
adb shell am kill com.frankensteinharness.mobile      &rem kills the background process (not force-stop)
adb shell monkey -p com.frankensteinharness.mobile -c android.intent.category.LAUNCHER 1
rem expect: app relaunches to a restored (not first-run) UI state; notifications pause while dead
rem harder variant: adb shell am force-stop com.frankensteinharness.mobile, then relaunch;
rem per docs/user/mobile-notifications.md, force-stop pauses push delivery until next open.
```

## 2. Physical device variant

```bat
adb devices                                  &rem record the serial in the receipt
adb -s <serial> install -r app-release.apk   &rem arm64-v8a or universal artifact
adb -s <serial> shell monkey -p com.frankensteinharness.mobile -c android.intent.category.LAUNCHER 1
adb -s <serial> shell am kill com.frankensteinharness.mobile
```

Physical-device cellular journey (desktop tray → phone over cellular) is M4-15/E1 scope; N0
only needs install + cold launch + process-death/relaunch recorded on the device or emulator.

## 3. Dev-client variant (development build, optional companion proof)

The upstream dev client shape, adapted to project identity (dev variant package
`com.frankensteinharness.mobile.dev`, scheme `customharness-dev`):

```bat
set APP_VARIANT=development
set EXPO_NO_GIT_STATUS=1
npx expo prebuild --clean --platform android
npx expo run:android                              &rem builds, installs, starts Metro
rem later, Metro-only restart:
npx expo start --dev-client --scheme customharness-dev --lan
```

The dev client check (install dev client, start Metro, app loads the bundle) validates the
fast-refresh loop N1 needs; it is not the release baseline.

## 4. Recording template for the successful run

In the receipt, record: pin SHA, APK path + SHA-256 (`certutil -hashfile ... SHA256`),
versionName/versionCode, target device (`emulator -avd ch-api36` / serial), system image
(`system-images;android-36;google_apis;x86_64` revision from `sdkmanager --list_installed`),
launch command used, first foreground window line from `dumpsys window`, process-death command
used and relaunch observation, and any `adb logcat` crash lines if the first attempt fails.

## 5. Status — **blocked** for this attempt

| Blocked item | Exact unblock criteria |
|---|---|
| Emulator cold launch | Android emulator requires: (a) `sdkmanager --install "emulator" "system-images;android-36;google_apis;x86_64"` ≈ 1.6 GB download (time-boxed out of this attempt), (b) hardware acceleration on this host (Windows Hypervisor Platform / WHPX or AEHD enabled; verify with `emulator -accel-check`), (c) the built baseline APK from the first Gradle build (N1/F1 input, not in N0's inventory-only scope). When unblocked, run §1 and record per §4. |
| Physical device cold launch | A physical phone with **USB debugging enabled** (Settings → Developer options); connect and record its serial here: `<record device serial>`, then run §2. Android 7.0+ (minSdk 24) and Google Play services required for the notification-capable path. |
| Dev-client Metro check | Same toolchain as §1/§2 plus a reachable Metro port (LAN) from the device. |

Nothing in §1–§3 depends on live accounts or the relay — those live checks belong to P1/H1/E1.
