namespace Openmiks.Services
{
    // Turns ffmpeg's terse errors ("Error opening output ...: I/O error") into what the operator
    // should check, with YouTube-specific causes. The raw ffmpeg line is kept at the end.
    public static class StreamErrorExplainer
    {
        public static bool IsEncoderFailure(IReadOnlyList<string> lines) =>
            lines.Any(l => Contains(l, "Error while opening encoder") || Contains(l, "Could not open encoder")
                        || Contains(l, "Error initializing output stream")
                        || Contains(l, "qsv") || Contains(l, "nvenc") || Contains(l, "nvcuda") || Contains(l, "amf"));

        public static string Explain(string maskedTarget, IReadOnlyList<string> lines, bool wasLive, string lastError)
        {
            bool youtube = Contains(maskedTarget, "youtube.com");
            string all = string.Join("\n", lines.Append(lastError));
            string raw = string.IsNullOrWhiteSpace(lastError) ? string.Empty : $"\n\nDetail ffmpeg: {lastError}";

            if (Contains(all, "Failed to resolve hostname") || Contains(all, "getaddrinfo") || Contains(all, "No such host"))
                return "Tidak bisa menemukan server streaming (DNS). Periksa koneksi internet, lalu coba lagi." + raw;

            if (Contains(all, "Connection refused") || Contains(all, "timed out") || Contains(all, "10060") || Contains(all, "10061")
                || Contains(all, "Network is unreachable"))
                return (youtube
                        ? "Tidak bisa terhubung ke server YouTube. Periksa internet. Jika jaringan (kantor/sekolah/hotspot) memblokir, " +
                          "ganti URL ke rtmps://a.rtmps.youtube.com:443/live2 (port 443) atau sebaliknya ke rtmp://a.rtmp.youtube.com/live2."
                        : "Tidak bisa terhubung ke server streaming. Periksa internet dan URL server.") + raw;

            if (IsEncoderFailure(lines))
                return "Encoder video gagal dibuka. Openmiks sudah mencoba beralih ke encoder CPU (x264); " +
                       "jika tetap gagal, pilih Encoder: x264 (CPU) di Settings > Streaming." + raw;

            if (wasLive)
                return (youtube
                        ? "Koneksi ke YouTube terputus dan tidak bisa disambung lagi setelah beberapa percobaan. " +
                          "Periksa internet; jika upload tidak stabil, turunkan bitrate di Settings > Streaming."
                        : "Koneksi ke server terputus dan tidak bisa disambung lagi. Periksa internet.") + raw;

            if (Contains(all, "Error opening output") || Contains(all, "I/O error") || Contains(all, "End of file"))
                return (youtube
                        ? "YouTube menolak stream. Penyebab paling umum:\n" +
                          "• Stream key salah, terpotong, atau sudah di-reset. Salin ulang dari YouTube Studio > Buat > Siaran langsung > Streaming.\n" +
                          "• Fitur live belum aktif di channel (aktivasi pertama bisa makan waktu hingga 24 jam; nomor HP harus terverifikasi).\n" +
                          "• Channel sedang dibatasi untuk live streaming."
                        : "Server menolak stream. Periksa URL server dan stream key.") + raw;

            return (string.IsNullOrWhiteSpace(lastError) ? "Streaming berhenti tanpa pesan dari ffmpeg." : lastError) +
                   $"\n\nLog: {StreamingEngine.LogPath}";
        }

        private static bool Contains(string text, string part) => text.Contains(part, StringComparison.OrdinalIgnoreCase);
    }
}
