<p align="center">
  <img src="docs/icon.png" width="64" height="64" alt="">
</p>
<h1 align="center">AudioHQ</h1>
<p align="center">
  <strong>Play the same Windows audio through speakers and headphones at once.</strong><br>
  Set the volume and EQ for each extra output independently.
</p>
<p align="center">
  <a href="https://github.com/UnderFusion/AudioHQ/releases/latest"><img src="https://img.shields.io/github/v/release/UnderFusion/AudioHQ?label=latest&color=22c55e" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-3b82f6" alt="Windows 10 and 11">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/UnderFusion/AudioHQ?color=64748b" alt="MIT license"></a>
</p>
<p align="center">
  <a href="https://github.com/UnderFusion/AudioHQ/releases/latest"><strong>Download for Windows x64</strong></a>
  &nbsp; &middot; &nbsp; <a href="CHANGELOG.md">What's new</a>
  &nbsp; &middot; &nbsp; <a href="https://github.com/UnderFusion/AudioHQ/issues/new">Report a problem</a>
</p>

![AudioHQ mixer sending speaker audio to headphones and a living room output, with per-app volumes on the left](docs/screenshot.png)

- **One source, many outputs.** Mirror your speakers to headphones, HDMI or a USB DAC at the same time.
- **A strip for each output.** Every device gets its own fader up to 150%, mute, level meter and EQ.
- **App volumes next to it.** Turn down a game or a call without leaving the mixer.
- **Whole mixes in one key press.** Save them as scenes and switch with a hotkey or from the tray.
- **Short delay.** About 26 ms measured on the 15 ms preset and 35 ms on the 30 ms preset, before your hardware adds its own.
- **Updates from inside the app.** Install a new version without visiting GitHub and read what changed.
- **Portable and free.** One file, no installer, no account.

## Play through a second device

1. **Download** the [latest portable ZIP](https://github.com/UnderFusion/AudioHQ/releases/latest) for Windows 10 or 11 (x64). Extract it to a writable folder and run `AudioHQ.exe`. The ZIP includes the .NET runtime.
2. **Choose the source.** Play something through your usual speakers. If **MASTER** shows a different device, open the gear in the top right and select your speakers under **source**.
3. **Turn on the copy.** Find your headphones in the mixer, or use **+** to add them. Start with the fader low, then click **OFF** to switch the strip **ON**. Repeat for any other outputs.

> [!TIP]
> **MASTER** changes the Windows volume of the source device. To turn down only the headphones, use their own fader. Double-click an output fader to reset it to 100%.

## Set up your mix

![Equalizer with six bands for the headphones, next to the Scenes window with saved mixes and their hotkeys](docs/eq-and-scenes.png)

| What you want to do | Where to find it |
| --- | --- |
| Keep two rooms at different levels | Set each output from 0 to 150%. Double-click its name to rename it, or drag the grip to reorder it. |
| Tune a pair of headphones | Click the sliders beside **EQ**. Choose 3 or 6 bands, adjust the width of each band with **Q**, then save a preset. Click **EQ** to hear the difference. |
| Send only bass to a shaker | Enable **Bass-only (low-pass)** in that output's EQ and choose a cutoff and slope. |
| Switch the whole mix at once | Open **Scenes** (the layers icon), name the current mix and save it. Apply it there, from the tray menu, or with a hotkey you choose. |
| Turn down one app | Open the left chevron for the Windows default device's app mixer. Pin, reorder or mute apps, or detach the panel. |
| See which outputs have signal | Watch the meter beside each fader. Turn meters off in **Options** if you prefer. |
| Line up speakers that echo | Enable **Delay individual outputs** in **Options**, play the test click and raise the delay of the output you hear first. |
| Switch a second output from the tray | Select the dot on its strip, then middle-click the tray icon. Startup and tray preferences are in **Options**. |

### Any window size

Drag any window edge and the faders and strips grow with it. The full-screen button
in the header, or a double-click on it, enlarges the whole mixer. Pick one of two header
looks under **Appearance** in **Options**.

![The same mixer in full screen, with taller faders and larger strips](docs/full-screen.png)

## Device changes and delay

Enable **Follow the Windows default output** in **Options** to switch sources when
the new default settles. Selecting a specific source pins it. If that device
disappears, AudioHQ can use a fallback and return when the preferred source is available.

Start with **Low (30 ms)**. Try **Ultra (15 ms)** on a stable wired setup, where
AudioHQ also uses the driver's short low-latency mode if it has one.
For crackling audio, try **Balanced (60 ms)** or **Safe (100 ms)**. Changing the
preset briefly reopens active outputs. Expect roughly 5 to 15 ms on top of the preset.
Bluetooth, drivers and hardware add their own delay. AudioHQ adjusts each output's
sample rate slightly to keep the delay from growing over time.

<details>
<summary><strong>A device disappeared or won't play</strong></summary>

AudioHQ remembers which outputs were on. After three quick retries it checks
a missing output every 30 seconds. If Windows assigns a new device ID, automatic
reconnection by name requires a unique match. Check for duplicate device names
and make sure the output isn't also the source.

If another app has exclusive control of the device, close that app or switch
it to shared mode. For a [bug report](https://github.com/UnderFusion/AudioHQ/issues/new),
include your AudioHQ version, the device types, latency preset and steps to
reproduce the issue. Review `audiohq.log` beside the executable for personal
information before sharing excerpts.

</details>

## Updates and settings

Open **Options**, then choose **Check for updates** under **About and updates**.
Automatic checks, at startup and every few hours, are off by default. Checks contact GitHub without sending audio,
device names or settings. When a new version is out, **Update** downloads it, checks
it and restarts AudioHQ after you confirm. Playback pauses during restart.
**What's new** lists the changes in every version, including one you have not installed yet.
It opens by itself after an update.

<p align="center">
  <img src="docs/whats-new.png" width="520" alt="What's new window after an update, with the latest changes open and older versions folded">
</p>

Upgrading from v0.5.37 or older, which has no update button? Exit AudioHQ from the tray,
extract the new ZIP and run the new `AudioHQ.exe`. Your preferences and EQ presets
live in `%APPDATA%\AudioHQ\settings.json` and carry over between builds.

<details>
<summary><strong>Package verification, backups and recovery</strong></summary>

AudioHQ checks the ZIP size, GitHub SHA-256 digest, archive contents and executable
version. The executable is unsigned. Verification relies on this project's GitHub
release. A build from source can update too; the release
replaces it until you build again.

The updater keeps `AudioHQ.exe.bak` and tries to roll back if the new version
fails to start, then starts the previous one again. For manual recovery, exit AudioHQ, rename the failed executable
and rename `AudioHQ.exe.bak` to `AudioHQ.exe`.

If the settings file is damaged, AudioHQ tries `settings.json.bak` before looking
for an older settings file beside the executable. Migration leaves the original intact.

</details>

## Build from source

AudioHQ uses C#, WPF and NAudio 2.3. On Windows with the
[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), run these
commands from the repository root.

```powershell
dotnet build AudioHQ.sln
dotnet test AudioHQ.sln
.\start.bat                            # Restart this checkout's Debug app
dotnet run --project src/AudioHQ.Cli   # Try a single output in the console
```

To build the self-contained Windows x64 ZIP in `release/`, run
`powershell -NoProfile -ExecutionPolicy Bypass -File tools/publish.ps1`.
The script takes the version from `Directory.Build.props`.

The [audio engine](src/AudioHQ.Core) captures one playback device via WASAPI
loopback. Each mirrored output has its own buffer, adaptive resampler, EQ, gain
and playback client. The [desktop app](src/AudioHQ.App) and [CLI](src/AudioHQ.Cli)
share that engine.

[Architecture](docs/ARCHITECTURE.md) &middot; [Project map](docs/PROJECT_MAP.md) &middot;
[Verification guide](docs/VERIFICATION.md) &middot; [MIT license](LICENSE)
