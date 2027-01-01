# AudioHQ project map

Where each file lives and what it does. Add a line for every new module or significant class.

```
AudioHQ.sln                  solution (4 projects)
Directory.Build.props        CANONICAL VERSION lives here (see Versioning)
start.bat                    restart only this checkout's Debug build
tools/publish.ps1            verify, stage and hash a portable win-x64 release
src/
  AudioHQ.Core/              audio engine, no UI dependencies
    MirrorEngine.cs          capture + fan-out to N OutputChannels (gain/mute each)
    AudioEndpoint.cs         endpoint interface and live WASAPI capture/player factory
    AudioCleanup.cs          independent best-effort cleanup steps for failed devices
    EventLoopbackCapture.cs  event-driven loopback capture, one engine period per wake-up
    AudioThread.cs           multimedia scheduling priority for audio threads
    CallbackLog.cs           bounded asynchronous diagnostics for audio callbacks
    OutputChannel.cs         one mirrored WASAPI output path with EQ/gain/resampler
    EqSettings.cs            persisted EQ state (enable, bands, gains, Q, low-pass)
    EqBands.cs               fixed 3/6-band centre frequencies, Q and fader ranges
    EqualizerProvider.cs     the live EQ filter chain (peaking biquads + low-pass)
    EngineTunables.cs        engine tuning numbers in one place, with the reasoning
    OutputPlayer.cs          picks low-latency, event or push playback and its pull size
    LowLatencyPlayer.cs      render client for short shared-mode engine periods
    AudioClient3Interop.cs   the Core Audio COM calls NAudio does not expose
    MixFormatProvider.cs     float signal under the device's own mix format
    ChannelMapper.cs         mono/stereo/surround conversion
    OutputLimiter.cs         clipping protection and level measurement
    LevelMeter.cs            lock-free peak handover from audio to UI
    DelayLine.cs             optional click-free output delay
    AdaptiveResampler.cs     per-output drift compensation (holds backlog steady)
    BacklogGate.cs           start cushion that grows only when a device proves jittery
    LoopbackMirror.cs        single-target compatibility API backed by MirrorEngine
    AudioDevices.cs          WASAPI render-endpoint enumeration
    RenderEndpointWatcher.cs Windows endpoint and default-device notifications
    BoundedCache.cs          capacity-limited cache for session metadata and icons
    AppSession.cs            one app's audio session (per-app volume/mute, name, icon)
    AppSessions.cs           enumerate per-app sessions on the default render device
    IAppSessionInfo.cs       session identity slice consumed by the app-mixer reconcile rules
    AppVersion.cs            exposes Directory.Build.props version to UIs
    LogFile.cs               size-limited log file with one backup
    Log.cs                   file logger -> audiohq.log next to the exe
    TestClick.cs             test tick on the source device for setting output delays
    ClickSignal.cs           the generated tick
  AudioHQ.App/               WPF GUI
    App.xaml(.cs)            entry point: creates the window, logs unhandled exceptions
    MainWindow.xaml(.cs)     window shell, header buttons, strips, app-mixer slide-out panel
    Windowing/
      AppWindow.cs           base of every window: own header, resize edges, grab cursor
      DialogWindow.cs        base of Options, Scenes and EQ: starting size and placement
      HeaderTheme.cs         switches between the seamless and the raised header
      MixerWindowSizer.cs    main-window size rules, strip width and saved size
      MixerZoom.cs           enlarges and centres the mixer in a maximized window
      MessageWindow.xaml(.cs) error messages and yes/no questions, replaces MessageBox
      AppCursors.cs          open and closed hand cursors
      WindowInterop.cs       Win32 messages, frame colours and window style bits
    MixerSettings.cs         persisted settings model (channels, source, window, presets)
    MixerSettingsSanitizer.cs repairs malformed lists, duplicates, gain and EQ values
    SettingsFile.cs          atomic JSON writes, last-good backup and restore
    SettingsLocation.cs      where settings.json lives (%APPDATA%\AudioHQ + legacy migration)
    Resources/
      Theme/                 SINGLE SOURCE OF TRUTH for all visual values
        Colors.xaml          raw palette - the only place a colour hex belongs
        Semantic.xaml        Brush.* roles (Surface/Text/Accent...) built from Colors
        Typography.xaml      FontSize.* by role (Caption..Glyph)
        Spacing.xaml         6px rhythm: Spacing* + Inset.*/Gap.* thicknesses + Radius.*
        Motion.xaml          animation durations + shared easing
        HeaderSeamless.xaml  window header look A, the default
        HeaderRaised.xaml    window header look B, same keys, laid over A when chosen
      Tokens.xaml            converters + coupled app-mixer/combo geometry
      Controls/              one file per control family, keyed styles only
        Text.xaml            shared dialog title/section-title/field-label/body text roles
        Cards.xaml           strip/master/add cards, dialog section card + divider, strip name
        Buttons.xaml         dark dialog buttons + glyph buttons (icon/gear/pin)
        Toggles.xaml         ON/MUTE/EQ pills, app mute glyph, tray-focus dot
        Sliders.xaml         vertical fader template (strips, EQ), scale label, app-mixer fader
        ScrollBars.xaml      slim scrollbar, both directions (base + named/global variants)
        Focus.xaml           keyboard focus outline
        Popups.xaml          tooltips, context menus, the shared popup surface
        Inputs.xaml          text boxes, rename box, check box, radio button, combo box
        Windows.xaml         window frame, header buttons, header icons and the drawn logo
      Cursors/               grab.cur and grabbing.cur from Mocu (CC0), 32 to 96 px
    LevelBar.cs              thin self-drawn level meter
    FaderScale.cs            keeps labels and the unity line level with the fader's values
    MeterBallistics.cs       pure meter scale, rise and fall
    MasterStripControl.xaml(.cs) source master strip UI
    ViewModels/
      ViewModelBase.cs       INotifyPropertyChanged base for every view model
      MixerViewModel.cs      root coordinator for source, latency, channels, settings
      ChannelViewModel.cs    one output strip (activate/gain/mute/EQ/status)
      AppMixerViewModel.cs   slide-out per-app mixer (sessions list, refresh, expand state)
      AppMixerLayout.cs      pure pin/order persistence rules for app-mixer rows
      AppSessionReconciler.cs pure filter/dedup/diff rules behind the app-mixer refresh
      IAppMixerRow.cs        minimal row contract used by AppMixerLayout
      AppSessionViewModel.cs one app row (name/icon/volume/mute)
      MixerStatusViewModel.cs notification bubble message/severity state
      MixerTrayOptionsViewModel.cs tray/startup settings and Run-key sync
      MixerChannelCollectionViewModel.cs output channel list, ordering, focus
      MixerMasterViewModel.cs master strip rename and source endpoint volume
      MixerSourceRecoveryViewModel.cs source selection, watchdog, resume recovery
      DeviceMonitor.cs       coalesces endpoint notifications and schedules safety checks
      PlaybackToolsViewModel.cs level meters, output delay and test click
      LevelMeterViewModel.cs one strip's meter bar
      AppearanceViewModel.cs window header choice
      UpdateViewModel.cs     check preferences, banner, status, consent and restart
      ChangelogViewModel.cs  built-in history plus the notes of an available update
      SourceDeviceSync.cs    reconcile the UI endpoint list and cache live identities
      ChannelDeviceSync.cs   reconcile presence and safe output endpoint replacements
      SourceCapture.cs       try a fresh capture and report device-specific errors
      SourceRecoveryPolicy.cs default stabilization, fallback and timed retry rules
      SourceSelectionRules.cs pure preferred/default/first source-pick rules (tested)
      ChannelLifecycleController.cs device half of a strip (open/close/retry/presence)
      IChannelActivationService.cs seam between the channel state machine and WASAPI
      ChannelActivationService.cs live output activation and failure status mapping
      ChannelRetryBudget.cs auto-reactivation retry budget
      UiDispatcher.cs        shared UI-thread marshaling for engine/system callbacks
      EqViewModel.cs         editable EQ model (enable, 3/6-band, band faders)
      EqBandViewModel.cs     one EQ band (centre frequency + gain in dB)
    EqWindow.xaml(.cs)       per-channel graphic-EQ editor dialog
    OptionsWindow.xaml(.cs)  audio, startup, tray, About and updates
    ScenesWindow.xaml(.cs)   save, switch, rename and assign hotkeys to scenes
    ChangelogWindow.xaml(.cs) What's new: changes per version, with the update button
    Scenes/
      SceneDefinition.cs     persisted mix snapshot
      SceneStore.cs          the only place that saves, applies and deletes scenes
      SceneApplier.cs        strip matching and safe apply order
      ScenesViewModel.cs     Scenes window list
      SceneRowViewModel.cs   one saved scene
      HotkeyGesture.cs       parse, format and validate a key combination
      IHotkeyRegistrar.cs    seam between scenes and Windows hotkeys
      GlobalHotkeys.cs       system-wide hotkeys on a message-only window
      TraySceneItem.cs       scene entry for the tray submenu
    Updates/
      PortableRelease.cs     stable GitHub tag, ZIP identity, size and digest rules
      ReleaseClient.cs       time-bounded metadata and portable asset requests
      Changelog.cs           CHANGELOG.md parser for the What's new window
      UpdateArchive.cs       streaming verification and single executable extraction
      PortableInstaller.cs   process handoff, replacement, startup check and rollback
    AppMixerWindow.cs        host window used while the app mixer is detached
    SingleInstance.cs        one copy per session, later launches show the first
    AppMenu.cs               builds context menus in the app's style
    TrayMenu.cs              the tray icon's right-click menu
    TrayController.cs        tray icon, minimise-to-tray and close-to-tray behavior
    StartupRegistration.cs   "Run with Windows" HKCU Run entry (per-user, best-effort)
    EqPresetStore.cs         app-wide named EQ presets (saved in settings.json)
    AudioEndpointIdentityResolver.cs  safe stale endpoint-id recovery by unique name
    MixerSettingsProjection.cs tested mapping from live mixer state to settings
    MainWindowTraySync.cs    tray tooltip/focus state and taskbar icon overlay sync
    WindowIconFactory.cs     WPF taskbar icon bitmap generation
    AppMixerDockController.cs app-mixer attach/detach + floating window lifetime
    WindowPositionPersistence.cs main-window position save/restore (off-screen guard)
    AppPanelAnimator.cs      app-mixer slide panel animation
    AppRowDragController.cs  app-mixer row drag ghost/drop handling
    ChannelDragDropController.cs channel strip drag/drop reorder helpers
    RenameTextBoxController.cs shared inline rename text-box behavior
    EqPresetMatcher.cs       pure EQ preset match/dirty/save rules (tested)
    ThemeResources.cs        typed theme lookup for C# (no code-side colour copies)
    AppIcon.cs               extract a WPF icon for an app session's exe
    DragAdorner.cs           ghost adorner that follows cursor during app-row drag
    Knob.cs                  rotary knob control (per-band EQ Q / bandwidth)
    GainToBrushConverter.cs  fader color follows gain: green -> amber (boost) -> red
    RelayCommand.cs          minimal ICommand for the hand-rolled MVVM
    WindowPlacement.cs       docks child dialogs (EQ, Options) beside the app
  AudioHQ.Cli/               console tester using MirrorEngine
    Program.cs               device selection, live mirror and teardown
    CliArguments.cs          parse an optional output index or help flag
    CliOptions.cs            parsed help and output selection
    CliExitCodes.cs          success, runtime and usage return codes
    CliUsage.cs              console usage and exit-code reference
    AudioErrorMessages.cs    actionable WASAPI error descriptions
tests/
  AudioHQ.Tests/             xUnit tests with fake audio clients, isolated files and HTTP responses
    MirrorEngineTests.cs     lifecycle races, ownership and first-packet mute
    OutputChannelTests.cs    player failures, push fallback and teardown
    BacklogGateTests.cs      start cushion, jitter growth, pauses and stale audio
    OutputLimiterTests.cs    ceiling, recovery, channel linking and meter peaks
    ChannelMapperTests.cs    fold-down, spread and unusual channel counts
    DelayLineTests.cs        exact offset, fades and bypass
    LogFileTests.cs          rotation and locked files
    AdaptiveResamplerTests.cs short reads, offsets, interleaved frames and silence
    SignalPathTests.cs       mono, stereo and multichannel EQ equivalence
    SourceRecoveryPolicyTests.cs timed retries and stable default selection
    ChannelDeviceSyncTests.cs presence and endpoint reassignment
    PlaybackToolsTests.cs    meter scale, engine periods and delay settings
    HotkeyGestureTests.cs    key combination parsing and rules
    SceneStoreTests.cs       scene list, hotkeys and active mark
    SceneApplyTests.cs       matching, order and offline strips
    SceneSanitizerTests.cs   damaged scene settings
    SingleInstanceTests.cs   ownership and wake-up signal
    SettingsSandbox.cs       isolated paths for persistence tests
    SettingsSanitizerTests.cs invalid settings, nulls and duplicate records
    MixerSettingsResilienceTests.cs backup recovery and preferences
    WindowFrameTests.cs      header choice, strip widths and saved window size
    ChangelogTests.cs        changelog parsing, merging with newer notes and the update banner
    UpdateTests.cs           versions, archive validation, replacement and rollback
    ReleaseClientTests.cs    API requests, network failures and redirects
docs/
  icon.png                   app icon for the GitHub overview
  screenshot.png             main GitHub picture: mixer and app list with example data
  eq-and-scenes.png          GitHub picture of the equalizer and Scenes windows
  full-screen.png            GitHub picture of the full-screen mixer
  whats-new.png              GitHub picture of the What's new window after an update
  ARCHITECTURE.md            technical documentation (signal flow, threading, errors)
  VERIFICATION.md            automated checks, hardware scenarios and release procedure
CHANGELOG.md                 one entry per version bump
```
