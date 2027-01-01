# AudioHQ - Technical Architecture

> Keep this file truthful to the code. Update it in the same commit as any
> behavior change it describes (repository documentation convention).
> Last updated 2027-01-01.

## Solution layout

Four projects, strict dependency direction (UI never leaks into the engine):

```
AudioHQ.App (WPF, net10.0-windows) --.
                                      |--> AudioHQ.Core (net10.0, NAudio 2.3)
AudioHQ.Cli (console, net10.0)     --'
AudioHQ.Tests (xUnit, net10.0-windows) --> AudioHQ.Core + AudioHQ.App + AudioHQ.Cli
```

- **AudioHQ.Core** - audio engine. No WPF/WinForms references, ever.
- **AudioHQ.App** - WPF GUI, plain MVVM (hand-rolled `ViewModelBase` with
  `INotifyPropertyChanged`, no MVVM framework).
- **AudioHQ.Cli** - minimal console front end used to test `MirrorEngine`
  without the GUI.
- **AudioHQ.Tests** - focused xUnit safety-net tests for hardware-free logic:
  EQ settings/model behavior and settings serialization. It targets
  `net10.0-windows` because it references app view-model types from the WPF
  project.

Version is centralized in `Directory.Build.props` (every assembly inherits
it); `AudioHQ.Core.AppVersion` exposes it to both front ends. SDK analyzers are
enabled through the same file with project-local suppressions for WPF lifetime
and test naming/exception patterns.

## Signal flow (MirrorEngine - the GUI path)

```
source MMDevice (render endpoint)
   |  EventLoopbackCapture: event-driven WASAPI loopback, one ~10 ms period per wake-up
   v
MirrorEngine.OnDataAvailable          [capture thread, MMCSS "Pro Audio"]
   |  source level meter, then a lock-free walk over the published outputs
   v  per output:
OutputChannel.Write
   |  stall ceiling only: BufferedDuration > latency+200ms -> ClearBuffer
   v
BufferedWaveProvider (2 s capacity, DiscardOnBufferOverflow)
   |                                  [everything below: render thread]
   v
ChannelMapper                              only when the device has FEWER channels
   v
AdaptiveResampler + BacklogGate            capture rate -> device mix rate, start
   |                                       cushion, drift control, stale-audio skip
   v
EqualizerProvider                          per-channel graphic EQ (3/6 peaking
   |                                       biquads + optional low-pass cascade
   |                                       per audio channel); off = bypass
   v
VolumeSampleProvider                       GUI gain 0..1.5, mute = volume 0
   v
OutputLimiter                              ceiling -0.1 dB, feeds the strip's LevelMeter
   v
DelayLine                                  optional 0..500 ms, zero = bypass
   v
ChannelMapper                              only when the device has MORE channels
   v
MixFormatProvider                          the device's own mix format, incl. speaker mask
   v
LowLatencyPlayer (presets up to 15 ms) -> WasapiOut event-sync -> WasapiOut push
```

Key decisions:

- **Fan-out at the byte level.** One capture feeds N independent per-device
  pipelines; each `OutputChannel` owns its buffer, resampler, EQ, gain and player.
  A slow/failed device cannot stall the others (worst case it resyncs). The
  capture callback backs this up with a per-output `try/catch`: a channel that
  throws is logged once (`OutputChannel.NoteWriteFailure`) and skipped, so it
  cannot unwind the callback and cut audio to the rest.
- **Latency is a sum, not the preset.** What the listener gets is roughly the
  capture period (~10 ms), the backlog in front of the player and the buffer inside
  Windows (the preset). Measured by correlating the loopback of source and output:

  | Route | Preset | 0.5.39 | 0.5.40 |
  | --- | --- | --- | --- |
  | virtual cable -> USB adapter | 30 ms | 109 ms | 35 ms |
  | virtual cable -> USB adapter | 15 ms | 74 ms | 26 ms |

  Most of the gain is `EventLoopbackCapture`. NAudio's own loopback capture polls a
  100 ms buffer every 50 ms, so every output had to carry 50 ms lumps.
- **Backlog target (`BacklogGate`).** The target is one device pull plus 5 ms. A pull is
  the engine period (10 ms, or about 3 ms in low-latency mode), except in push mode,
  which can take its whole buffer. After any gap the gate plays silence until the
  target exists AND its margin has elapsed. The second condition matters for sources that
  deliver large packets: they meet the amount at once but run dry when the next packet is
  due. When an output still runs dry, and data returns within 250 ms, the target grows by
  5 ms (at most 60) for as long as that output stays open. A longer gap is a source with
  nothing to play and costs nothing, and neither does a gap in the first 0.5 s of playback,
  when the device is still filling its own queue. The capture buffer reports a short read
  (`ReadFully = false`) so the gate can see the gap; the resampler pads the player's side.
- **Drift compensation (`AdaptiveResampler`).** The capture clock and each output clock
  run independently. The resampler takes the minimum backlog of each 0.2 s window,
  smooths it, and steers the resample ratio (a P controller, capped at +/-0.5% -
  inaudible pitch) toward the target. It also performs the base rate conversion, so it
  always runs even when rates match.
- **Stale audio.** If the minimum of a whole window is 25 ms above the target, the
  surplus is skipped in one step. Judging the minimum keeps a bursty source from being
  mistaken for a stall. The writer clears the buffer only when the player has stopped
  pulling altogether. Timing corrections are logged at most every five seconds per output.
- **Low-latency mode (`LowLatencyPlayer`).** Presets up to 15 ms ask Windows for a short
  shared-mode engine period through `IAudioClient3`, which NAudio does not expose
  (`AudioClient3Interop`). The driver decides: many USB, HDMI and virtual devices offer
  only 10 ms, and then the regular event-driven player is used. One thread owns all COM
  objects of the stream from activation to release.
- **Channel mapping (`ChannelMapper`).** Mono, stereo, quad, 5.1 and 7.1 convert in both
  directions. Missing speakers fold into the nearest ones at -3 dB, the subwoofer channel
  is dropped, and stereo stays in the front pair of a surround device. The EQ and limiter
  run on the smaller channel count.
- **Limiter (`OutputLimiter`).** The fader reaches 150% and the EQ +12 dB, so peaks can
  exceed full scale. Gain drops instantly and recovers in about 120 ms, linked across
  channels, without look-ahead and so without added delay. Audio below the ceiling is
  bit-identical. NaN and infinity become silence.
- **Per-channel EQ (`EqualizerProvider`).** A bank of NAudio peaking-EQ biquad
  filters (one per band per audio channel) sits between resampling and gain.
  3-band (100 / 1k / 8k Hz) or 6-band (80 / 200 / 500 / 1.2k / 3k / 8k Hz).
  Faders are asymmetric: +12 dB boost, -36 dB cut (`EqBands.MaxBoostDb` /
  `MaxCutDb`), so a band can be taken nearly out of the mix. Each band also has a
  per-band Q (bell width, clamped to `EqBands.QMin..QMax`); `EqSettings.QValues`
  carries it, falling back to the band-count default (`Q3`/`Q6`) when unset.
  Optionally a "bass-only" low-pass runs after the bands: a cascade of
  `BiQuadFilter.LowPassFilter` stages (1 = 12 dB/oct, 2 = 24 dB/oct) at an
  adjustable cutoff (`LowPassMinHz..LowPassMaxHz`) - it passes the deep low end
  and rolls off everything above, the tool a bass shaker wants where a peaking
  bell could only dip. Disabled by default (pure pass-through). The UI
  reconfigures it live; `Configure` updates the existing filters' coefficients IN
  PLACE under a lock when the topology (band count, low-pass stages) is unchanged,
  so the delay-line state survives and dragging a fader never clicks; the bank is
  rebuilt only on a topology change, and all updates are atomic against the audio
  thread's `Read`. EQ state (enable, band count, gains, Q, low-pass) is persisted
  per channel in `settings.json`. The editor draws the response curve as a sum of
  per-band bells whose width follows Q, so it tracks both the gain faders and the
  Q knobs (the low-pass has its own numeric cutoff readout).
- **Player fallback (`OutputPlayer`).** Low-latency, event-driven, then push mode. Some
  drivers (notably NVIDIA HDMI in the past) reject event-driven shared mode.
- The GUI, CLI and single-output compatibility API use `MirrorEngine`.
  `StartMirror` opens a single route from fresh endpoint IDs. The engine
  refuses a target equal to the source. It applies the saved gain, mute
  and EQ before starting a player and publishing it to the capture thread.

## Threading model

- WASAPI capture delivers buffers on NAudio's capture thread.
  `MirrorEngine.OnDataAvailable` runs there and only does: read the outputs
  snapshot, one peak scan, `BufferedWaveProvider.AddSamples` per output. It takes NO lock and
  does no I/O - a UI-thread add/remove or a slow log write can never stall the
  capture callback. Keep this path allocation-light and fast.
- `MirrorEngine` serializes start, stop, add and remove through a lifecycle lock.
  Each capture has its own output snapshot and stopped state. The capture is
  published only after startup succeeds. A short publication lock prevents a
  stop during startup or activation from publishing a dead stream. The packet
  callback checks session identity and reads the volatile array without taking
  either engine lock. A removed output drops late packets.
- `AudioThread` registers the capture and low-latency render threads with MMCSS, so a busy
  CPU does not delay them. Level meters cross to the UI through one float (`LevelMeter`).
- The resampler gathers short input reads within a fixed budget. It keeps
  partial interleaved frames and zeroes any missing output tail. Nonzero
  offsets use reusable scratch space to protect earlier samples during upsampling.
  Disabled EQ bypasses the filter lock. Enabled EQ advances per-channel
  filter indices without division in the sample loop.
- Each `WasapiOut` runs its own render thread reading from the buffered
  provider chain.
- ViewModels touch the engine only from the UI thread (activate/deactivate,
  gain, mute, source/latency change).
- The engine raises two events back to the UI: `MirrorEngine.SourceLost`
  (capture died) and `OutputChannel.PlaybackStopped` (one output died -
  invalidated after sleep/resume, unplugged, disabled; `Dispose` unsubscribes
  first so intentional teardown never fires it). Both can arrive off the UI
  thread; `MixerViewModel.OnEngineSourceLost` and
  `ChannelLifecycleController.OnPlaybackStopped` marshal through the `Dispatcher` before
  touching view state.
- `UiDispatcher.Post` handles source loss, playback stop and power resume.
  Off-thread calls use `BeginInvoke`. Calls already on the dispatcher or in
  tests without a WPF application run inline. Endpoint notifications post
  to the dispatcher captured by `DeviceMonitor`.

## Device object lifetime (MMDevice ownership)

One rule, because a COM endpoint released twice is as bad as one never released:

- **Receiver owns, on success.** A class that is handed an `MMDevice` and keeps it
  (`OutputChannel`, `MirrorEngine`, `LoopbackMirror`) owns it and disposes it - but
  ownership transfers only once the constructor/`Start` SUCCEEDS. If construction
  throws, the device is still the caller's, and the caller disposes it
  (`ChannelActivationService.CleanUpFailedActivation`). Disposing on both sides would
  over-release the COM object.
- **Callers pass a fresh instance.** Never hand one of these a cached or shared
  device; see the Fresh MMDevice policy below.
- **Whoever drops it from a list disposes it.** `SourceDeviceSync` disposes every
  device it removes from `Sources` (and every duplicate it enumerates but does not
  keep). Dropping the reference alone holds the endpoint's COM handles until a GC
  that may never come. This is safe even if `SelectedSource` still points at it: a
  disposed `MMDevice` keeps answering `FriendlyName`/`ID`.
- **Short-lived snapshots dispose immediately.** `AppSessions.ForDefaultRender`
  disposes its device as soon as the snapshot is built, in a `finally`. The
  `AppSession` rows outlive it and keep working, because a session's
  `SimpleAudioVolume` holds a COM reference independent of the device - verified by
  measurement, see the per-app mixer section.
- **Teardown never throws.** Disposing a device that already went away can throw from
  the driver; every teardown path guards each step and logs what it swallowed
  (`MirrorEngine.Stop`, `OutputChannel.Dispose`, `LoopbackMirror.Dispose`).

The exception: the `MMDevice` instances in `Sources` are UI-only (combo box, master
volume) and are owned by that list, not by anything that opens an audio client.

The UI releases remaining list entries on shutdown. The single-output
compatibility class consumes the supplied snapshots on successful construction,
keeps their IDs and opens fresh clients on each start. The adapter in
`AudioEndpoint` releases the temporary mix-format client before opening a player.

## Device-loss recovery (watchdog, sleep/resume)

The capture source or any output can vanish mid-session (USB dongle unplugged,
device disabled, PC sleep invalidating WASAPI clients). Several mechanisms keep
the app alive and self-healing:

- **Fresh MMDevice policy.** A cached `MMDevice` can be invalidated by
  sleep/resume or unplug/replug even though the endpoint still enumerates fine
  (`AUDCLNT_E_DEVICE_INVALIDATED` on the old COM object). So nothing that opens
  an audio client ever reuses a cached instance: channels persist only the
  endpoint id and resolve a fresh device via `AudioDevices.FindRenderById` at
  every activation (the `OutputChannel` owns and disposes it), and
  `RestartEngine` does the same for the capture source (the engine owns it).
  The instances in `Sources` exist only for the UI (combo box, master volume).
  Ownership transfers on SUCCESS only: if the `OutputChannel` constructor throws
  it disposes just the audio client it created and leaves the device to the
  caller, which is what `ChannelActivationService.CleanUpFailedActivation` does.
  Disposing it on both sides would over-release the COM object.
- **Source event path.** `MirrorEngine` subscribes to `RecordingStopped`. An
  unsolicited stop (the handler is detached before an intentional `Stop`) means
  the source endpoint was invalidated: `IsCapturing` goes false and `SourceLost`
  fires. `MixerViewModel.HandleSourceLost` delegates to the recovery coordinator.
- **Output event path.** Each `OutputChannel` subscribes to its `WasapiOut`'s
  `PlaybackStopped`. An unsolicited stop raises `OutputChannel.PlaybackStopped`;
  `ChannelViewModel` detaches the dead output, shows `Reconnecting...` and leaves
  the ON intent set so the watchdog brings the channel back.
- **ON intent (`WantsActive`).** Each channel separates "the user wants this ON"
  (persisted as `ChannelDefinition.Active`) from "it is currently running". Only
  an explicit user toggle changes the intent; mechanical stops (device loss,
  engine restart, sleep, becoming the source) go through `Suspend()` and keep it.
  Every watchdog tick, `TryAutoReactivate` re-opens wanted-but-inactive channels
  whose device is available, with a small retry budget (3) so a persistently
  failing device is not hammered. After that, one probe is allowed every 30 s.
  Reappearance, resume and explicit user actions reset the budget.
- **Device events and watchdog.** `RenderEndpointWatcher` subscribes to
  [Windows endpoint notifications](https://learn.microsoft.com/en-us/windows/win32/api/mmdeviceapi/nn-mmdeviceapi-immnotificationclient).
  Its callbacks only post a hint. `DeviceMonitor` coalesces hints over 150 ms
  before refreshing on the WPF dispatcher. The 3 s health timer performs a
  safety scan on its first tick and then every fifth tick (15 s). If registration
  fails every tick scans. Reconciliation updates each strip's presence by ID. A
  channel also persists the endpoint's last known Windows friendly name separately
  from its editable label. If its id disappears and exactly one unclaimed active
  endpoint has that name, the channel adopts the replacement id and keeps all mixer
  state; ambiguous matches stay offline rather than routing to the wrong device.
  The watchdog then recovers if `!IsCapturing` **or** the source device id is no longer in the
  active list - covering the case where `RecordingStopped` is slow or never
  arrives. The whole tick is exception-guarded: a failing device can never turn
  the watchdog into a crash-dialog loop.
- **Resume recovery.** Two triggers, because `SystemEvents.PowerModeChanged` is
  documented-unreliable on Modern Standby: the `PowerModes.Resume` event, and a
  clock-jump fallback (a watchdog tick arriving > ~20 s late means the machine
  slept through timer time). `BeginResumeRecovery` then clears the unstartable-
  source list, hard-refreshes `Sources` (every cached instance replaced by a
  freshly enumerated one, `SelectedSource` re-pointed so the master strip talks
  to a live `AudioEndpointVolume`), restarts the engine and re-opens wanted
  channels. For ~10 further ticks (~30 s) the watchdog keeps resetting channel
  retry budgets so devices that come back staggered (TV over HDMI, Bluetooth)
  are picked up as they appear.

`MixerSourceRecoveryViewModel.Run` serializes recovery on the dispatcher.
`SourceDeviceSync` reads each snapshot once and retires unused handles.
`ChannelDeviceSync` reserves current endpoint IDs and the capture source
before looking up a unique unclaimed replacement by friendly name.

**Preferred and active sources.** `PreferredSourceId` persists the explicit
choice in `SourceDeviceId`. `SelectedSource` follows the live endpoint even
during fallback. `SourceRecoveryPolicy` tries the desired device, the last
working capture when switching, the system default and remaining active
endpoints. Each eligible ID is tried at most once per pass. `SourceCapture`
uses a fresh handle, retains exclusive-mode diagnostics and disposes any
handle rejected by the engine. A failed candidate is skipped for 30 s or
until an observed disconnect, manual retry or resume.

**Following Windows.** Selecting a source pins it. Checking Follow the Windows
default output clears the preference and requests the multimedia default.
Unchecking pins the current source. A default change observed during healthy
capture must persist for two watchdog ticks. Notification bursts cannot
advance that count. Actual device loss bypasses this stabilization period.

## UI model (AudioHQ.App)

- `App.xaml` merges the theme dictionaries, then `Resources/Tokens.xaml`
  (converters and coupled geometry), then the keyed control families under
  `Resources/Controls`.
  Keep resource keys stable because `MainWindow.xaml`, `EqWindow.xaml` and
  `OptionsWindow.xaml` reference them directly.
- `MainWindow.xaml` keeps the shell layout inline, but repeated strip markup is
  named: `AppMixerRowTemplate` renders app rows, `ChannelStripTemplate` renders
  output strips, and `MasterStripControl` owns the source master strip.
  `FaderScale` places the scale numbers and the 100% line by value, so they stay right
  at any fader height.
- **Window frame.** Every window derives from `AppWindow`, which uses `WindowChrome` to
  replace the Windows title bar with the header in `Controls/Windows.xaml`. The header is
  still a caption to Windows (`HTCAPTION`), so moving, snapping, shadow and rounded corners
  stay native. Right-clicking it opens our own menu; only Alt+Space shows the Windows one. That also means WPF gets no mouse input there: a button in the
  header must use the `HeaderButton` style to be clickable, and `AppWindow` answers
  `WM_SETCURSOR` itself to show the open hand. Dragged strips and app rows set the closed
  hand through `GiveFeedback`. The outer 6 px of a window are its resize edge,
  so no control may sit there. Only the main window (`IsPrimary`) minimizes and maximizes.
- **Header look.** `HeaderSeamless.xaml` and `HeaderRaised.xaml` define the same keys.
  `HeaderTheme` lays the raised one over the default when `MixerSettings.RaisedHeader` is set,
  so those keys must be read through `DynamicResource`.
- **Main-window size.** `MixerWindowSizer` keeps the window as wide as its strips until the
  user drags a side edge. From then on the width is the user's: strips share it between
  `Strip.MinWidth` and `Strip.MaxWidth`, and scroll below that. Dragging only the bottom edge
  keeps the automatic width. The app-mixer panel always adds its own width, which is why the
  saved width leaves it out. Faders take whatever height is left.
- **Full screen.** A maximized window enlarges the mixer instead of stretching it: `MixerZoom`
  sets a layout scale on `Board` so it looks `Main.FullViewHeight` tall (less when many strips
  need the width) and limits its width, which keeps panel and strips centred together. Code that
  mixes screen and element coordinates must go through `PointFromScreen` or `GetPosition`.
- `MixerViewModel` (root, `DataContext` of `MainWindow`):
  - `Sources` - all active render devices; picking one delegates to
    `MixerSourceRecoveryViewModel`, which restarts capture and updates channel
    source flags without changing the public binding surface.
  - `LatencyPresets` (15/30/60/100 ms). Changing the preset re-opens every
    active channel so the new buffer size takes effect.
  - `Status` (`MixerStatusViewModel`) - human-readable capture state, shown as a
    dismissable notification toast in `MainWindow` (X button ->
    `DismissStatusCommand`). `Status.IsError` carries the severity so the bubble colours itself:
    blue for informational notices (source switched/restored) and red for
    failures (e.g. source locked in exclusive mode `0x8889000A`, no device).
    Always set via the `SetStatus`/`ClearStatus` helpers so message and severity
    stay in sync (see "Source-loss recovery").
  - Save projection is centralized in `MixerSettingsProjection`: `MixerViewModel`
    still decides when to save, but the mapping from live UI state to
    `MixerSettings` is a small tested helper.
  - **Autosave.** `MarkDirty` (gain, EQ, rename, active) flags the edit and re-arms
    a 2 s `DispatcherTimer`; the timer fires once after the last change, so a fader
    drag writes once on release instead of per change notification. `FlushPendingSave`
    also runs on window `Deactivated`, on WPF `App.OnSessionEnding` and from
    `Dispose`. This matters because close-to-tray only hides the window, so `Dispose`
    never runs while the app sits in the tray - edits used to be lost on a forced
    shutdown. `SettingsFile` serializes UTF-8 directly to a unique sibling
    temporary file, flushes it to disk, then uses `File.Replace` or `Move`.
    Replacement keeps `settings.json.bak`. Loading tries the live file, then the
    backup and repairs the live file on successful recovery. The sanitizer
    handles null lists, duplicate keys and invalid channel or EQ values.
  - **Where settings live.** `SettingsLocation` resolves `settings.json` to
    `%APPDATA%\AudioHQ`. Settings are user data, not a build artifact: before 0.5.35
    the file sat next to the exe (`AppContext.BaseDirectory`), so retargeting
    net7.0 -> net10.0 renamed the output folder out from under it and the app came up
    with defaults, and cleaning `bin/` deleted the user's setup outright.
    `MixerSettings.Load` migrates a legacy file found beside the exe once, copying it
    across (the original is left in place, never deleted) and preferring the
    `%APPDATA%` copy from then on; if the copy fails it reads the old file where it
    lies rather than lose the setup. `Save` creates the directory on first run. Both
    directories on `SettingsLocation` are settable so tests redirect them to a scratch
    folder instead of the real user profile.
  - Tray/startup options are owned by `TrayOptions`
    (`MixerTrayOptionsViewModel`), which updates `MixerSettings`, saves changes,
    and synchronizes the Run-with-Windows registry entry.
- `MixerChannelCollectionViewModel` owns the curated output-channel list:
  building rows from persisted definitions, first-run seeding from available
  devices, add/remove/reorder commands, and the focused channel used by tray
  middle-click control. `MixerViewModel` still exposes the same `Channels`,
  `RemoveChannelCommand`, `FocusChannelCommand`, `FocusedChannel`,
  `AddChannel` and `MoveChannel` surface for existing XAML/code-behind bindings.
- `MixerMasterViewModel` owns the master strip rename state plus
  `AudioEndpointVolume` reads/writes for the selected source device. Master
  volume/mute are the real Windows volume and mute of the SOURCE device, NOT an
  in-app gain. Endpoint access is exception-guarded because cached devices can
  die between watchdog ticks.
- `MixerSourceRecoveryViewModel` owns source selection, preferred-source fallback,
  watchdog device refresh, unstartable-source retry suppression, source-lost
  handling and sleep/resume recovery. It keeps `PreferredSourceId` distinct from
  the live selected source so temporary fallbacks do not overwrite the user's
  saved source choice.
- `ChannelViewModel` (one per non-source device):
  - `IsActive` toggles mirroring. Live output creation is delegated to
    `ChannelActivationService`, which resolves a fresh `MMDevice`, calls
    `MirrorEngine.AddOutput` with gain/mute/EQ, wires playback-stop events,
    cleans up failed activation attempts, and maps COM errors to short status
    strings: `0x8889000A` in use (exclusive), `0x88890008` format not supported,
    `0x88890004` device unavailable.
  - `Gain` (0..1.5, shown as %) and `IsMuted` write through to the live channel. Both
    are persisted (`ChannelDefinition.Gain` / `.Muted`), so a channel muted at exit
    comes back muted and activation re-applies it. `Muted` is absent from settings
    written before it was persisted and defaults to unmuted.
  - `ChannelRetryBudget` limits watchdog auto-reactivation attempts for a
    persistently failing output. Resume recovery, fresh device appearance and
    explicit user toggles reset the budget; forced restart attempts bypass it.
- `PlaybackToolsViewModel` (`MixerViewModel.Tools`) owns the optional helpers:
  - **Level meters.** One 40 ms timer reads every `LevelMeter`, applies
    `MeterBallistics` (dB scale, instant rise, steady fall) and updates a
    `LevelMeterViewModel` per strip. It runs only while the main window is visible and
    the option is on. The master meter shows the captured signal, before the source's
    Windows volume. Strip meters show what the output plays, after gain and mute.
  - **Output delay.** Off by default. `ChannelDefinition.DelayMs` is kept while the option
    is off, but the live delay is then zero. The source device cannot be delayed, so an
    output can only be lined up with it by a lower latency.
  - **Test click.** `TestClick` plays on the SOURCE device and reaches the outputs through
    the mirror, so it carries the real delay of each one. It stops with the Options window.
- `GainToBrushConverter` - gain label coloring from the displayed (rounded) percent (UI only).

### Scenes

A scene is the mix without the hardware setup: master volume and mute, plus gain, mute,
EQ and ON intent per strip. It leaves out the source, the latency preset and output
delays. `SceneDefinition` stores the same `ChannelDefinition` snapshot the settings use.

- `SceneStore` (`MixerViewModel.Scenes`) is the only place that saves, applies, renames
  or deletes scenes. `ScenesWindow`, the tray submenu and the hotkeys all call it.
- `SceneApplier` matches strips by endpoint ID, then by a unique device name. Strips the
  scene does not mention stay as they are. Strips that end up off or muted are handled
  first, so nothing gets louder before something else gets quieter. Within a strip,
  stopping and muting come before the level and EQ, and unmuting after them. An offline
  strip only stores its intent and reconnects later.
- Editing a strip clears the active scene mark. Applying a scene does not count as an edit.
- `GlobalHotkeys` registers combinations on a message-only window, so they work from the
  tray. A combination owned by another app is shown on its row and the scene stays usable.
  Registration is suspended while a hotkey box has focus.

### Per-app mixer (slide-out panel)

A second, independent surface next to the mirror strips: the left slide-out panel
is the Windows volume mixer, in app. It is **orthogonal to the mirror engine** -
it touches per-application Windows volumes, not the capture/fan-out pipeline.

- **Engine side (`AudioHQ.Core`).** `AppSessions.ForDefaultRender()` takes a fresh
  snapshot of the WASAPI audio sessions on the default render endpoint
  (`MMDevice.AudioSessionManager.Sessions`), skipping expired ones, and wraps each
  in an `AppSession`. `AppSession` resolves a friendly name (exe `FileDescription`
  -> process name -> declared `DisplayName`), the exe path (for the icon), a stable
  `Key` (the session instance identifier, or `pid:<n>`) plus an app-level
  `AppKey` based on executable path/icon/name, and exposes the session's own
  `Volume` (0..1) and `Muted` via `SimpleAudioVolume`. Every COM access is
  guarded - a session can expire mid-call - so reads use fallback values and
  writes are no-ops on a dead session. The wrapper roots only its own
  `SimpleAudioVolume`: that COM reference is independent of the device and the
  enumerator, so `ForDefaultRender` disposes the `MMDevice` as soon as the snapshot
  is built and the rows keep reading AND writing per-app volume/mute afterwards.
  This was measured, not assumed - without that dispose the 2 s refresh leaked one
  handle per call (~1800/hour with the panel open) that GC never reclaimed. The
  snapshot API is synchronous. A bounded cache holds process metadata for 30 s
  keyed by PID and session instance. A separate bounded cache throttles failures.
- **UI side (`AudioHQ.App`).** `AppMixerViewModel` holds the rows
  (`AppSessionViewModel`) and an `IsExpanded`/`IsEmpty` state. `Refresh()` reconciles
  the live snapshot against the existing rows by `AppKey` (update in place / add /
  remove), grouping multiple sessions/processes from the same executable into one
  row so sliders do not rebuild or flicker. The filter/dedup/diff decisions are the
  pure `AppSessionReconciler`, generic over the `IAppSessionInfo` identity slice of
  `AppSession`, so the reconcile rules are unit tested against plain fakes. Opening the panel runs an immediate
  refresh and starts a 2 s `DispatcherTimer`. Closing, hiding or minimizing
  the host pauses it. Rows compare against their last displayed volume and mute,
  since old and new COM handles may represent the same live control.
  Duplicate saved keys are ignored. Up to 64 icon results are cached by path.
  `AppIcon` extracts a frozen `ImageSource` from the
  exe via `System.Drawing.Icon` + `Imaging.CreateBitmapSourceFromHIcon`; it returns null
  (neutral placeholder) for system sounds and unreadable/elevated apps. `AppPanelAnimator`
  animates the panel width 0 <-> `AppMixerPanelWidth` (244) and the matching open/closed
  margin tokens; the region binds to its own `AppMixerViewModel` (set in code-behind),
  separate from the window's `MixerViewModel`.
- **Row order (pin / drag).** `Apps` is the display order itself. Rows can be pinned
  (`PinCommand` -> `TogglePin`, which flips `AppSessionViewModel.IsPinned` and `Move`s the
  row to the pinned/unpinned boundary) and drag-reordered through
  `AppRowDragController`, which owns the ghost adorner, drop highlight and `MoveApp`
  call. Reordering is confined to a row's pin group so the pinned block stays on top.
  The pure ordering rules live in `AppMixerLayout`, which lets tests cover pinning,
  drag moves, saved-order replay and absent-row persistence without live WASAPI sessions.
  `Refresh` preserves this order - it updates rows in place by app key, drops ended
  rows, and restores newly-returned apps from the persisted app layout when present.
  `MixerSettings.AppMixerApps` stores app keys in display order with their pinned state,
  and keeps entries even while apps are absent so pin/order state comes back when a new
  session appears. `FluidMoveBehavior` (Microsoft.Xaml.Behaviors.Wpf) on the items
  `StackPanel` animates rows sliding to their new position on any reorder.
- **Docking.** The mixer header can move the existing `AppPanel` between the main
  window and an `AppMixerWindow`, so both modes share the same view model,
  rows, drag behavior and scroll state. While detached, the window header replaces the
  panel's own title row and holds the Attach button. The detached host follows the main window's
  left edge with the same 8 px child-window gap used by EQ placement. Its height follows
  the visible app rows up to the available work-area height. It opens fully expanded by
  default for up to 10 apps (and no farther than the work area). It derives that limit from
  the live app count and the list's desired height, because the list itself is stretched to
  the viewport. Its edges can make it shorter, or wider for long app names.
  Its X button hides rather than destroys it. Dock and attached expansion state persist
  separately in `MixerSettings`, allowing startup to restore attached-open,
  attached-closed, or detached exactly. The main window's left rail hides or shows the
  detached host and keeps the mixer refresh state synchronized with its visibility.
  Attach restores the embedded panel fully expanded.
- **Main-window placement.** First launch uses WPF's centered-screen placement. Later
  launches restore the last normal `Left`/`Top` stored in `MixerSettings`, provided the
  point still intersects the current virtual desktop; invalid coordinates fall back to center.
  A saved size is limited to the desktop as well.
  `WindowPlacement.FollowOwner` keeps modeless EQ and Options windows at their current
  offsets when the main window moves; manually moving a child updates that offset.
- **EQ preset actions.** `EqWindow` retains the last selected non-Default preset when
  its curve is edited, displaying `Name (not saved)` over the combo. Combo selection loads
  immediately. Reset enables only for unsaved changes and reloads the active preset,
  including Default. With an empty new-name field the green save action overwrites a
  modified non-Default preset; typing a name switches it to save a named preset. Default
  remains read-only, and the destructive Delete action is styled red.

### Tray & startup (AudioHQ.App)

- `TrayController` owns a WinForms `NotifyIcon` (the only reason `UseWindowsForms`
  is on) loaded from `app.ico` embedded in the exe as a resource (so the portable
  single-file build needs no loose icon). Right-click opens `TrayMenu` (Show/Scenes/Exit),
  a WPF menu that must be brought to the foreground or it would not notice a click outside
  it; it also closes when the app is deactivated. The controller toggles the window on click, and reads `MixerViewModel.TrayOptions.MinimizeToTray` /
  `TrayOptions.CloseToTray` live so the behaviour follows the Options toggles without a
  restart. `MainWindow.OnClosing` defers to it for close-to-tray. Options and EQ are
  owned modeless windows. Hiding to tray snapshots and hides the entire visible owned
  window set; restore shows that exact set and returns its previous active window.
  `Application.ShutdownMode=OnMainWindowClose` guarantees a real main-window close
  terminates the app and all owned windows regardless of which dialogs are open.
- `MainWindowTraySync` subscribes to mixer/channel property changes and keeps the
  tray tooltip, focused-channel tray overlay and WPF taskbar icon overlay in sync.
  `WindowIconFactory` creates the base and focused taskbar `BitmapSource` variants.
- `RenameTextBoxController` centralizes inline rename Enter/Escape/lost-focus behavior.
  `ChannelDragDropController` handles channel-strip drag/drop reorder events.
- `StartupRegistration` toggles a per-user `HKCU\...\Run` entry for "Run with
  Windows"; the entry is re-synced to the current exe path on each launch.
- `SingleInstance` keeps one copy per Windows session. A later launch signals the running
  copy, which restores its window, and exits. The update helper runs before this check, and
  an updated copy waits up to 15 seconds for the old one to finish.
- `App.OnStartup` creates the main window explicitly instead of using `StartupUri`,
  allowing the persisted launch-minimized option to keep it hidden from the first
  frame while the tray icon and audio engine still start normally.
- The four flags persist in `settings.json` (`MixerSettings`). The app/window
  icon comes from `<ApplicationIcon>app.ico</ApplicationIcon>`; the .ico is
  generated by `tools/make-icon.ps1`.

## Styling rules (AudioHQ.App)

- **One source of truth.** `Resources/Theme/` owns every visual value: `Colors.xaml`
  is the only place a hex literal belongs, `Semantic.xaml` names what a colour is
  FOR (`Brush.Surface`, `Brush.AccentPositive`), and Typography/Spacing/Motion own
  sizes, the 6px spacing rhythm plus radii, and durations/easing.
- **Views and styles name roles, not values.** No view sets a raw `FontSize`,
  `CornerRadius`, colour or margin; it references a token. `Resources/Controls/`
  holds one file per control family, keyed styles only.
- **Margins need a Thickness.** The `Spacing*` doubles cannot bind to `Margin`, so
  use the `Inset.*` (uniform) and `Gap.*` (directional) thicknesses. Sizes that are
  genuinely one-off geometry stay literal rather than being forced onto the scale.
- **C# reads the same theme.** `ThemeResources.Brush/Color/DrawingColor` is the only
  way code gets a theme value, and it throws on a missing key. Never re-declare a
  colour in C# with a fallback - that is how the fader ramp, the knob and the tray
  dot each ended up with their own drifting green.
- **Dialogs share one skeleton.** Options, Scenes and EQ are a `DialogWindow` with one
  `DialogSectionTitle` + `SectionCard` per topic, with a `SectionDivider` between groups
  inside a card. Every control row is `Size.Control` tall, so neighbours share both edges.
- **Nothing floating is stock Windows.** `Popups.xaml` owns one surface for dropdowns, menus
  and tooltips. Code builds menus with `AppMenu`, whose single style reaches every row and
  submenu; text boxes share `TextEditMenu`. Only tooltips and scrollbars are styled without a
  key, because WPF creates those itself. `MessageWindow` replaces `MessageBox`, which stays
  only as the fallback when an error keeps our own window from opening. Windows still draws the
  tray icon's hover text.
- **Keyboard focus** is `FocusRing` from `Focus.xaml`; a new focusable style must set it, or the
  dotted Windows rectangle comes back.
- **Hover must stay visible in every state.** The EQ glyph sits on a pill that is itself
  accent blue while EQ is on, so its hover lifts the pill's right end one faint step (`Brush.PillHover`)
  instead of turning the glyph blue.
- **Icons are sized on the Path.** Use `Stretch="Uniform"` with a `Size.Glyph*` token. A
  Viewbox around a Path keeps the path's origin offset and draws the icon off centre.
- **Coupled geometry gets a shared token.** Where two places must agree (the EQ
  preset overlay sits on top of the combo's selection text), both read one token
  (`ComboContentInset`) instead of repeating the number. `Fader.ThumbHeight` likewise
  drives the fader template and the EQ graph's 0 dB line.

## Portable updates

`UpdateViewModel` provides the About section in Options and the update banner in
the main window. The banner belongs to automatic checks and has its own state,
so device messages in the status bubble cannot replace it. Dismissing it hides that
version until the next start. Automatic checks are opt-in, run at startup and every
6 hours (30 minutes after a failure), and never install anything. `ReleaseClient` reads the
[latest stable GitHub release](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)
for UnderFusion/AudioHQ. Metadata requests have deadlines; a
download may take any time but stops after a minute without progress. Redirects are disabled
except for a single HTTPS asset redirect to an allowed GitHub asset host.
`PortableRelease` requires a canonical three-part tag and compares numeric
versions. An unverified or missing package permits version display only.

Any copy running as `AudioHQ.exe` can install an update, including a build from
source: the downloaded app does the replacing and needs nothing from the old one.
The downloaded app itself must be a Release, self-contained, single-file win-x64
build produced with `PortableBuild=true`. A source build says in the question that
the release replaces it. The `RestoreBuiltExe` target in `AudioHQ.App.csproj` puts
the built exe back on the next build; the SDK alone would keep the newer release.
After confirmation, `UpdateArchive` streams the bounded ZIP to a temporary file,
verifies GitHub's SHA-256 digest and accepts one expected entry. Extraction
uses a locally generated sibling name and a size limit. The executable's
product version must match. This trusts the GitHub account and transport.
The ZIP digest alone cannot authenticate a publisher independently.

`PortableInstaller` checks the extracted bytes again under a read lock.
The new executable runs as its own helper. Named events coordinate readiness,
permission to install and successful mixer startup. The helper waits for
the original process to exit, copies itself and atomically replaces the
original with a backup. A failed launch or exit before startup confirmation
triggers rollback. A slow, still-live process is left alone after 45 seconds
with its backup retained. Replacing the file is retried for a few seconds, because an
antivirus can hold it. After a failure the helper starts the previous version again.
A normal start deletes installers that an interrupted update left behind. See [verification](VERIFICATION.md) for recovery.

`ChangelogWindow` (What's new) shows `CHANGELOG.md`, embedded in the exe. When an
update is available it also fetches that file as tagged for the new release from
`raw.githubusercontent.com`, only while the window is open, and lists the newer
versions first. It starts with 8 versions, folded except the newest, and adds older
ones on request. `MixerSettings.LastVersion` tells the first start of a newer version
(`UpdateViewModel.RecordVersion`), which opens the window by itself once the main
window is visible. `Changelog.Parse` stops where the numbering restarted (0.5.0, July
2026), because the older series used some of the same numbers.

## Error handling & logging

- Philosophy: device errors are EXPECTED states, not crashes. They surface as
  per-strip `ChannelViewModel.Status` strings and the global
  `MixerViewModel.Status` bubble (a `MixerStatusViewModel` carrying the message
  and its severity); the app keeps running.
- `App.xaml.cs` hooks `DispatcherUnhandledException` (logs + message box,
  marks handled).
- **Per-output fault isolation.** `MirrorEngine.OnDataAvailable` wraps each
  output's `Write` in its own try/catch and routes the failure to
  `OutputChannel.NoteWriteFailure`. One sick device therefore cannot unwind the
  capture callback and cut audio to every other output. The guard takes no lock
  and costs nothing on the happy path - it runs on the capture thread ~100x/s.
- `Log.Write` appends to `audiohq.log` beside the executable and swallows
  failures. At 2 MB `LogFile` moves it to `audiohq.old.log`, replacing the previous one.
  A backup over twice the limit (left by a version without one) is deleted. Audio callbacks use `CallbackLog`, a bounded queue of 32 messages
  drained asynchronously. Excess messages can be dropped under load.
- Teardown never throws. `MirrorEngine.Stop` guards each step (stop capture,
  dispose capture, dispose outputs, dispose source) individually and logs what
  it swallowed, so a driver that throws on an already-dead device cannot leave
  the engine holding a stale capture. `Start` calls `Stop` first, so this also
  makes `Stop` safe to re-enter - the source-loss watchdog
  (`MixerSourceRecoveryViewModel`) depends on it.

## Known limitations / upgrade candidates

- Automated coverage is hardware-free but real: `AudioHQ.Tests` covers the EQ
  filter bank and settings model, app-mixer ordering and session reconcile,
  source-selection rules, the channel state machine and activation status
  mapping, tray options and window-position persistence. Device enumeration,
  live WASAPI audio flows, tray behavior and WPF layout still need manual
  verification until more seams are extracted.
- Endpoint notifications are hints. Windows or a driver may delay or lose one.
  The watchdog remains necessary. The latency presets describe buffer targets.
  Physical delay still depends on the devices and transport.
- Master strip moves the source device's real Windows volume; if the source
  is also a physical output the user hears, "master" and "that device's
  slider" are inherently the same control. A separate in-app pre-mirror gain
  is a possible future feature (user request pending - see chat history).
- The four projects moved from the EOL `net7.0` to `net10.0` in 0.5.34, once a
  .NET 10 SDK was available to build it. The jump needed no code changes: no
  removed API was in use, and nothing pinned a runtime version (no
  `global.json`, no `RuntimeIdentifier`/`LangVersion` in any csproj). Retargeting
  also requires updating the Debug path in `start.bat`. The portable build
  publishes to an explicit work directory and validates the package contents.
