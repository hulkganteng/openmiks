using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio.Midi;

namespace Openmiks.Services
{
    // MIDI controllers and XInput gamepads as shortcut sources (vMix Settings > Shortcuts
    // accepts MIDI and gamepad "keys"). Each press becomes a gesture string, e.g.
    // "MIDI Note 60 Ch1", "MIDI CC 7 Ch1", "Pad1 A", and is raised on the UI thread.
    public sealed class ControlSurfaceInput : IDisposable
    {
        // value / previous: the CC position 0..127 now and before (null for buttons and notes).
        public event Action<string, int?, int?>? GesturePressed;

        private readonly Dispatcher _dispatcher;
        private readonly List<MidiIn> _midi = new();
        private readonly Dictionary<string, int> _lastCc = new();
        private readonly DispatcherTimer _padTimer;
        private readonly ushort[] _padButtons = new ushort[4];
        private readonly bool[] _padConnected = new bool[4];

        public IReadOnlyList<string> MidiDevices { get; private set; } = Array.Empty<string>();
        public string LastError { get; private set; } = string.Empty;

        public ControlSurfaceInput(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
            _padTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(25), DispatcherPriority.Input, (_, _) => PollPads(), dispatcher);
            _padTimer.Stop();
        }

        public void Start()
        {
            OpenMidi();
            _padTimer.Start();
        }

        // ---------- MIDI ----------
        public static string MidiGesture(bool isNote, int number, int channel) =>
            $"MIDI {(isNote ? "Note" : "CC")} {number} Ch{channel}";

        private void OpenMidi()
        {
            var names = new List<string>();
            try
            {
                for (int i = 0; i < MidiIn.NumberOfDevices; i++)
                {
                    try
                    {
                        var dev = new MidiIn(i);
                        dev.MessageReceived += OnMidi;
                        dev.Start();
                        _midi.Add(dev);
                        names.Add(MidiIn.DeviceInfo(i).ProductName);
                    }
                    catch (Exception ex)
                    {
                        LastError = $"MIDI device {i}: {ex.Message}"; // usually in use by another app
                    }
                }
            }
            catch (Exception ex)
            {
                LastError = $"MIDI: {ex.Message}";
            }
            MidiDevices = names;
        }

        private void OnMidi(object? sender, MidiInMessageEventArgs e)
        {
            switch (e.MidiEvent)
            {
                case NoteOnEvent on when on.Velocity > 0:
                    Raise(MidiGesture(true, on.NoteNumber, on.Channel), null, null);
                    break;
                case ControlChangeEvent cc:
                    string g = MidiGesture(false, (int)cc.Controller, cc.Channel);
                    int v = cc.ControllerValue;
                    int prev;
                    lock (_lastCc)
                    {
                        prev = _lastCc.GetValueOrDefault(g, -1);
                        _lastCc[g] = v;
                    }
                    if (v != prev) Raise(g, v, prev < 0 ? null : prev);
                    break;
            }
        }

        // ---------- XInput gamepads ----------
        [StructLayout(LayoutKind.Sequential)]
        private struct XInputGamepad
        {
            public ushort wButtons;
            public byte bLeftTrigger, bRightTrigger;
            public short sThumbLX, sThumbLY, sThumbRX, sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct XInputState
        {
            public uint dwPacketNumber;
            public XInputGamepad Gamepad;
        }

        [DllImport("xinput1_4.dll")]
        private static extern uint XInputGetState(uint userIndex, out XInputState state);

        private static readonly (ushort Mask, string Name)[] PadButtons =
        {
            (0x0001, "DPadUp"), (0x0002, "DPadDown"), (0x0004, "DPadLeft"), (0x0008, "DPadRight"),
            (0x0010, "Start"), (0x0020, "Back"), (0x0040, "LeftStick"), (0x0080, "RightStick"),
            (0x0100, "LB"), (0x0200, "RB"), (0x1000, "A"), (0x2000, "B"), (0x4000, "X"), (0x8000, "Y"),
        };

        // Triggers count as buttons once pressed past halfway.
        public const ushort LeftTriggerBit = 0x0400, RightTriggerBit = 0x0800;

        // Buttons that went down between two polls, as gestures ("Pad1 A", "Pad2 LT").
        public static IEnumerable<string> PadGestures(int padIndex, ushort before, ushort now)
        {
            ushort pressed = (ushort)(now & ~before);
            foreach (var (mask, name) in PadButtons)
                if ((pressed & mask) != 0) yield return $"Pad{padIndex + 1} {name}";
            if ((pressed & LeftTriggerBit) != 0) yield return $"Pad{padIndex + 1} LT";
            if ((pressed & RightTriggerBit) != 0) yield return $"Pad{padIndex + 1} RT";
        }

        private int _pollCount;

        private void PollPads()
        {
            _pollCount++;
            for (uint i = 0; i < 4; i++)
            {
                // A missing pad costs a device query each poll; check absent ones once a second.
                if (!_padConnected[i] && _pollCount % 40 != 0) continue;
                uint r;
                XInputState s;
                try { r = XInputGetState(i, out s); }
                catch (DllNotFoundException) { _padTimer.Stop(); return; }
                _padConnected[i] = r == 0;
                if (r != 0) { _padButtons[i] = 0; continue; }

                ushort buttons = s.Gamepad.wButtons;
                if (s.Gamepad.bLeftTrigger > 128) buttons |= LeftTriggerBit;
                if (s.Gamepad.bRightTrigger > 128) buttons |= RightTriggerBit;
                foreach (var g in PadGestures((int)i, _padButtons[i], buttons)) GesturePressed?.Invoke(g, null, null);
                _padButtons[i] = buttons;
            }
        }

        private void Raise(string gesture, int? value, int? previous) =>
            _dispatcher.BeginInvoke(() => GesturePressed?.Invoke(gesture, value, previous));

        public void Dispose()
        {
            _padTimer.Stop();
            foreach (var m in _midi)
            {
                try { m.Stop(); m.Dispose(); } catch { }
            }
            _midi.Clear();
        }
    }
}
