using System.IO;
using System.Runtime.InteropServices;

namespace Openmiks.Services
{
    // Finds the NDI runtime (NDI Tools / NDI Runtime installer, or the copy vMix ships).
    public static class NdiRuntime
    {
        public const string LibraryName = "Processing.NDI.Lib.x64.dll";

        public static IEnumerable<string> CandidatePaths()
        {
            foreach (var env in new[] { "NDI_RUNTIME_DIR_V6", "NDI_RUNTIME_DIR_V5", "NDI_RUNTIME_DIR_V4" })
            {
                string? dir = Environment.GetEnvironmentVariable(env);
                if (!string.IsNullOrWhiteSpace(dir)) yield return Path.Combine(dir, LibraryName);
            }
            yield return Path.Combine(AppContext.BaseDirectory, LibraryName);
            yield return @"C:\Program Files\NDI\NDI 6 Runtime\v6\" + LibraryName;
            yield return @"C:\Program Files\NDI\NDI 5 Runtime\v5\" + LibraryName;
            yield return @"C:\Program Files\NDI\NDI 6 Tools\Runtime\" + LibraryName;
            yield return @"C:\Program Files (x86)\vMix\ndi\x64\" + LibraryName;
        }

        public static string? FindLibrary() => CandidatePaths().FirstOrDefault(File.Exists);
    }

    // NDI output of the Program frame (vMix Settings > Outputs / NDI). Talks to the NDI
    // runtime through its C API, loaded at run time so Openmiks still starts without it.
    // Video only; Program audio is not sent over NDI yet.
    public sealed class NdiOutput : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct SendCreate
        {
            public IntPtr p_ndi_name;
            public IntPtr p_groups;
            [MarshalAs(UnmanagedType.U1)] public bool clock_video;
            [MarshalAs(UnmanagedType.U1)] public bool clock_audio;
        }

        // NDIlib_video_frame_v2_t (x64: 72 bytes; Sequential gives the C alignment).
        [StructLayout(LayoutKind.Sequential)]
        private struct VideoFrameV2
        {
            public int xres;
            public int yres;
            public uint FourCC;
            public int frame_rate_N;
            public int frame_rate_D;
            public float picture_aspect_ratio;
            public int frame_format_type;
            public long timecode;
            public IntPtr p_data;
            public int line_stride_in_bytes;
            public IntPtr p_metadata;
            public long timestamp;
        }

        public const uint FourCcBgrx = 'B' | ('G' << 8) | ('R' << 16) | ((uint)'X' << 24);
        private const int ProgressiveFormat = 1;
        private const long SynthesizeTimecode = long.MaxValue;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] [return: MarshalAs(UnmanagedType.U1)] private delegate bool InitializeFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr SendCreateFn(ref SendCreate create);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SendVideoFn(IntPtr instance, ref VideoFrameV2 frame);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void SendDestroyFn(IntPtr instance);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int ConnectionsFn(IntPtr instance, uint timeoutMs);

        private IntPtr _lib, _sender, _namePtr;
        private SendVideoFn? _sendVideo;
        private SendDestroyFn? _destroy;
        private ConnectionsFn? _connections;
        private Thread? _thread;
        private volatile bool _run;

        public string LastError { get; private set; } = string.Empty;
        public bool IsRunning => _run;
        public string SourceName { get; private set; } = string.Empty;
        public long FramesSent;

        public int Connections => _run && _connections != null && _sender != IntPtr.Zero ? _connections(_sender, 0) : 0;

        public static int StructSize => Marshal.SizeOf<VideoFrameV2>();

        public bool Start(string name, IFrameSource frames, int fps)
        {
            Stop();
            LastError = string.Empty;
            string? path = NdiRuntime.FindLibrary();
            if (path == null)
            {
                LastError = "NDI runtime not installed (install NDI Tools or the NDI Runtime from ndi.video).";
                return false;
            }
            try
            {
                _lib = NativeLibrary.Load(path);
                T Fn<T>(string export) where T : Delegate =>
                    Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_lib, export));

                if (!Fn<InitializeFn>("NDIlib_initialize")())
                {
                    LastError = "NDI could not initialise (CPU not supported?).";
                    Stop();
                    return false;
                }
                var create = Fn<SendCreateFn>("NDIlib_send_create");
                _sendVideo = Fn<SendVideoFn>("NDIlib_send_send_video_v2");
                _destroy = Fn<SendDestroyFn>("NDIlib_send_destroy");
                _connections = Fn<ConnectionsFn>("NDIlib_send_get_no_connections");

                SourceName = string.IsNullOrWhiteSpace(name) ? "Openmiks - Program" : name.Trim();
                _namePtr = Marshal.StringToCoTaskMemUTF8(SourceName);
                var desc = new SendCreate { p_ndi_name = _namePtr, p_groups = IntPtr.Zero, clock_video = true, clock_audio = false };
                _sender = create(ref desc);
                if (_sender == IntPtr.Zero)
                {
                    LastError = "NDI sender could not be created.";
                    Stop();
                    return false;
                }

                _run = true;
                fps = Math.Clamp(fps, 1, 60);
                _thread = new Thread(() => Pump(frames, fps)) { IsBackground = true, Name = "ndi-out" };
                _thread.Start();
                return true;
            }
            catch (Exception ex)
            {
                LastError = $"NDI: {ex.Message}";
                Stop();
                return false;
            }
        }

        // clock_video makes send_video block to the frame rate, so this loop paces itself.
        private void Pump(IFrameSource frames, int fps)
        {
            byte[] copy = Array.Empty<byte>();
            while (_run)
            {
                if (!frames.TryGetFrame(out byte[] buf, out int w, out int h) || w <= 0 || h <= 0 || buf.Length < w * h * 4)
                {
                    Thread.Sleep(1000 / fps);
                    continue;
                }
                if (copy.Length != w * h * 4) copy = new byte[w * h * 4];
                Buffer.BlockCopy(buf, 0, copy, 0, copy.Length);
                var handle = GCHandle.Alloc(copy, GCHandleType.Pinned);
                try
                {
                    var frame = new VideoFrameV2
                    {
                        xres = w, yres = h, FourCC = FourCcBgrx,
                        frame_rate_N = fps * 1000, frame_rate_D = 1000,
                        picture_aspect_ratio = (float)w / h,
                        frame_format_type = ProgressiveFormat,
                        timecode = SynthesizeTimecode,
                        p_data = handle.AddrOfPinnedObject(),
                        line_stride_in_bytes = w * 4,
                    };
                    _sendVideo!(_sender, ref frame);
                    Interlocked.Increment(ref FramesSent);
                }
                catch (Exception ex)
                {
                    LastError = $"NDI send: {ex.Message}";
                    _run = false;
                }
                finally
                {
                    handle.Free();
                }
            }
        }

        public void Stop()
        {
            _run = false;
            try { _thread?.Join(1000); } catch { }
            _thread = null;
            if (_sender != IntPtr.Zero) { try { _destroy?.Invoke(_sender); } catch { } _sender = IntPtr.Zero; }
            if (_namePtr != IntPtr.Zero) { Marshal.FreeCoTaskMem(_namePtr); _namePtr = IntPtr.Zero; }
            // The runtime stays loaded: NDIlib_destroy/FreeLibrary while other NDI objects live is unsafe.
        }

        public void Dispose() => Stop();
    }
}
