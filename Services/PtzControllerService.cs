using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace Openmiks.Services
{
    public enum PtzProtocol
    {
        ViscaUdp,
        ViscaTcp,
        SonyCgi,
        PtzOpticsHttp
    }

    public class PtzControllerService
    {
        // Standard VISCA over IP uses UDP port 52381 (Sony / Panasonic / PTZOptics)
        public const int DefaultViscaPort = 52381;

        private static int _sequence;

        // "192.168.1.10" (Sony VISCA over IP, UDP 52381), "192.168.1.10:1259" (raw VISCA over
        // UDP, e.g. PTZOptics) or "tcp://192.168.1.10:5678" (raw VISCA over TCP).
        public readonly record struct PtzTarget(string Host, int Port, bool Tcp, bool SonyHeader);

        public static PtzTarget ParseAddress(string address, int defaultPort = DefaultViscaPort)
        {
            string a = address.Trim();
            bool tcp = a.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase);
            if (tcp) a = a[6..];
            else if (a.StartsWith("udp://", StringComparison.OrdinalIgnoreCase)) a = a[6..];
            int port = tcp ? 5678 : defaultPort;
            int colon = a.LastIndexOf(':');
            if (colon > 0 && int.TryParse(a[(colon + 1)..], out int p) && p is > 0 and < 65536)
            {
                port = p;
                a = a[..colon];
            }
            return new PtzTarget(a, port, tcp, SonyHeader: !tcp && port == DefaultViscaPort);
        }

        // Sony's VISCA-over-IP framing: 01 00 | payload length (2) | sequence (4) | payload.
        // The camera expects the sequence number to change; a repeated one may be ignored.
        public static byte[] BuildPacket(byte[] command, bool sonyHeader, uint sequence)
        {
            if (!sonyHeader) return command;
            byte[] packet = new byte[8 + command.Length];
            packet[0] = 0x01;
            packet[1] = 0x00;
            packet[2] = (byte)(command.Length >> 8);
            packet[3] = (byte)(command.Length & 0xFF);
            packet[4] = (byte)(sequence >> 24);
            packet[5] = (byte)(sequence >> 16);
            packet[6] = (byte)(sequence >> 8);
            packet[7] = (byte)sequence;
            Buffer.BlockCopy(command, 0, packet, 8, command.Length);
            return packet;
        }

        public static async Task SendViscaCommandAsync(string address, byte[] command, int port = DefaultViscaPort)
        {
            if (string.IsNullOrWhiteSpace(address)) return;

            try
            {
                var target = ParseAddress(address, port);
                byte[] packet = BuildPacket(command, target.SonyHeader, (uint)Interlocked.Increment(ref _sequence));
                if (target.Tcp)
                {
                    using var tcp = new TcpClient();
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await tcp.ConnectAsync(target.Host, target.Port, cts.Token);
                    await tcp.GetStream().WriteAsync(packet, cts.Token);
                }
                else
                {
                    using var udp = new UdpClient();
                    await udp.SendAsync(packet, packet.Length, target.Host, target.Port);
                }
                LastError = string.Empty;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                System.Diagnostics.Debug.WriteLine($"VISCA command error: {ex.Message}");
            }
        }

        public static string LastError { get; private set; } = string.Empty;

        // VISCA: Pan/Tilt Drive (81 01 06 01 pan_speed tilt_speed pan_dir tilt_dir FF)
        public static Task PanTiltAsync(string ip, int panSpeed, int tiltSpeed, int panDir, int tiltDir, int port = DefaultViscaPort)
        {
            byte[] cmd = new byte[] {
                0x81, 0x01, 0x06, 0x01,
                (byte)Math.Clamp(panSpeed, 1, 24),
                (byte)Math.Clamp(tiltSpeed, 1, 20),
                (byte)panDir, (byte)tiltDir,
                0xFF
            };
            return SendViscaCommandAsync(ip, cmd, port);
        }

        public static Task StopPanTiltAsync(string ip, int port = DefaultViscaPort) => PanTiltAsync(ip, 0, 0, 0x03, 0x03, port);
        public static Task PanLeftAsync(string ip, int speed = 12, int port = DefaultViscaPort) => PanTiltAsync(ip, speed, speed, 0x01, 0x03, port);
        public static Task PanRightAsync(string ip, int speed = 12, int port = DefaultViscaPort) => PanTiltAsync(ip, speed, speed, 0x02, 0x03, port);
        public static Task TiltUpAsync(string ip, int speed = 12, int port = DefaultViscaPort) => PanTiltAsync(ip, speed, speed, 0x03, 0x01, port);
        public static Task TiltDownAsync(string ip, int speed = 12, int port = DefaultViscaPort) => PanTiltAsync(ip, speed, speed, 0x03, 0x02, port);

        // Zoom: 81 01 04 07 2X FF (Tele / Zoom In), 81 01 04 07 3X FF (Wide / Zoom Out), 81 01 04 07 00 FF (Stop)
        public static Task ZoomInAsync(string ip, int speed = 5, int port = DefaultViscaPort) =>
            SendViscaCommandAsync(ip, new byte[] { 0x81, 0x01, 0x04, 0x07, (byte)(0x20 | (Math.Clamp(speed, 0, 7) & 0x07)), 0xFF }, port);

        public static Task ZoomOutAsync(string ip, int speed = 5, int port = DefaultViscaPort) =>
            SendViscaCommandAsync(ip, new byte[] { 0x81, 0x01, 0x04, 0x07, (byte)(0x30 | (Math.Clamp(speed, 0, 7) & 0x07)), 0xFF }, port);

        public static Task ZoomStopAsync(string ip, int port = DefaultViscaPort) =>
            SendViscaCommandAsync(ip, new byte[] { 0x81, 0x01, 0x04, 0x07, 0x00, 0xFF }, port);

        // Focus commands (81 01 04 38 02 FF Auto, 81 01 04 38 03 FF Manual)
        public static Task FocusAutoAsync(string ip, int port = DefaultViscaPort) =>
            SendViscaCommandAsync(ip, new byte[] { 0x81, 0x01, 0x04, 0x38, 0x02, 0xFF }, port);

        public static Task FocusManualAsync(string ip, int port = DefaultViscaPort) =>
            SendViscaCommandAsync(ip, new byte[] { 0x81, 0x01, 0x04, 0x38, 0x03, 0xFF }, port);

        public static Task FocusNearAsync(string ip, int speed = 2, int port = DefaultViscaPort) =>
            SendViscaCommandAsync(ip, new byte[] { 0x81, 0x01, 0x04, 0x08, (byte)(0x30 | (Math.Clamp(speed, 0, 7) & 0x07)), 0xFF }, port);

        public static Task FocusFarAsync(string ip, int speed = 2, int port = DefaultViscaPort) =>
            SendViscaCommandAsync(ip, new byte[] { 0x81, 0x01, 0x04, 0x08, (byte)(0x20 | (Math.Clamp(speed, 0, 7) & 0x07)), 0xFF }, port);

        public static Task FocusStopAsync(string ip, int port = DefaultViscaPort) =>
            SendViscaCommandAsync(ip, new byte[] { 0x81, 0x01, 0x04, 0x08, 0x00, 0xFF }, port);

        // Presets: Recall (0x02), Store (0x01), Clear (0x00)
        public static Task RecallPresetAsync(string ip, int presetNumber, int port = DefaultViscaPort) =>
            SendViscaCommandAsync(ip, new byte[] { 0x81, 0x01, 0x04, 0x3F, 0x02, (byte)Math.Clamp(presetNumber, 0, 255), 0xFF }, port);

        public static Task StorePresetAsync(string ip, int presetNumber, int port = DefaultViscaPort) =>
            SendViscaCommandAsync(ip, new byte[] { 0x81, 0x01, 0x04, 0x3F, 0x01, (byte)Math.Clamp(presetNumber, 0, 255), 0xFF }, port);

        public static Task ClearPresetAsync(string ip, int presetNumber, int port = DefaultViscaPort) =>
            SendViscaCommandAsync(ip, new byte[] { 0x81, 0x01, 0x04, 0x3F, 0x00, (byte)Math.Clamp(presetNumber, 0, 255), 0xFF }, port);

        // HTTP / CGI Control for Sony and PTZOptics
        public static async Task SendCgiCommandAsync(string ip, string pathAndQuery, int port = 80)
        {
            if (string.IsNullOrWhiteSpace(ip)) return;
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
                string url = $"http://{ip}:{port}/{pathAndQuery.TrimStart('/')}";
                await http.GetAsync(url);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"CGI command error: {ex.Message}");
            }
        }
    }
}
