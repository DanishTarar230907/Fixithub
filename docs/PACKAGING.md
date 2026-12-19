# MAUI client packaging (Module 6)

## Prerequisites
| Need | Version / note |
|---|---|
| .NET SDK | 10.0.404 |
| MAUI workloads | `dotnet workload list` must show `maui-windows` and `android` (installed through Visual Studio 2026 "Mobile development with .NET") |
| Windows target | Windows 10 1809+ (SupportedOSPlatform 10.0.17763), build machine Windows 11 |
| Android target | Android SDK API 36 + JDK 17 (installed by the VS workload); min Android 5.0 (API 21) |
| Signing (Windows) | **None** needed for the *unpackaged* build used here (`WindowsPackageType=None`). A packaged MSIX needs a code-signing certificate trusted on the target PC. |
| Signing (Android) | The APK below is signed with the SDK **debug** key (fine for sideloading/testing). For a store/production APK create your own keystore and pass `-p:AndroidKeyStore=true -p:AndroidSigningKeyStore=... -p:AndroidSigningKeyAlias=... -p:AndroidSigningKeyPass=env:... -p:AndroidSigningStorePass=env:...`. Never commit the keystore. |

## Choose the API environment *before* building
The environment name is compiled in (`-p:FixItHubEnvironment=Development|Docker|Production`, default Debug→Development, Release→Production) and selects `MauiApp3/Config/appsettings.<env>.json`.
For a deployed build first replace `<your-app-name>` in `Config/appsettings.Production.json` with the Azure host. The builds shipped in `dist/` use **`Docker`** (`https://localhost:8443/`, Android emulator `https://10.0.2.2:8443/`) because no Azure endpoint exists yet.

## Commands
```powershell
# Windows (unpackaged, framework-dependent: the target PC needs the .NET 10 Desktop Runtime)
dotnet publish MauiApp3/MauiApp3.csproj -f net10.0-windows10.0.19041.0 -c Release -p:FixItHubEnvironment=Docker -p:WindowsPackageType=None -o dist/windows-x64
# Android APK
dotnet publish MauiApp3/MauiApp3.csproj -f net10.0-android -c Release -p:FixItHubEnvironment=Docker -p:AndroidPackageFormat=apk -o dist/android
```
Replace `Docker` with `Production` for the Azure build. (A self-contained `-r win-x64 --self-contained` publish fails on this SDK because the `Microsoft.NETCore.App.Runtime.Mono.win-x64` 10.0.15 pack is not on nuget.org.)

## Install and launch
* **Windows:** unzip `dist/FixItHub-windows-x64-Docker-Release.zip` and run `MauiApp3.exe`. Requires the .NET 10 Desktop Runtime. Trust the API certificate first (`scripts/new-dev-cert.ps1`) for the Docker build.
* **Android emulator/device:** `adb install -r dist/FixItHub-android-Docker-Release-debugsigned.apk`; install `certs/fixithub.cer` as a CA certificate and add a network-security config (below) for the self-signed local certificate. A Production build against Azure uses a public CA certificate and needs no extra steps.
```xml
<!-- Platforms/Android/Resources/xml/network_security_config.xml, referenced by android:networkSecurityConfig; DEBUG/lab use only -->
<network-security-config><base-config><trust-anchors><certificates src="system"/><certificates src="user"/></trust-anchors></base-config></network-security-config>
```
Permissions: `INTERNET` and `ACCESS_NETWORK_STATE` (connectivity detection) – both already declared by the MAUI template. No camera/storage/location permissions are used.

## Platform limitations
* Windows build is **unpackaged** (no Start-menu/MSIX installation, no auto-update).
* `SecureStorage` on unpackaged Windows uses DPAPI; on Android the Keystore. Tokens do not roam between devices.
* Android: `libe_sqlite3.so` is not 16 KB-page aligned (build warning XA0141, upstream `SQLitePCLRaw` 2.1.2); fine on current devices, relevant for Android 16 Play-store targets.
* iOS/Mac Catalyst targets exist in the csproj but were not built (need a Mac).

## Build record (what actually happened)
| Target | Build | Install / launch | Evidence |
|---|---|---|---|
| Windows x64 Release (unpackaged, env=Docker) | ✅ succeeded 2026-12-13 | ✅ launched on Windows 11 (build 26300): process stayed up, responded, window title "MauiApp3". UI interaction **not** screen-captured | `dist/FixItHub-windows-x64-Docker-Release.zip` (64.5 MB) |
| Android APK Release (env=Docker) | ✅ succeeded (35 MB `…-Signed.apk`, debug-key signed) | ❌ **not installed** – no emulator/device used in this session | `dist/FixItHub-android-Docker-Release-debugsigned.apk` (33.4 MB) |
Both are *builds*; only the Windows one was *launched*. Neither points at an Azure endpoint yet.
