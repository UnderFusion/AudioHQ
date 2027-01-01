# Verifying AudioHQ

## Automated checks

From the repository root on Windows with the .NET 10 SDK installed, run

```powershell
dotnet test AudioHQ.sln -c Release
dotnet list AudioHQ.sln package --include-transitive --vulnerable
dotnet run --project src/AudioHQ.Cli -c Release --no-build -- --help
powershell -NoProfile -File tools/publish.ps1
```

The tests exercise the signal path with generated samples and use disposable
files for settings and update transactions. Release metadata tests supply their
own HTTP responses. The suite does not require active speakers or an account.

## Device and desktop checks

Use a test profile with quiet output levels. The master control changes the
Windows source volume. Record endpoint names, mix formats, preset and driver
versions with any failure. Inspect `audiohq.log` beside the executable.

| Scenario | Expected behavior |
| --- | --- |
| Start with no render device, then connect a USB DAC | The app stays open and can capture once an output becomes available. |
| Mirror one source to two outputs, unplug one | The other keeps playing. The missing strip keeps its gain, mute, EQ and ON intent. |
| Reconnect a device with a new endpoint ID | A unique name can match. Ambiguous names must stay offline. |
| Make a mirrored output the source | Its output stops. Moving the source away permits reactivation. |
| Change the Windows default repeatedly | Without a saved preference, only a stable default becomes the new source. A manually selected source remains preferred. |
| Toggle Follow the Windows default output | Turning it off pins the current device. Turning it on clears the preference, including after relaunch. |
| Temporarily lock the source in exclusive mode | The app reports the failure and recovers after the lock clears. |
| Sleep, then reconnect Bluetooth or HDMI late | The master addresses the live endpoint. Wanted outputs can recover without a manual restart. |
| Change latency during playback | Active outputs reopen. Disabled strips stay off. |
| Adjust volume in Windows while the app mixer is open | The displayed values follow Windows. Hiding the mixer stops session refresh. |
| Launch AudioHQ twice | The first copy comes to the front, also from the tray. Only one tray icon exists. |
| Apply a scene from the window, tray and hotkey | Every listed strip follows. An offline output joins later with the scene's settings. |
| Assign a hotkey another app uses | The row says so. The scene still works from the window and the tray. |
| Play the test click with output delay on | A higher delay moves that output later without a click or gap. Closing Options stops it. |
| Mirror stereo to 5.1 or mono, and surround to stereo | Sound plays from the expected speakers without a format error. |
| Drag an EQ knob and switch windows | Losing mouse capture ends the drag. |
| Drag each window by its header, then by every edge | An open hand shows over the header and closes while moving. Edges resize, header buttons still click, and the main window comes back at the same size after a restart. |
| Full screen from the header button, a double-click and Win+Up, with the app list open and closed | The mixer is enlarged and centred, drags follow the mouse, and the window returns to its old size. Hiding to the tray and back keeps it full screen. |
| Switch the header look with every window open | All of them change at once and the faders keep their height. |
| Right-click the tray icon, then click elsewhere; open it again and pick a scene | The dark menu opens at the pointer, closes on the outside click, and the ticked scene is the current mix. |
| Right-click a window header and a text box, and hover a button | All show dark menus and tooltips, none in the Windows look. |
| Enable close-to-tray, detach the mixer and restore | The previously visible windows return together. Exit ends the process. |

For a latency comparison, capture a common impulse at the source and mirrored
output with the same recording clock. Compare the sample offset and count
dropouts over multiple trials per preset. Test mixed 44.1/48 kHz devices and a
wireless source. Report startup delay separately from steady-state offset.
A processing benchmark or a preset value cannot establish acoustic latency.

## Release and recovery checks

1. Build with `tools/publish.ps1`. The script reads `Directory.Build.props`,
   checks the product version, verifies the single ZIP entry and prints SHA-256.
2. On an authorized release, use a stable tag `v<version>` and the unmodified
   `AudioHQ-<version>-win-x64-portable.zip`. The entry must be
   `AudioHQ-<version>-win-x64/AudioHQ.exe`. Check the digest in the
   [GitHub release metadata](https://docs.github.com/en/rest/releases/assets#get-a-release-asset)
   against the local ZIP hash.
3. In a disposable writable folder with an earlier updater-capable portable
   build, check for updates. Cancel once and verify uninterrupted mirroring.
   Confirm on a second attempt. Verify the same program path, new version,
   preserved settings, single tray icon and previous executable backup. What's new
   must open once by itself and mark the versions since the previous one.
4. Repeat without network connectivity and with a read-only installation
   folder. A failed check or download must leave the running version intact.
5. Update a source build the same way. The question must say that the release
   replaces it, and the next `start.bat` must start the built version again.
6. For manual recovery, exit the app and restore `AudioHQ.exe.bak`. If the
   preferences file was damaged, verify recovery from `settings.json.bak` in
   the profile before restoring a separate backup.
