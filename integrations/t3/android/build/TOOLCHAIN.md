# TOOLCHAIN — reproducible Android toolchain setup for this host (Windows x64)

Card **N0 / Runbook N**: "Record the lockfile, supported Node/Android SDK/JDK and native build
command from the pin." This file records what was **actually installed on this host during this
attempt** and the exact commands for the remaining pending steps.

**Drive-F rule:** every tool, SDK package, cache and download lives under `F:\Tools\` — nothing
on `C:` (outside the user profile's unavoidable app data). Gradle caches must also be redirected
(`GRADLE_USER_HOME`) because the first Gradle build would otherwise write GBs to `C:`.

## 1. Installed in this attempt (verified)

### 1.1 JDK — Eclipse Temurin 17 (matches upstream CI)

- **Why 17:** `.github/workflows/mobile-dev-client.yml` builds the Android dev client with
  `distribution: temurin, java-version: 17`. (JDK 21 is additionally needed only to run the
  Robolectric tests of `t3-agent-notifications` — not required to build the APK.)
- **Download URL:**
  `https://api.adoptium.net/v3/binary/latest/17/ga/windows/x64/jdk/hotspot/normal/eclipse`
  (redirect API; resolves to the current GA, here
  `https://github.com/adoptium/temurin17-binaries/releases/download/jdk-17.0.21.1%2B2/OpenJDK17U-jdk_x64_windows_hotspot_17.0.21.1_2.zip`)
- **SHA-256 (published by Adoptium metadata API):**
  `eafba0944f777abdc74d5aad16049c9b5a1275b6ce99e2939ba9f7f3e6f08c87`
- **SHA-256 (this download, `certutil -hashfile ... SHA256`):** identical — **verified**.
- **Installed to:** `F:\Tools\jdk\jdk-17.0.21.1+2`
- **Verified working:** `java -version` → `openjdk version "17.0.21.1" 2026-11-17,
  Temurin-17.0.21.1+2`.

Install command (reproducible):

```bat
curl.exe -sL -o F:\Tools\downloads\N0-01\temurin17-win-x64.zip "https://api.adoptium.net/v3/binary/latest/17/ga/windows/x64/jdk/hotspot/normal/eclipse"
certutil -hashfile F:\Tools\downloads\N0-01\temurin17-win-x64.zip SHA256   &rem must equal eafba094...c87 (re-check Adoptium metadata if the GA moves)
powershell -NoProfile -Command "Expand-Archive F:\Tools\downloads\N0-01\temurin17-win-x64.zip -DestinationPath F:\Tools\jdk"
```

### 1.2 Android SDK commandline-tools 19.0

- **Download URL:**
  `https://dl.google.com/android/repository/commandlinetools-win-13114758_latest.zip`
  (143,040,480 bytes; pinned revision id `13114758` so the digest below stays meaningful).
- **SHA-256 (this download):** `98b565cb657b012dae6794cefc0f66ae1efb4690c699b78a614b4a6a3505b003`.
  Google no longer publishes a checksum for the commandline-tools zip on
  developer.android.com/studio (checked at this attempt); the trust anchor is the HTTPS
  `dl.google.com` origin and the pinned revision URL. Recorded here so any re-download can be
  compared byte-for-byte.
- **Installed to:** `F:\Tools\android-sdk\cmdline-tools\latest` (requires the nested
  `cmdline-tools\latest` layout or sdkmanager mislocates packages).
- **Verified working:** `sdkmanager --version` → `19.0`.

### 1.3 SDK packages installed via sdkmanager (licenses accepted)

```
build-tools;36.0.0   | 36.0.0  | build-tools\36.0.0
platform-tools       | 37.0.3  | platform-tools            (adb 1.0.41 / 37.0.3-16887417)
platforms;android-36 | 2       | platforms\android-36
```

Commands (reproducible):

```bat
set "JAVA_HOME=F:\Tools\jdk\jdk-17.0.21.1+2"
set "PATH=%JAVA_HOME%\bin;F:\Tools\android-sdk\cmdline-tools\latest\bin;%PATH%"
powershell -NoProfile -Command "('y' + \"`r`n\") * 30 | & 'F:\Tools\android-sdk\cmdline-tools\latest\bin\sdkmanager.bat' --licenses"
sdkmanager --install "platform-tools" "platforms;android-36" "build-tools;36.0.0"
```

`platforms;android-36` + `build-tools;36.0.0` match the expected compile/target SDK of the Expo
SDK 58 template (confirm against the generated `android/build.gradle` at the first prebuild and
install any different exact version it names).

## 2. Environment variables (per shell, or setx for persistence)

```bat
setx JAVA_HOME "F:\Tools\jdk\jdk-17.0.21.1+2"
setx ANDROID_HOME "F:\Tools\android-sdk"
setx ANDROID_SDK_ROOT "F:\Tools\android-sdk"
setx GRADLE_USER_HOME "F:\Tools\gradle"          &rem keeps Gradle caches on F:
setx ANDROID_USER_HOME "F:\Tools\android-sdk\.android"  &rem keeps AVD/adb state on F:
rem add to PATH: %ANDROID_HOME%\platform-tools;%ANDROID_HOME%\cmdline-tools\latest\bin;%JAVA_HOME%\bin
rem also point ANDROID_AVD_HOME (default under %USERPROFILE%\.android\avd) to F: if AVD disk use matters
```

`ANDROID_HOME`/`JAVA_HOME` are the two variables Expo/Gradle actually require; the rest keep
`C:` clean. When the first prebuild runs, record the exact Gradle wrapper, AGP, and NDK
versions it requests (see README.md §4) — Gradle installs the NDK on demand into
`%ANDROID_HOME%\ndk\<version>` unless pre-installed.

## 3. Pending (not attempted — time-box of this inventory card)

| Step | Exact commands | Why pending |
|---|---|---|
| NDK + CMake | `sdkmanager --install "ndk;<version-from-first-prebuild>" "cmake;<version-from-first-prebuild>"` — read the versions from the generated `android/build.gradle` / `android/app/build.gradle` after the first `expo prebuild --clean --platform android` | The versions materialize only at prebuild; upstream CI lets Gradle install the NDK on demand (~2+ GB) |
| Emulator + system image | `sdkmanager --install "emulator" "system-images;android-36;google_apis;x86_64"` (~1.6 GB) — commands and unblock criteria in [COLD-LAUNCH.md](COLD-LAUNCH.md) §1/§5 | Time-boxed out; also needs WHPX/Hyper-V acceleration check (`emulator -accel-check`) |
| Node 26.13.1 runtime | Download the official win-x64 zip (`https://nodejs.org/dist/v26.13.1/node-v26.13.1-win-x64.zip`) to `F:\Tools\node`, verify SHA-256 against `https://nodejs.org/dist/v26.13.1/SHASUMS256.txt`, then `pnpm@12.14.0` via `corepack`/`npm i -g pnpm@12.14.0` | The first Gradle build only needs JDK/SDK; the pnpm install of the mobile workspace (GBs, `patches/`, tarballs) belongs to the first build attempt (N1/F1), and this card's downloads were time-boxed |
| First Gradle build smoke | `set APP_VARIANT=production&& npx expo prebuild --clean --platform android && cd android && gradlew.bat assembleRelease` with the env from §2 | Requires the project overlay workspace (APP-IDENTITY.md §5) to exist; N0 is inventory/specification only per the card |

## 4. Verification snapshot (this host, this attempt)

```
java -version            -> openjdk 17.0.21.1, Temurin-17.0.21.1+2, mixed mode (F:\Tools\jdk\jdk-17.0.21.1+2)
sdkmanager --version     -> 19.0
sdkmanager --list_installed -> build-tools;36.0.0 | platform-tools 37.0.3 | platforms;android-36 rev 2
adb version              -> 1.0.41 (37.0.3-16887417), F:\Tools\android-sdk\platform-tools\adb.exe
```
