using System.IO;
using System.Text.Json;

namespace Openmiks.Models
{
    public class VMixConfiguration
    {
        // Capture / transport flags used by the ffmpeg-based engines
        public string FfmpegPath { get; set; } = string.Empty;      // empty = auto-detect (vMix\streaming\ffmpeg6.exe, then PATH)
        public bool EnableNdi { get; set; } = false;                // NDI runtime is third-party; off until installed
        public string NdiOutputName { get; set; } = "Openmiks - Program";
        public bool EnableSrt { get; set; } = true;                 // live SRT output rides on ffmpeg's srt:// writer

        // Display / Output
        public string OutputResolution { get; set; } = "1920x1080";
        public string FrameRate { get; set; } = "59.94p";
        public string AspectRatio { get; set; } = "16:9";
        public int FullscreenMonitorIndex { get; set; } = 0;
        public string VideoRenderer { get; set; } = "Direct3D 11";

        // Recording
        public string RecordingFolder { get; set; } = string.Empty;
        public string RecordingFormat { get; set; } = "MP4";
        public int RecordingBitrateKbps { get; set; } = 8000;
        public int RecordingAudioBitrateKbps { get; set; } = 192;
        public bool RecordingAutoSplit { get; set; } = false;

        // Streaming
        public string StreamingService { get; set; } = "Custom RTMP Server";
        // RTMPS (port 443) is YouTube's recommended ingest and gets through more firewalls.
        public string StreamingUrl { get; set; } = "rtmps://a.rtmps.youtube.com:443/live2";
        public string StreamingKey { get; set; } = "";
        public int StreamingBitrateKbps { get; set; } = 6000;
        // "auto" (GPU encoder when one works, else x264), "x264", "qsv", "nvenc" or "amf".
        public string StreamingEncoder { get; set; } = "auto";

        // Audio
        public string AudioMasterDevice { get; set; } = "Default Windows Playback";
        public string AudioBusADevice { get; set; } = "Default Communications Device";
        // "auto" = Windows' default recording device; "" = disabled; otherwise a device name.
        public const string AutoMic = "auto";
        public string MicAuxDevice1 { get; set; } = AutoMic;
        public string MicAuxDevice2 { get; set; } = "";
        // Desktop loopback in the program mix: carries Program video/audio file playback.
        public bool IncludeDesktopAudio { get; set; } = true;
        public int AudioSampleRate { get; set; } = 48000;
        public bool AutoAudioMixing { get; set; } = true;

        // Web Server
        public int WebServerPort { get; set; } = 8088;
        public bool WebServerEnabled { get; set; } = true;
        public string WebServerPassword { get; set; } = "";

        // Performance
        public bool HardwareAcceleration { get; set; } = true;
        public string ProcessPriority { get; set; } = "High";

        // Shortcuts (Settings > Shortcuts). A saved list replaces the defaults whole.
        public List<ShortcutBinding> Shortcuts { get; set; } = Models.Shortcuts.Defaults();

        // MultiCorder: keys of the inputs to ISO-record; empty = every input with live video.
        public List<string> MultiCorderInputKeys { get; set; } = new();

        // Snapshot (Program frame to PNG); empty = Pictures\Openmiks Snapshots
        public string SnapshotFolder { get; set; } = string.Empty;

        public string ResolveSnapshotFolder() =>
            !string.IsNullOrWhiteSpace(SnapshotFolder)
                ? SnapshotFolder
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Openmiks Snapshots");

        public VMixConfiguration()
        {
            try
            {
                string myVideos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                RecordingFolder = Path.Combine(myVideos, "vMixRecordings");
            }
            catch
            {
                RecordingFolder = "C:\\vMixRecordings";
            }
        }

        private static string GetConfigPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string dir = Path.Combine(appData, "Openmiks");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return Path.Combine(dir, "vmix_settings.json");
        }

        public static VMixConfiguration Load()
        {
            try
            {
                string path = GetConfigPath();
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    var cfg = JsonSerializer.Deserialize<VMixConfiguration>(json);
                    if (cfg != null) return cfg;
                }
            }
            catch { }
            return new VMixConfiguration();
        }

        public void Save()
        {
            try
            {
                string path = GetConfigPath();
                string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(path, json);
            }
            catch { }
        }
    }
}
