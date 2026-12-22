# Graph Report - vmix clone  (2026-12-22)

## Corpus Check
- 157 files · ~397,338 words
- Verdict: corpus is large enough that graph structure adds value.
- Unclassified: 9 file(s) not represented in the graph (top: .xml 3, .hlsl 2, .ps 2)

## Summary
- 2642 nodes · 5174 edges · 173 communities (144 shown, 29 thin omitted)
- Extraction: 93% EXTRACTED · 7% INFERRED · 0% AMBIGUOUS · INFERRED: 354 edges (avg confidence: 0.85)
- Token cost: 0 input · 0 output

## Graph Freshness
- Built from commit: `192dc9fd`
- Run `git rev-parse HEAD` and compare to check if the graph is stale.
- Run `graphify update .` after code changes (no API cost).

## Community Hubs (Navigation)
- VMixConfiguration
- system_windows
- VirtualSetLayer
- Window
- InputItem
- ProductionEngine
- Window
- RoutedEventArgs
- UserControl
- Window
- Window
- Window
- IFrameSource
- PlayoutEngine
- InstantReplayEngine
- StreamingEngine
- RecordingEngine
- NdiDiscoveryService
- .RecReplay_Click
- SettingsWindow
- AudioMixerEngine
- ReplayChannel
- Window
- ShortcutsWindow
- StreamDeckAndTallyService
- WebServerService
- ShortcutBinding
- InputCategory
- CameraCaptureService
- InputType
- VirtualSetView
- TitleTemplate
- IntPtr
- ReplayEvent
- ProgramAudioMixer
- VirtualSet
- UserControl
- UserControl
- TransitionEffect
- ColourCorrectionEffect
- ReplayWindow
- VirtualSetCameraPreset
- StreamingEngineTests
- VideoEncoderKind
- Vst3EffectSlot
- EngineBehaviourTests
- StingerTransition
- ScriptingAndTriggersEngine
- ShortcutAndApiTests
- StreamStatus
- VmixFeatureTests
- UserControl
- UserControl
- UserControl
- Window
- LayersList
- system_io
- InputAdvancedWindow
- MultiCorderEngine
- SrtStreamConfig
- system_io
- .RunAll
- Openmiks.Models
- ControlSurfaceInput
- UserControl
- Window
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- StackPanel
- InputDisplay
- InputLayer
- .Read
- CheckBox
- TextBox
- ObservableCollection
- LayerPanel
- ObsTransformGizmo
- DataSourceBase
- .SetTBar
- VideoListModel
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- TextBlock
- .Ftb_Click
- TestConnectionBtn
- PtzProtocol
- SelectionChangedEventArgs
- Bd
- .Start
- StreamKeyPassword
- ProgramSurface
- TextBlock
- AudioBus
- Border
- Rectangle
- TriggerRule
- Image
- ColourInfo
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- HostRotate
- HostScale
- HostTranslate
- LayerHost
- TitleTemplateHost
- VsView
- Window
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- UserControl
- Openmiks.csproj
- AGENTS.md
- .ExecuteApiFunction
- MultiViewWindow
- .Explain

## God Nodes (most connected - your core abstractions)
1. `InputItem` - 182 edges
2. `ProductionEngine` - 159 edges
3. `Window` - 119 edges
4. `MainWindow` - 97 edges
5. `UserControl` - 61 edges
6. `FfmpegVideoPlayer` - 56 edges
7. `StreamingEngine` - 55 edges
8. `Window` - 53 edges
9. `VMixConfiguration` - 51 edges
10. `Openmiks.Services` - 51 edges

## Surprising Connections (you probably didn't know these)
- `🔌 Backend Capture Nyata (bukan simulasi)` --references--> `CameraDeviceService`  [INFERRED]
  README.md → Services/CameraDeviceService.cs
- `🔌 Backend Capture Nyata (bukan simulasi)` --references--> `NdiDiscoveryService`  [INFERRED]
  README.md → Services/NdiDiscoveryService.cs
- `🔌 Backend Capture Nyata (bukan simulasi)` --references--> `PlayoutEngine`  [INFERRED]
  README.md → Services/PlayoutEngine.cs
- `🔌 Backend Capture Nyata (bukan simulasi)` --references--> `ProgramSurface`  [INFERRED]
  README.md → Services/ProgramSurface.cs
- `🔌 Backend Capture Nyata (bukan simulasi)` --references--> `TitleTemplate`  [INFERRED]
  README.md → Services/TitleTemplate.cs

## Import Cycles
- None detected.

## Communities (173 total, 29 thin omitted)

### Community 0 - "VMixConfiguration"
Cohesion: 0.06
Nodes (35): VMixConfiguration, AspectRatio, AudioBusADevice, AudioMasterDevice, AudioSampleRate, AutoAudioMixing, EnableNdi, EnableSrt (+27 more)

### Community 1 - "system_windows"
Cohesion: 0.17
Nodes (4): Openmiks, Openmiks.Views, Openmiks.Controls, Openmiks.TitleLibrary

### Community 2 - "VirtualSetLayer"
Cohesion: 0.11
Nodes (17): VirtualSetLayer, AssignedInputNumber, ChromaKeyColor, ChromaSimilarity, ChromaSmoothness, ChromaSpill, EnableChromaKey, FileName (+9 more)

### Community 3 - "Window"
Cohesion: 0.08
Nodes (28): CategoryCombo, ChromaColorCombo, ChromaKeyCheck, HeaderTitle, HeadlineBox, MuteCheck, PtzIpBox, PtzPanel (+20 more)

### Community 4 - "InputItem"
Cohesion: 0.02
Nodes (95): InputItem, AudioDelayMs, AudioFollowsVideo, CcBrightness, CcContrast, CcGamma, CcHue, CcSaturation (+87 more)

### Community 5 - "ProductionEngine"
Cohesion: 0.03
Nodes (56): ProductionEngine, Api, AudioMeter, AudioMixer, Automation, BusALevelL, BusALevelR, BusAMuted (+48 more)

### Community 6 - "Window"
Cohesion: 0.04
Nodes (74): AudioLevelL, AudioLevelR, CategoryHex, IsOverlay1, IsOverlay2, IsOverlay3, IsOverlay4, IsPreview (+66 more)

### Community 7 - "RoutedEventArgs"
Cohesion: 0.06
Nodes (26): BusAMuteBtn, CatAllBtn, ExternalBtn, MasterMuteBtn, Overlay1Btn, Overlay2Btn, Overlay3Btn, Overlay4Btn (+18 more)

### Community 8 - "UserControl"
Cohesion: 0.19
Nodes (18): AudioRoot, CameraPlaceholder, CameraRoot, ClockRoot, ColorBarsRoot, ColorRoot, ColourHost, DesktopRoot (+10 more)

### Community 9 - "Window"
Cohesion: 0.10
Nodes (25): CameraNumber, Duration, Id, InPoint, OutPoint, Speed, Text, CameraAnglesList (+17 more)

### Community 10 - "Window"
Cohesion: 0.21
Nodes (16): AudioBusACombo, AudioMasterCombo, EncoderCombo, FrameRateCombo, MicAux1Combo, MicAux2Combo, MonitorCombo, OutputResCombo (+8 more)

### Community 11 - "Window"
Cohesion: 0.05
Nodes (51): AudioChannelCombo, AudioDeviceCombo, AudioDevicePanel, AudioLoopCheck, AudioPanel, AudioPathBox, Bd, CameraDeviceCombo (+43 more)

### Community 12 - "IFrameSource"
Cohesion: 0.15
Nodes (5): InputFrameSource, IFrameSource, ProductionEngineTests, SyntheticFrameSource, FramesServed

### Community 13 - "PlayoutEngine"
Cohesion: 0.09
Nodes (15): PlayoutMode, Slideshow, VideoList, PlayoutEngine, CurrentFile, CurrentItemSeconds, CurrentTitle, IncludeSubfolders (+7 more)

### Community 14 - "InstantReplayEngine"
Cohesion: 0.12
Nodes (8): InstantReplayEngine, Cameras, ChannelA, ChannelB, CurrentListIndex, Events, IsRecording, SessionTime

### Community 15 - "StreamingEngine"
Cohesion: 0.08
Nodes (23): CameraDeviceService, AudioDevices, VideoDevices, StreamingEngine, AudioLevelL, AudioLevelR, AudioSources, CurrentBitrateKbps (+15 more)

### Community 16 - "RecordingEngine"
Cohesion: 0.12
Nodes (13): RecordingEngine, CurrentFilePath, Duration, FileSizeFormatted, FinalizeTimeout, Finishing, IsRecording, LastCommandLine (+5 more)

### Community 18 - "NdiDiscoveryService"
Cohesion: 0.10
Nodes (16): NdiDiscoveryService, IsScanning, LastError, QueryBytes, RuntimePresent, Sources, NdiSourceInfo, IpAddress (+8 more)

### Community 19 - ".RecReplay_Click"
Cohesion: 0.25
Nodes (3): PlayPauseBtn, RecReplayBtn, Button

### Community 21 - "AudioMixerEngine"
Cohesion: 0.14
Nodes (12): AudioMixerEngine, BusA, BusB, BusC, BusD, BusE, BusF, BusG (+4 more)

### Community 22 - "ReplayChannel"
Cohesion: 0.22
Nodes (8): ReplayChannel, ActiveCamera, ChannelName, CurrentPosition, IsLive, IsPlaying, SelectedEvent, Speed

### Community 23 - "Window"
Cohesion: 0.14
Nodes (22): PlaceholderType, CameraPresetBar, PropChromaCheck, PropLayerName, PropOpacitySlider, PropSimilaritySlider, PropSmoothnessSlider, PropSpillSlider (+14 more)

### Community 24 - "ShortcutsWindow"
Cohesion: 0.12
Nodes (12): Function, Input, Key, Value, ShortcutGrid, StatusText, Window, ShortcutsWindow (+4 more)

### Community 25 - "StreamDeckAndTallyService"
Cohesion: 0.08
Nodes (9): StreamDeckAndTallyService, ActiveComPort, DeckPort, IsRunning, IvMixAPI, VMixApiService, vMixState, vMixTally (+1 more)

### Community 26 - "WebServerService"
Cohesion: 0.13
Nodes (3): WebServerService, IsRunning, Port

### Community 27 - "ShortcutBinding"
Cohesion: 0.13
Nodes (6): ShortcutBinding, Function, Input, Key, Value, Shortcuts

### Community 28 - "InputCategory"
Cohesion: 0.20
Nodes (8): InputCategory, All, Aqua, Blue, Green, Orange, Purple, Red

### Community 29 - "CameraCaptureService"
Cohesion: 0.06
Nodes (29): 1. Menjalankan Tes Otomatis (27 Test Suite), 2. Menjalankan Aplikasi, 3. Membangun Binary Standalone Release, 🏛️ Arsitektur & Roadmap Fitur Lengkap (8 Phase), 🔌 Backend Capture Nyata (bukan simulasi), 📦 Menjalankan & Membangun, ════ Phase 1: Virtual Sets & GPU Chroma Key ════, ════ Phase 2: Instant Replay (8 Kamera) & VAR ════ (+21 more)

### Community 30 - "InputType"
Cohesion: 0.10
Nodes (16): Openmiks.Tests, InputType, AudioDevice, AudioFile, Camera, Clock, ColorBars, Colour (+8 more)

### Community 31 - "VirtualSetView"
Cohesion: 0.19
Nodes (3): VirtualSetView, AvailableInputs, VirtualSet

### Community 32 - "TitleTemplate"
Cohesion: 0.18
Nodes (8): TitleTemplate, Fields, LastError, LastLoadError, Name, NamedFields, Root, TemplatePath

### Community 33 - "IntPtr"
Cohesion: 0.06
Nodes (18): ChildProcessJob, IO_COUNTERS, JOBOBJECT_BASIC_LIMIT_INFORMATION, JOBOBJECT_EXTENDED_LIMIT_INFORMATION, NdiOutput, Connections, IsRunning, LastError (+10 more)

### Community 34 - "ReplayEvent"
Cohesion: 0.15
Nodes (10): ReplayEvent, CameraNumber, Duration, Id, InPoint, ListNumber, OutPoint, Speed (+2 more)

### Community 35 - "ProgramAudioMixer"
Cohesion: 0.11
Nodes (13): ProgramFrameSource, HasFrame, AudioSourceSpec, ProgramAudioMixer, ActiveSources, FfmpegInputArgs, LevelL, LevelR (+5 more)

### Community 36 - "VirtualSet"
Cohesion: 0.17
Nodes (9): VirtualSet, ActiveCameraX, ActiveCameraY, ActiveCameraZoom, CameraPresets, CurrentPreset, FolderPath, Layers (+1 more)

### Community 37 - "UserControl"
Cohesion: 0.19
Nodes (14): AwayScore, AwayTitle, Border1, Border2, Border3, Border4, HomeScore, HomeTitle (+6 more)

### Community 38 - "UserControl"
Cohesion: 0.17
Nodes (14): AwayScore, AwayTitle, Canvas1, Canvas2, HomeScore, HomeTitle, Image1, ScoreBoardHD2 (+6 more)

### Community 39 - "TransitionEffect"
Cohesion: 0.18
Nodes (11): TransitionEffect, BarnDoor, CubeZoom, Cut, Fade, Fly, Merge, Slide (+3 more)

### Community 40 - "ColourCorrectionEffect"
Cohesion: 0.11
Nodes (16): ChromaKeyEffect, Input, KeyColor, Similarity, Smoothness, SpillSuppression, ColourCorrectionEffect, Brightness (+8 more)

### Community 41 - "ReplayWindow"
Cohesion: 0.27
Nodes (3): EventsDataGrid, ReplayWindow, DataGrid

### Community 42 - "VirtualSetCameraPreset"
Cohesion: 0.20
Nodes (6): VirtualSetCameraPreset, Name, Rotation, X, Y, Zoom

### Community 43 - "StreamingEngineTests"
Cohesion: 0.29
Nodes (3): ResizingFrameSource, ResizeAfterMs, StreamingEngineTests

### Community 44 - "VideoEncoderKind"
Cohesion: 0.25
Nodes (7): StreamEncoder, DetectedHardware, VideoEncoderKind, Amf, Nvenc, Qsv, X264

### Community 45 - "Vst3EffectSlot"
Cohesion: 0.25
Nodes (7): Vst3EffectSlot, IsBypassed, Param1, Param2, Param3, PluginName, WetDryMix

### Community 47 - "StingerTransition"
Cohesion: 0.29
Nodes (6): StingerTransition, AssignedInputNumber, CutPointMs, DurationMs, Name, StingerNumber

### Community 48 - "ScriptingAndTriggersEngine"
Cohesion: 0.16
Nodes (8): ScriptingAndTriggersEngine, Scripts, Triggers, ScriptItem, Code, IsRunning, LastRun, Name

### Community 50 - "StreamStatus"
Cohesion: 0.33
Nodes (6): StreamStatus, Connecting, Error, Live, Offline, Reconnecting

### Community 51 - "VmixFeatureTests"
Cohesion: 0.05
Nodes (21): MediaClock, AudioProcessingSettings, InputAudioProcessor, WaveFormat, FfmpegVideoPlayer, Bitmap, Duration, FilePath (+13 more)

### Community 52 - "UserControl"
Cohesion: 0.25
Nodes (10): DescriptionLeft, DescriptionRight, Grid1, Grid2, Grid3, Headline, MultiViewHD, UserControl (+2 more)

### Community 53 - "UserControl"
Cohesion: 0.25
Nodes (10): DescriptionLeft, DescriptionRight, Grid1, Grid2, Grid3, Headline, MultiViewHD2, UserControl (+2 more)

### Community 54 - "UserControl"
Cohesion: 0.29
Nodes (10): Away, AwayScore, Clock, Divider, Home, HomeScore, Scoreboard1, ScoreDivider (+2 more)

### Community 55 - "Window"
Cohesion: 0.06
Nodes (34): AudioDelayMs, AudioFollowsVideo, CcBrightness, CcContrast, CcGamma, CcHue, CcSaturation, CompRatio (+26 more)

### Community 58 - "InputAdvancedWindow"
Cohesion: 0.08
Nodes (12): ClockMode, Countdown, Stopwatch, TimeOfDay, ClockModeCombo, CountdownBox, InputAdvancedWindow, LayerChoices (+4 more)

### Community 59 - "MultiCorderEngine"
Cohesion: 0.12
Nodes (17): FfmpegIsoRecorder, CurrentFilePath, LastError, IIsoRecorder, CurrentFilePath, LastError, MultiCorderEngine, Duration (+9 more)

### Community 60 - "SrtStreamConfig"
Cohesion: 0.25
Nodes (7): SrtStreamConfig, Host, IsActive, LatencyMs, Mode, Passphrase, Port

### Community 62 - ".RunAll"
Cohesion: 0.09
Nodes (3): TcpServerService, IsRunning, Port

### Community 64 - "ControlSurfaceInput"
Cohesion: 0.15
Nodes (5): ControlSurfaceInput, LastError, MidiDevices, XInputGamepad, XInputState

### Community 67 - "UserControl"
Cohesion: 0.20
Nodes (9): CameraScale, CameraTranslate, CameraViewport, LayersCanvas, UserControl, Canvas, Grid, ScaleTransform (+1 more)

### Community 68 - "Window"
Cohesion: 0.07
Nodes (40): CanvasCol, CoordsStatusText, CropBSlider, CropBText, CropLSlider, CropLText, CropRSlider, CropRText (+32 more)

### Community 69 - "UserControl"
Cohesion: 0.27
Nodes (9): AnimatedHD, Description, Headline, rDescription, Rectangle1, rHeadline, UserControl, Rectangle (+1 more)

### Community 70 - "UserControl"
Cohesion: 0.27
Nodes (9): AnimatedInOutHD, Description, Headline, rDescription, Rectangle1, rHeadline, UserControl, Rectangle (+1 more)

### Community 71 - "UserControl"
Cohesion: 0.27
Nodes (9): Description, Headline, NewsHD, Rectangle1, Rectangle2, Rectangle3, UserControl, Rectangle (+1 more)

### Community 72 - "UserControl"
Cohesion: 0.27
Nodes (9): Description, Headline, NewsHD6, Rectangle1, Rectangle2, Rectangle3, UserControl, Rectangle (+1 more)

### Community 73 - "UserControl"
Cohesion: 0.31
Nodes (9): Away, AwayScore, Clock, Home, HomeScore, Scoreboard2, ScoreDivider, UserControl (+1 more)

### Community 74 - "UserControl"
Cohesion: 0.22
Nodes (9): AnimatedTicker, BackgroundImage, TickerHD2, Title, UserControl, ActualWidth, DoubleReverseConverter, Image (+1 more)

### Community 75 - "StackPanel"
Cohesion: 0.25
Nodes (8): AboutPanel, AudioPanel, DisplayPanel, RecordingPanel, ShortcutsPanel, StreamingPanel, WebPanel, StackPanel

### Community 76 - "InputDisplay"
Cohesion: 0.13
Nodes (11): AudioPlayer, VideoPlayer, InputDisplay, IsAudioOutput, IsOverlayMode, Item, LayerDepth, MaxVideoLoadMs (+3 more)

### Community 77 - "InputLayer"
Cohesion: 0.15
Nodes (9): InputLayer, Height, Index, InputKey, IsOn, IsUsed, Width, X (+1 more)

### Community 80 - "CheckBox"
Cohesion: 0.29
Nodes (6): AutoAudioMixingCheck, DesktopAudioCheck, NdiEnabledCheck, ShowKeyCheck, WebEnabledCheck, CheckBox

### Community 81 - "TextBox"
Cohesion: 0.29
Nodes (7): NdiNameBox, RecFolderBox, StreamKeyBox, StreamUrlBox, WebPasswordBox, WebPortBox, TextBox

### Community 82 - "ObservableCollection"
Cohesion: 0.33
Nodes (4): PhotoSlideshowModel, CurrentIndex, ImagePaths, SlideDurationSeconds

### Community 83 - "LayerPanel"
Cohesion: 0.21
Nodes (3): AspectBox, AspectRatio, LayerPanel

### Community 85 - "ObsTransformGizmo"
Cohesion: 0.10
Nodes (26): BoxBorder, BoxCanvas, CenterDot, GizmoCanvas, HandleE, HandleN, HandleNE, HandleNW (+18 more)

### Community 86 - "DataSourceBase"
Cohesion: 0.07
Nodes (16): CsvDataSource, FirstRowHasHeaders, DataSourceBase, IsRunning, Name, PollIntervalMs, SourcePathOrUrl, DataSourceManager (+8 more)

### Community 87 - ".SetTBar"
Cohesion: 0.25
Nodes (5): BusAFader, MasterFader, TBarSlider, Slider, VolumeSlider

### Community 88 - "VideoListModel"
Cohesion: 0.12
Nodes (13): PlaylistItem, Duration, FilePath, Title, VideoListModel, CurrentIndex, IsLoop, Items (+5 more)

### Community 89 - "UserControl"
Cohesion: 0.28
Nodes (8): BackgroundImage, Description, Headline, NewsHD17, SubDescription, UserControl, Image, TextBlockDesign

### Community 90 - "UserControl"
Cohesion: 0.28
Nodes (8): BackgroundImage, Description, Headline, NewsHD2, TitleTime, UserControl, Image, TextBlockDesign

### Community 91 - "UserControl"
Cohesion: 0.33
Nodes (8): Away, AwayScore, Clock, Home, HomeScore, Scoreboard3, UserControl, TextBlockDesign

### Community 92 - "UserControl"
Cohesion: 0.33
Nodes (8): Away, AwayScore, Clock, Home, HomeScore, Scoreboard5, UserControl, TextBlockDesign

### Community 93 - "UserControl"
Cohesion: 0.22
Nodes (8): AnimatedTicker, Rectangle1, TickerHD, UserControl, ActualWidth, DoubleReverseConverter, Rectangle, TextBlock

### Community 96 - "TextBlock"
Cohesion: 0.50
Nodes (4): ConnectionResultText, NdiStatusText, WebUrlDisplay, TextBlock

### Community 100 - "PtzProtocol"
Cohesion: 0.40
Nodes (5): PtzProtocol, PtzOpticsHttp, SonyCgi, ViscaTcp, ViscaUdp

### Community 107 - "ProgramSurface"
Cohesion: 0.13
Nodes (4): Fbo, ProgramSurface, LastError, UiPerfProbe

### Community 108 - "TextBlock"
Cohesion: 0.15
Nodes (13): AudioTimeText, AudioTitleText, CameraNameText, CameraSourceBadge, CameraSpecText, ClockText, ColorInputTitle, DateText (+5 more)

### Community 112 - "AudioBus"
Cohesion: 0.20
Nodes (9): AudioBus, AssignedOutputDevice, DbLevel, IsMuted, MeterLevelL, MeterLevelR, Name, Tag (+1 more)

### Community 113 - "Border"
Cohesion: 0.22
Nodes (9): AudioInfo, BarsInfo, CameraBgBorder, CameraInfo, ColorBorder, DesktopInfo, TitleBorder, VideoInfo (+1 more)

### Community 114 - "Rectangle"
Cohesion: 0.22
Nodes (9): EqBar1, EqBar2, EqBar3, EqBar4, EqBar5, EqBar6, EqBar7, EqBar8 (+1 more)

### Community 117 - "TriggerRule"
Cohesion: 0.29
Nodes (6): TriggerRule, DelayMs, Function, Input, Trigger, Value

### Community 118 - "Image"
Cohesion: 0.40
Nodes (5): CameraImage, DesktopImage, FfmpegVideoImage, StaticImage, Image

### Community 122 - "ColourInfo"
Cohesion: 0.67
Nodes (3): ColourInfo, NoSignalInfo, StackPanel

### Community 126 - "UserControl"
Cohesion: 0.29
Nodes (7): BackgroundImage, Description, Headline, NewsHD10, UserControl, Image, TextBlockDesign

### Community 127 - "UserControl"
Cohesion: 0.29
Nodes (7): BackgroundImage, Description, Headline, NewsHD11, UserControl, Image, TextBlockDesign

### Community 128 - "UserControl"
Cohesion: 0.29
Nodes (7): BackgroundImage, Description, Headline, NewsHD12, UserControl, Image, TextBlockDesign

### Community 129 - "UserControl"
Cohesion: 0.29
Nodes (7): BackgroundImage, Description, Headline, NewsHD13, UserControl, Image, TextBlockDesign

### Community 130 - "UserControl"
Cohesion: 0.29
Nodes (7): BackgroundImage, Description, Headline, NewsHD14, UserControl, Image, TextBlockDesign

### Community 131 - "UserControl"
Cohesion: 0.29
Nodes (7): BackgroundImage, Description, Headline, NewsHD15, UserControl, Image, TextBlockDesign

### Community 132 - "UserControl"
Cohesion: 0.29
Nodes (7): BackgroundImage, Description, Headline, NewsHD16, UserControl, Image, TextBlockDesign

### Community 133 - "UserControl"
Cohesion: 0.29
Nodes (7): BackgroundImage, Description, Headline, NewsHD3, UserControl, Image, TextBlockDesign

### Community 134 - "UserControl"
Cohesion: 0.29
Nodes (7): BackgroundImage, Description, Headline, NewsHD5, UserControl, Image, TextBlockDesign

### Community 135 - "UserControl"
Cohesion: 0.29
Nodes (7): BackgroundImage, Description, Headline, NewsHD7, UserControl, Image, TextBlockDesign

### Community 136 - "UserControl"
Cohesion: 0.29
Nodes (7): BackgroundImage, Description, Headline, NewsHD8, UserControl, Image, TextBlockDesign

### Community 137 - "UserControl"
Cohesion: 0.29
Nodes (7): BackgroundImage, Description, Headline, NewsHD9, UserControl, Image, TextBlockDesign

### Community 138 - "UserControl"
Cohesion: 0.36
Nodes (7): AwayScore, Clock, HomeAway, HomeScore, Scoreboard4, UserControl, TextBlockDesign

### Community 139 - "UserControl"
Cohesion: 0.36
Nodes (7): Description, Heading, News, Time, Title1, UserControl, TextBlockDesign

### Community 140 - "UserControl"
Cohesion: 0.29
Nodes (7): Description, Heading, Image1, Title3Aqua, UserControl, Image, TextBlockDesign

### Community 148 - "TitleTemplateHost"
Cohesion: 0.67
Nodes (3): BuiltInTitle, TitleTemplateHost, Viewbox

### Community 155 - "Window"
Cohesion: 0.16
Nodes (4): PropTypeCombo, VirtualSetEditorWindow, VirtualSetResult, ComboBox

### Community 156 - "UserControl"
Cohesion: 0.29
Nodes (6): BackgroundImage, Headline, NewsHD4, UserControl, Image, TextBlockDesign

### Community 157 - "UserControl"
Cohesion: 0.29
Nodes (6): AnimatedTicker, TickerHD3, UserControl, ActualWidth, DoubleReverseConverter, TextBlock

### Community 158 - "UserControl"
Cohesion: 0.38
Nodes (6): Description, Heading, SubHeading, Title14, UserControl, TextBlockDesign

### Community 159 - "UserControl"
Cohesion: 0.38
Nodes (6): Description, Heading, Live, Title2Blue, UserControl, TextBlockDesign

### Community 160 - "UserControl"
Cohesion: 0.38
Nodes (6): Description, Heading, Live, Title2Green, UserControl, TextBlockDesign

### Community 161 - "UserControl"
Cohesion: 0.38
Nodes (6): Description, Heading, Live, Title2Red, UserControl, TextBlockDesign

### Community 162 - "UserControl"
Cohesion: 0.38
Nodes (6): Description, Heading, SubHeading, Title7, UserControl, TextBlockDesign

### Community 193 - "UserControl"
Cohesion: 0.40
Nodes (5): Message, TextHD, Title, UserControl, TextBlockDesign

### Community 194 - "UserControl"
Cohesion: 0.40
Nodes (5): Description, Heading, Title10, UserControl, TextBlockDesign

### Community 195 - "UserControl"
Cohesion: 0.40
Nodes (5): Description, Heading, Title11, UserControl, TextBlockDesign

### Community 196 - "UserControl"
Cohesion: 0.40
Nodes (5): Description, Heading, Title13, UserControl, TextBlockDesign

### Community 197 - "UserControl"
Cohesion: 0.40
Nodes (5): Description, Heading, Title3AquaAlt, UserControl, TextBlockDesign

### Community 198 - "UserControl"
Cohesion: 0.40
Nodes (5): Description, Heading, Title3Blue, UserControl, TextBlockDesign

### Community 199 - "UserControl"
Cohesion: 0.40
Nodes (5): Description, Heading, Title3BlueAlt, UserControl, TextBlockDesign

### Community 200 - "UserControl"
Cohesion: 0.40
Nodes (5): Description, Heading, Title3Red, UserControl, TextBlockDesign

### Community 201 - "UserControl"
Cohesion: 0.40
Nodes (5): Description, Heading, Title3RedAlt, UserControl, TextBlockDesign

### Community 202 - "UserControl"
Cohesion: 0.40
Nodes (5): Description, Heading, Title4, UserControl, TextBlockDesign

### Community 203 - "UserControl"
Cohesion: 0.40
Nodes (5): Heading, Time, Title5Blue, UserControl, TextBlockDesign

### Community 204 - "UserControl"
Cohesion: 0.40
Nodes (5): Heading, Time, Title5Orange, UserControl, TextBlockDesign

### Community 205 - "UserControl"
Cohesion: 0.40
Nodes (5): Heading, Time, Title5Red, UserControl, TextBlockDesign

### Community 206 - "UserControl"
Cohesion: 0.40
Nodes (5): Heading, Time, Title5Yellow, UserControl, TextBlockDesign

### Community 207 - "UserControl"
Cohesion: 0.40
Nodes (5): Description, Heading, Title6, UserControl, TextBlockDesign

### Community 230 - "UserControl"
Cohesion: 0.40
Nodes (4): Clock, Timer1, UserControl, TextBlockDesign

### Community 231 - "UserControl"
Cohesion: 0.40
Nodes (4): Clock, Timer2, UserControl, TextBlockDesign

### Community 232 - "UserControl"
Cohesion: 0.40
Nodes (4): txtClock, UserControl, UserControl1, TextBlockDesign

### Community 233 - "UserControl"
Cohesion: 0.40
Nodes (4): Heading, Title12, UserControl, TextBlockDesign

### Community 234 - "UserControl"
Cohesion: 0.40
Nodes (4): Heading, Title8AmericasBlue, UserControl, TextBlockDesign

### Community 235 - "UserControl"
Cohesion: 0.40
Nodes (4): Heading, Title8AmericasRed, UserControl, TextBlockDesign

### Community 236 - "UserControl"
Cohesion: 0.40
Nodes (4): Heading, Title8AsiaBlue, UserControl, TextBlockDesign

### Community 237 - "UserControl"
Cohesion: 0.40
Nodes (4): Heading, Title8AsiaRed, UserControl, TextBlockDesign

### Community 238 - "UserControl"
Cohesion: 0.40
Nodes (4): Heading, Title8EuropeBlue, UserControl, TextBlockDesign

### Community 239 - "UserControl"
Cohesion: 0.40
Nodes (4): Heading, Title8EuropeRed, UserControl, TextBlockDesign

### Community 240 - "UserControl"
Cohesion: 0.40
Nodes (4): Heading, Title9, UserControl, TextBlockDesign

### Community 241 - "Openmiks.csproj"
Cohesion: 0.50
Nodes (3): net10.0-windows, NAudio (2.2.1), Microsoft.NET.Sdk

### Community 246 - ".ExecuteApiFunction"
Cohesion: 0.23
Nodes (3): PtzControllerService, LastError, PtzTarget

### Community 248 - "MultiViewWindow"
Cohesion: 0.06
Nodes (28): Application, Arrow, Border, ContentSite, DropDown, DropDownBorder, Popup, ToggleButton (+20 more)

## Knowledge Gaps
- **746 isolated node(s):** `Border`, `TextBlock`, `ResultItem`, `ToggleButton`, `IsDropDownOpen` (+741 more)
  These have ≤1 connection - possible missing edges or undocumented components. (Counts symbols only; 940 node(s) total have ≤1 connection when file, concept and rationale nodes are included.)
- **29 thin communities (<3 nodes) omitted from report** — run `graphify query` to explore isolated nodes.

## Suggested Questions
_Questions this graph is uniquely positioned to answer:_

- **Why does `InputItem` connect `InputItem` to `Window`, `ProductionEngine`, `Window`, `IFrameSource`, `PlayoutEngine`, `.UpdateDisplay`, `NdiDiscoveryService`, `WebServerService`, `ShortcutBinding`, `InputCategory`, `CameraCaptureService`, `InputType`, `VirtualSetView`, `IntPtr`, `ProgramAudioMixer`, `VirtualSet`, `VirtualSetCameraPreset`, `EngineBehaviourTests`, `ShortcutAndApiTests`, `VmixFeatureTests`, `InputAdvancedWindow`, `MultiCorderEngine`, `.RunAll`, `Openmiks.Models`, `TimeSpan`, `Window`, `InputDisplay`, `InputLayer`, `.Read`, `.ExecuteApiFunction`, `ObservableCollection`, `ObsTransformGizmo`, `VideoListModel`, `.OnPropertyChanged`, `.PlayStingerAsync`, `ProgramSurface`, `.ExecuteApiFunction`, `MultiViewWindow`?**
  _High betweenness centrality (0.214) - this node is a cross-community bridge._
- **Are the 15 inferred relationships involving `InputItem` (e.g. with `.Ok_Click()` and `.NewPreset_Click()`) actually correct?**
  _`InputItem` has 15 INFERRED edges - model-reasoned connections that need verification._
- **What connects `Border`, `TextBlock`, `ResultItem` to the rest of the system?**
  _746 weakly-connected nodes found - possible documentation gaps or missing edges._
- **Should `VMixConfiguration` be split into smaller, more focused modules?**
  _Cohesion score 0.05555555555555555 - nodes in this community are weakly interconnected._
- **Why does `ProductionEngine` connect `ProductionEngine` to `VMixConfiguration`, `InputItem`, `RoutedEventArgs`, `IFrameSource`, `PlayoutEngine`, `InstantReplayEngine`, `StreamingEngine`, `RecordingEngine`, `NdiDiscoveryService`, `SettingsWindow`, `AudioMixerEngine`, `StreamDeckAndTallyService`, `WebServerService`, `ShortcutBinding`, `InputCategory`, `CameraCaptureService`, `VirtualSetView`, `IntPtr`, `ProgramAudioMixer`, `TransitionEffect`, `ReplayWindow`, `VirtualSetCameraPreset`, `StreamingEngineTests`, `EngineBehaviourTests`, `StingerTransition`, `ScriptingAndTriggersEngine`, `ShortcutAndApiTests`, `VmixFeatureTests`, `MultiCorderEngine`, `.RunAll`, `Openmiks.Models`, `TimeSpan`, `.Read`, `.ExecuteApiFunction`, `ObservableCollection`, `DataSourceBase`, `VideoListModel`, `.SaveSnapshot`, `.PlayStingerAsync`, `.Ftb_Click`, `.ExecuteApiFunction`, `MultiViewWindow`?**
  _High betweenness centrality (0.200) - this node is a cross-community bridge._
- **Are the 14 inferred relationships involving `ProductionEngine` (e.g. with `FfmpegIsoRecorder` and `VMixApiService`) actually correct?**
  _`ProductionEngine` has 14 INFERRED edges - model-reasoned connections that need verification._
- **Should `VirtualSetLayer` be split into smaller, more focused modules?**
  _Cohesion score 0.1111111111111111 - nodes in this community are weakly interconnected._