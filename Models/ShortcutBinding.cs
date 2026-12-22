using System.Windows.Input;

namespace Openmiks.Models
{
    // One row of vMix's Settings > Shortcuts: a key gesture that runs an API function.
    public sealed class ShortcutBinding
    {
        public string Key { get; set; } = string.Empty;      // e.g. "F1", "Shift+3", "Ctrl+Alt+S"
        public string Function { get; set; } = string.Empty; // vMix API function name, or Shortcuts.FullscreenFunction
        public string Input { get; set; } = string.Empty;    // number, key or title; blank = none
        public string Value { get; set; } = string.Empty;

        public ShortcutBinding Clone() => new() { Key = Key, Function = Function, Input = Input, Value = Value };
    }

    public static class Shortcuts
    {
        // Handled by the main window, not the engine: it owns the fullscreen output.
        public const string FullscreenFunction = "Fullscreen";

        // Offered in the shortcut editor; any other API name can still be typed in.
        public static readonly IReadOnlyList<string> KnownFunctions = new[]
        {
            "Cut", "Fade", "Zoom", "Wipe", "Slide", "Fly", "Merge", "VerticalWipe", "CubeZoom", "BarnDoor",
            "Stinger1", "Stinger2", "Stinger3", "Stinger4",
            "PreviewInput", "ActiveInput", "QuickPlay", "PreviewInputNext", "PreviewInputPrevious",
            "OverlayInput1", "OverlayInput2", "OverlayInput3", "OverlayInput4",
            "OverlayInput5", "OverlayInput6", "OverlayInput7", "OverlayInput8",
            "OverlayInput1In", "OverlayInput1Out", "OverlayInput2In", "OverlayInput2Out",
            "OverlayInput3In", "OverlayInput3Out", "OverlayInput4In", "OverlayInput4Out", "OverlayInputAllOff",
            "Play", "Pause", "PlayPause", "Restart", "LoopOn", "LoopOff",
            "Audio", "AudioOn", "AudioOff", "MasterAudio", "SetVolume",
            "StartStopRecording", "StartRecording", "StopRecording",
            "StartStopStreaming", "StartStreaming", "StopStreaming",
            "FadeToBlack", "Snapshot", FullscreenFunction,
            "SetLayer", "LayerOn", "LayerOff", "MultiViewOverlay", "SetLayerPosition",
            "SetCCBrightness", "SetCCContrast", "SetCCSaturation", "SetCCHue", "SetCCGamma", "ResetCC",
            "SetGain", "SetAudioDelay", "AudioBusOn", "AudioBusOff", "AudioAuto", "AudioAutoOn", "AudioAutoOff",
            "SetText", "SetPosition", "MarkIn", "MarkOut", "MarkReset",
            "SetCountdown", "StartCountdown", "PauseCountdown", "StopCountdown",
            "StartMultiCorder", "StopMultiCorder", "StartStopMultiCorder",
            "PTZLeft", "PTZRight", "PTZUp", "PTZDown", "PTZStop", "PTZZoomIn", "PTZZoomOut", "PTZRecallPreset",
        };

        // The keys Openmiks always had: Space/Enter transitions, F1-F8 overlays, F11 fullscreen,
        // 1-9 to Preview and Shift+1-9 to Program.
        public static List<ShortcutBinding> Defaults()
        {
            var list = new List<ShortcutBinding>
            {
                new() { Key = "Space", Function = "Cut" },
                new() { Key = "Enter", Function = "Fade" },
            };
            for (int i = 1; i <= 8; i++) list.Add(new() { Key = $"F{i}", Function = $"OverlayInput{i}" });
            list.Add(new() { Key = "F11", Function = FullscreenFunction });
            for (int i = 1; i <= 9; i++) list.Add(new() { Key = $"{i}", Function = "PreviewInput", Input = $"{i}" });
            for (int i = 1; i <= 9; i++) list.Add(new() { Key = $"Shift+{i}", Function = "ActiveInput", Input = $"{i}" });
            return list;
        }

        // Readable, stable name for a key press; null for a bare modifier (not a shortcut on its own).
        public static string? Gesture(Key key, ModifierKeys modifiers)
        {
            string? name = key switch
            {
                Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
                    or Key.LWin or Key.RWin or Key.System or Key.None or Key.ImeProcessed => null,
                Key.Enter => "Enter",            // Key.Return shares the value and would print as "Return"
                >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
                Key.Next => "PageDown",
                Key.Prior => "PageUp",
                Key.Capital => "CapsLock",
                _ => key.ToString(),
            };
            if (name == null) return null;

            var parts = new List<string>(4);
            if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            parts.Add(name);
            return string.Join("+", parts);
        }

        public static ShortcutBinding? Find(IEnumerable<ShortcutBinding>? bindings, string? gesture)
        {
            if (bindings == null || string.IsNullOrEmpty(gesture)) return null;
            return bindings.FirstOrDefault(b => string.Equals(b.Key, gesture, StringComparison.OrdinalIgnoreCase)
                                                && !string.IsNullOrWhiteSpace(b.Function));
        }

        // Query string for ProductionEngine.ExecuteApiFunction, the same shape the HTTP API passes.
        // controlValue (a MIDI CC position 0..127) fills {value}, {percent} (0..100) and
        // {fader} (0..255, for SetFader) in the Value, so a fader can drive volume or the T-bar.
        public static string ToApiParameters(ShortcutBinding b, int? controlValue = null)
        {
            var parts = new List<string>(2);
            if (!string.IsNullOrWhiteSpace(b.Input)) parts.Add("Input=" + Uri.EscapeDataString(b.Input.Trim()));
            string value = controlValue is { } cv ? FillPlaceholders(b.Value, cv) : b.Value;
            if (!string.IsNullOrEmpty(value)) parts.Add("Value=" + Uri.EscapeDataString(value));
            return string.Join("&", parts);
        }

        public static bool HasPlaceholder(string? value) =>
            !string.IsNullOrEmpty(value) && (value.Contains("{value}", StringComparison.OrdinalIgnoreCase)
                || value.Contains("{percent}", StringComparison.OrdinalIgnoreCase)
                || value.Contains("{fader}", StringComparison.OrdinalIgnoreCase));

        public static string FillPlaceholders(string value, int cc)
        {
            cc = Math.Clamp(cc, 0, 127);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return value.Replace("{value}", cc.ToString(inv), StringComparison.OrdinalIgnoreCase)
                        .Replace("{percent}", Math.Round(cc * 100.0 / 127).ToString(inv), StringComparison.OrdinalIgnoreCase)
                        .Replace("{fader}", Math.Round(cc * 255.0 / 127).ToString(inv), StringComparison.OrdinalIgnoreCase);
        }

        // Keys, notes and pad buttons always run. A MIDI CC runs on every move when its Value
        // uses a placeholder (a fader), otherwise once as it crosses 64 upwards (a button).
        public static bool ShouldRun(ShortcutBinding b, int? value, int? previous)
        {
            if (value == null) return true;
            if (HasPlaceholder(b.Value)) return true;
            return value >= 64 && (previous ?? 0) < 64;
        }

        public static List<string> DuplicateKeys(IEnumerable<ShortcutBinding> bindings) =>
            bindings.Where(b => !string.IsNullOrWhiteSpace(b.Key))
                    .GroupBy(b => b.Key, StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.First().Key)
                    .ToList();
    }
}
