using System.IO;
using System.Text.Json;
using System.Windows.Input;
using InputType = Openmiks.Models.InputType;
using Openmiks.Models;
using Openmiks.Services;

namespace Openmiks.Tests
{
    // Configurable shortcuts, Snapshot and the vMix API functions added alongside them. Runs as part of --test.
    public static class ShortcutAndApiTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
            Console.WriteLine($"[PASS] {message}");
        }

        public static void RunAll()
        {
            GesturesAreReadable();
            MidiAndGamepadShortcuts();
            DefaultsMatchClassicKeys();
            ShortcutLookupAndParameters();
            DuplicateKeysAreReported();
            ShortcutsSurviveConfigRoundTrip();
            InputResolvesByNumberKeyOrTitle();
            PreviewNextPreviousWraps();
            PlaybackFunctions();
            AudioToggleFunction();
            SnapshotWritesPng();
            var editor = new Views.ShortcutsWindow(new VMixConfiguration());
            Check(editor.ShortcutGrid.Items.Count == Shortcuts.Defaults().Count, "the Shortcuts window loads and lists every shortcut");
            editor.Close();
            Console.WriteLine("[SUCCESS] Shortcut and API tests passed.");
        }

        private static void GesturesAreReadable()
        {
            Check(Shortcuts.Gesture(Key.F1, ModifierKeys.None) == "F1", "F1 reads as F1");
            Check(Shortcuts.Gesture(Key.D3, ModifierKeys.Shift) == "Shift+3", "Shift+D3 reads as Shift+3");
            Check(Shortcuts.Gesture(Key.Enter, ModifierKeys.None) == "Enter", "Enter is not shown as Return");
            Check(Shortcuts.Gesture(Key.S, ModifierKeys.Control | ModifierKeys.Alt) == "Ctrl+Alt+S", "modifiers come in Ctrl, Alt, Shift order");
            Check(Shortcuts.Gesture(Key.LeftShift, ModifierKeys.Shift) == null, "a modifier on its own is not a shortcut");
        }

        private static void DefaultsMatchClassicKeys()
        {
            var d = Shortcuts.Defaults();
            Check(Shortcuts.Find(d, "Space")?.Function == "Cut", "Space = Cut");
            Check(Shortcuts.Find(d, "Enter")?.Function == "Fade", "Enter = Fade");
            Check(Shortcuts.Find(d, "F4")?.Function == "OverlayInput4", "F4 = OverlayInput4");
            Check(Shortcuts.Find(d, "F11")?.Function == Shortcuts.FullscreenFunction, "F11 = Fullscreen");
            var five = Shortcuts.Find(d, "5");
            Check(five?.Function == "PreviewInput" && five.Input == "5", "5 = PreviewInput 5");
            var shiftFive = Shortcuts.Find(d, "Shift+5");
            Check(shiftFive?.Function == "ActiveInput" && shiftFive.Input == "5", "Shift+5 = ActiveInput 5");
        }

        private static void ShortcutLookupAndParameters()
        {
            var list = new List<ShortcutBinding> { new() { Key = "Ctrl+S", Function = "Snapshot", Value = @"C:\a b&c.png" } };
            Check(Shortcuts.Find(list, "ctrl+s") != null, "lookup ignores case");
            Check(Shortcuts.Find(list, "Ctrl+D") == null, "unbound key finds nothing");
            string p = Shortcuts.ToApiParameters(new ShortcutBinding { Function = "Fade", Input = "2", Value = "a&b" });
            Check(p == "Input=2&Value=a%26b", $"parameters are escaped ({p})");
            Check(Shortcuts.ToApiParameters(new ShortcutBinding { Function = "Cut" }) == "", "no input/value gives no parameters");
        }

        private static void MidiAndGamepadShortcuts()
        {
            Check(ControlSurfaceInput.MidiGesture(true, 60, 1) == "MIDI Note 60 Ch1", "a MIDI note reads as 'MIDI Note 60 Ch1'");
            Check(ControlSurfaceInput.MidiGesture(false, 7, 2) == "MIDI CC 7 Ch2", "a MIDI CC reads as 'MIDI CC 7 Ch2'");
            var pressed = ControlSurfaceInput.PadGestures(0, 0x0000, 0x1000 | 0x0100 | ControlSurfaceInput.RightTriggerBit).ToList();
            Check(pressed.SequenceEqual(new[] { "Pad1 LB", "Pad1 A", "Pad1 RT" }), "pad presses read as 'Pad1 A', 'Pad1 LB', 'Pad1 RT'");
            Check(!ControlSurfaceInput.PadGestures(0, 0x1000, 0x1000).Any(), "a held pad button fires once, not on every poll");

            var fader = new ShortcutBinding { Key = "MIDI CC 7 Ch1", Function = "SetVolume", Input = "2", Value = "{percent}" };
            Check(Shortcuts.ToApiParameters(fader, 127) == "Input=2&Value=100" && Shortcuts.ToApiParameters(fader, 0) == "Input=2&Value=0",
                  "a CC fader fills {percent} 0..100");
            Check(Shortcuts.FillPlaceholders("{fader}", 127) == "255" && Shortcuts.FillPlaceholders("{value}", 64) == "64", "{fader} is 0..255 and {value} the raw CC");
            Check(Shortcuts.ShouldRun(fader, 10, 9), "a fader runs on every move");
            var button = new ShortcutBinding { Key = "MIDI CC 20 Ch1", Function = "Cut" };
            Check(Shortcuts.ShouldRun(button, 127, 0) && !Shortcuts.ShouldRun(button, 127, 100) && !Shortcuts.ShouldRun(button, 0, 127),
                  "a CC button runs once as it goes past 64, not on release");
            Check(Shortcuts.ShouldRun(button, null, null), "notes, keys and pad buttons always run");

            var engine = new ProductionEngine();
            engine.Inputs.Clear();
            var cam = new InputItem { Number = 1, Title = "Cam", Type = InputType.Camera, Volume = 100 };
            engine.Inputs.Add(cam);
            engine.ExecuteApiFunction(fader.Function, Shortcuts.ToApiParameters(new ShortcutBinding { Function = "SetVolume", Input = "1", Value = "{percent}" }, 64));
            Check(Math.Abs(cam.Volume - 50) < 0.6, $"a MIDI fader on SetVolume moves the input's volume (64 -> {cam.Volume})");
        }

        private static void DuplicateKeysAreReported()
        {
            var list = new List<ShortcutBinding>
            {
                new() { Key = "F1", Function = "Cut" },
                new() { Key = "f1", Function = "Fade" },
                new() { Key = "F2", Function = "Cut" },
                new() { Key = "", Function = "Cut" },
            };
            var dup = Shortcuts.DuplicateKeys(list);
            Check(dup.Count == 1 && dup[0] == "F1", "a key bound twice is reported once; blank keys are ignored");
        }

        private static void ShortcutsSurviveConfigRoundTrip()
        {
            var cfg = new VMixConfiguration();
            cfg.Shortcuts = new List<ShortcutBinding> { new() { Key = "Ctrl+1", Function = "QuickPlay", Input = "1" } };
            var back = JsonSerializer.Deserialize<VMixConfiguration>(JsonSerializer.Serialize(cfg))!;
            Check(back.Shortcuts.Count == 1 && back.Shortcuts[0].Key == "Ctrl+1" && back.Shortcuts[0].Input == "1",
                  "saved shortcuts load back exactly (no defaults appended)");
            var old = JsonSerializer.Deserialize<VMixConfiguration>("{\"WebServerPort\":9000}")!;
            Check(Shortcuts.Find(old.Shortcuts, "Space")?.Function == "Cut", "a settings file from before shortcuts gets the defaults");
        }

        private static ProductionEngine EngineWith(params string[] titles)
        {
            var engine = new ProductionEngine();
            engine.Inputs.Clear();
            for (int i = 0; i < titles.Length; i++)
                engine.Inputs.Add(new InputItem { Number = i + 1, Title = titles[i], Type = InputType.Colour });
            return engine;
        }

        private static void InputResolvesByNumberKeyOrTitle()
        {
            var engine = EngineWith("Cam A", "Logo", "Cam B");
            var logo = engine.Inputs[1];
            Check(engine.ResolveInput("2") == logo, "Input=2 finds input number 2");
            Check(engine.ResolveInput(logo.Key) == logo, "Input=<key> finds the input by its key");
            Check(engine.ResolveInput("logo") == logo, "Input=<title> finds the input by title, any case");
            Check(engine.ResolveInput("nope") == null && engine.ResolveInput("") == null, "unknown input finds nothing");

            engine.ExecuteApiFunction("PreviewInput", "Input=Cam%20B");
            Check(engine.PreviewInput?.Title == "Cam B", "PreviewInput accepts a title");
        }

        private static void PreviewNextPreviousWraps()
        {
            var engine = EngineWith("One", "Two", "Three");
            engine.SetPreview(3);
            engine.ExecuteApiFunction("PreviewInputNext");
            Check(engine.PreviewInput?.Number == 1, "PreviewInputNext wraps from the last input to the first");
            engine.ExecuteApiFunction("PreviewInputPrevious");
            Check(engine.PreviewInput?.Number == 3, "PreviewInputPrevious wraps from the first input to the last");
            engine.ExecuteApiFunction("PreviewInputPrevious");
            Check(engine.PreviewInput?.Number == 2, "PreviewInputPrevious steps back one");
        }

        private static void PlaybackFunctions()
        {
            var engine = EngineWith("Clip");
            var clip = engine.Inputs[0];
            engine.ExecuteApiFunction("Pause", "Input=1");
            Check(!clip.IsPlaying, "Pause stops the input");
            engine.ExecuteApiFunction("PlayPause", "Input=1");
            Check(clip.IsPlaying, "PlayPause toggles it back on");
            engine.ExecuteApiFunction("LoopOff", "Input=1");
            Check(!clip.IsLoop, "LoopOff clears looping");
            engine.ExecuteApiFunction("LoopOn", "Input=Clip");
            Check(clip.IsLoop, "LoopOn sets looping");
        }

        private static void AudioToggleFunction()
        {
            var engine = EngineWith("Mic");
            var mic = engine.Inputs[0];
            mic.IsMuted = false;
            engine.ExecuteApiFunction("Audio", "Input=1");
            Check(mic.IsMuted, "Audio toggles an input's mute on");
            engine.ExecuteApiFunction("Audio", "Input=1");
            Check(!mic.IsMuted, "Audio toggles it off again");
            bool master = engine.MasterMuted;
            engine.ExecuteApiFunction("MasterAudio");
            Check(engine.MasterMuted != master, "MasterAudio toggles the master mute");
        }

        private sealed class FakeFrames : IFrameSource
        {
            public bool TryGetFrame(out byte[] buffer, out int width, out int height)
            {
                width = 4;
                height = 2;
                buffer = new byte[width * height * 4];
                for (int i = 0; i < buffer.Length; i += 4) { buffer[i] = 255; buffer[i + 3] = 255; } // blue, opaque
                return true;
            }
        }

        private static void SnapshotWritesPng()
        {
            var engine = EngineWith("X");
            string path = Path.Combine(Path.GetTempPath(), $"openmiks_snap_{Guid.NewGuid():N}.png");
            Check(engine.SaveSnapshot(path) == null, "Snapshot without a program frame fails cleanly");

            engine.ProgramFrames = new FakeFrames();
            try
            {
                string? saved = engine.SaveSnapshot(path);
                Check(saved == path && File.Exists(path), "Snapshot writes the program frame to the given file");
                byte[] head = File.ReadAllBytes(path).Take(8).ToArray();
                Check(head.SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }), "the snapshot is a PNG");

                string defaultName = Path.GetFileName(ProductionEngine.SnapshotFileName(new DateTime(2026, 12, 22, 9, 5, 7, 42)));
                Check(defaultName == "Snapshot 2026-12-22 09-05-07-042.png", $"default snapshot name is timestamped ({defaultName})");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
