# SnapIsle

**SnapIsle** is a lightweight, native Windows 10/11 desktop widgets suite with a **Smart Notch**, glass-inspired desktop widgets, and a built-in Control Center.

## Features
- **Smart Notch** — Dynamic top/side bezel pill with live audio visualizer, media controls, real-time volume & brightness sliders, Wi-Fi/Bluetooth quick toggles, countdown timer with notifications, and quick screenshot snipping.
- **Desktop Widgets** — Clock (12h/24h, Digital, Flip, Analog), Stackable Weather, Photo Slideshow, System Monitor (CPU/GPU/RAM/Wi-Fi/Disk), Music Player, Quick Notes (`Alt+N`), Screen Time tracker (with privacy opt-out & private-tab exclusion), Google Calendar, and Google Tasks.
- **Theme Studio** — Custom HSL glass tuning, corner radius, opacity, and full HSV custom hex color picker for borders and text.
- **Control Center** — Native Windows 11 Mica styling, 7-day Screen Time analytics, and one-click widget management.

## Download & Install (Windows 10 / 11)
1. Go to the **[Releases](../../releases/latest)** page and download the latest `SnapIsle-win-x64.zip`.
2. Extract the entire ZIP folder to a location on your PC (e.g., `Documents\SnapIsle`).
3. Double-click `WidgetsV3.exe` to launch SnapIsle.
   - *Note*: Because this is an independent unsigned app, Windows SmartScreen may show *"Windows protected your PC"* on first launch. Click **More info → Run anyway**.
4. Right-click the **SnapIsle** icon in your system tray anytime to open the Control Center, toggle Smart Notch, or quit.

## Building from Source
Requirements: Windows 10/11 and the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```powershell
git clone https://github.com/Manipulator-op/WidgetsV3.git
cd WidgetsV3
dotnet run
```

### Enabling Google Calendar, Tasks & Photos (Source Builds)
`google-credentials.json` is excluded from this repository for security. If you are building from source:
1. Create a **Desktop App** OAuth 2.0 Client ID in [Google Cloud Console](https://console.cloud.google.com/).
2. Enable the **Google Calendar API**, **Google Tasks API**, and **Google Photos Picker API**.
3. Save your downloaded OAuth credentials as `google-credentials.json` in the project root folder (next to `google-endpoints.json`).
4. Run `dotnet run` and sign in via **Control Center → Google**.
