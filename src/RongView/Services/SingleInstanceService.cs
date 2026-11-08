using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RongView
{
    // The namespace is shared only by this Windows user and interactive session.
    internal static class SingleInstanceService
    {
        internal const string ShowCommand = "__RONGVIEW_SHOW__";
        internal static readonly string Suffix = CreateSuffix();
        internal static string PipeName { get { return "RongView.SingleInstancePipe.v2." + Suffix; } }
        internal static string MutexName { get { return @"Local\RongView.SingleInstance.v2." + Suffix; } }
        private const int MaxMessageBytes = 65536;

        private static string CreateSuffix()
        {
            var data = Environment.GetEnvironmentVariable("RONGVIEW_APPDATA");
            var identity = WindowsIdentity.GetCurrent().User.Value + "|" + Process.GetCurrentProcess().SessionId + "|" +
                (string.IsNullOrWhiteSpace(data) ? "default" : Path.GetFullPath(data).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant());
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-", "").Substring(0, 32);
        }

        internal static Mutex CreateMutex(out bool created)
        {
            var security = new MutexSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new MutexAccessRule(WindowsIdentity.GetCurrent().User, MutexRights.FullControl, AccessControlType.Allow));
            return new Mutex(true, MutexName, out created, security);
        }

        internal static NamedPipeServerStream CreateServer()
        {
            var security = new PipeSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
            return new NamedPipeServerStream(PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 4096, 4096, security);
        }

        internal static bool TryForward(string path, out string error)
        {
            error = null;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var sent = false;
                try
                {
                    using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
                    {
                        client.Connect(650);
                        uint processId;
                        if (NativeMethods.GetNamedPipeServerProcessId(client.SafePipeHandle, out processId))
                            NativeMethods.AllowSetForegroundWindow(processId);
                        // Once writing begins, never retry a possibly accepted request.
                        sent = true;
                        WriteMessage(client, path, 1500);
                        if (ReadMessage(client, 2000) != "ACCEPTED") throw new IOException("The existing window did not accept the request.");
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException) && !(ex is TimeoutException) && !(ex is UnauthorizedAccessException)) throw;
                    error = ex.Message;
                    RongViewDiagnostics.LogException("SingleInstance.Forward", ex);
                    if (sent || ex is UnauthorizedAccessException) break;
                    if (attempt < 2) Thread.Sleep(100 * (attempt + 1));
                }
            }
            return false;
        }

        internal static string ReadMessage(Stream stream, int timeout)
        {
            var timer = Stopwatch.StartNew();
            var header = new byte[4];
            ReadExactly(stream, header, timer, timeout);
            var length = BitConverter.ToInt32(header, 0);
            if (length < 1 || length > MaxMessageBytes) throw new InvalidDataException("Invalid instance request length.");
            var bytes = new byte[length];
            ReadExactly(stream, bytes, timer, timeout);
            return new UTF8Encoding(false, true).GetString(bytes);
        }

        private static void ReadExactly(Stream stream, byte[] buffer, Stopwatch timer, int timeout)
        {
            var offset = 0;
            while (offset < buffer.Length)
            {
                var task = stream.ReadAsync(buffer, offset, buffer.Length - offset);
                Await(task, Math.Max(1, timeout - (int)timer.ElapsedMilliseconds), stream);
                var count = task.GetAwaiter().GetResult();
                if (count == 0) throw new EndOfStreamException();
                offset += count;
                if (timer.ElapsedMilliseconds > timeout) throw new TimeoutException("Instance request timed out.");
            }
        }

        internal static void WriteMessage(Stream stream, string message, int timeout)
        {
            var body = Encoding.UTF8.GetBytes(message ?? ShowCommand);
            if (body.Length < 1 || body.Length > MaxMessageBytes) throw new InvalidDataException("Invalid instance request length.");
            var packet = new byte[body.Length + 4];
            Buffer.BlockCopy(BitConverter.GetBytes(body.Length), 0, packet, 0, 4);
            Buffer.BlockCopy(body, 0, packet, 4, body.Length);
            Await(stream.WriteAsync(packet, 0, packet.Length), timeout, stream);
        }

        private static void Await(Task task, int timeout, Stream stream)
        {
            // Waiting through the task's wait handle preserves the original exception type.
            if (!((IAsyncResult)task).AsyncWaitHandle.WaitOne(timeout))
            {
                stream.Dispose();
                task.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                throw new TimeoutException("Instance request timed out.");
            }
            task.GetAwaiter().GetResult();
        }
    }
}
