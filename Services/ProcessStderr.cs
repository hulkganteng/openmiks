using System.Diagnostics;
using System.IO;

namespace Openmiks.Services
{
    // Reads a child process's redirected stderr line by line on its own background thread.
    // Process.BeginErrorReadLine looks asynchronous, but on Windows the redirected pipe is
    // synchronous, so each reader pins a thread-pool thread for the life of the process. With
    // several ffmpeg decoders, a camera and an encoder that used up the pool's threads, and
    // everything else that needs the pool (async pipes, timers) stalled for seconds.
    public static class ProcessStderr
    {
        public static Thread Pump(Process process, Action<string> onLine, string name)
        {
            var reader = process.StandardError;
            var thread = new Thread(() =>
            {
                try
                {
                    string? line;
                    while ((line = reader.ReadLine()) != null) onLine(line);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
                {
                    // process gone or disposed
                }
            })
            { IsBackground = true, Name = $"stderr:{name}" };
            thread.Start();
            return thread;
        }
    }
}
