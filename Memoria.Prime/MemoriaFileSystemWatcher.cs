#nullable disable
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using IOPath = System.IO.Path;

namespace Memoria.Prime
{
    /// <summary>Directory notifications for the game, where Unity's Mono otherwise polls every subdirectory.</summary>
    public sealed class MemoriaFileSystemWatcher : IDisposable
    {
        private readonly Object _gate = new Object();
        private Subscription _subscription;
        private Boolean _disposed;

        public MemoriaFileSystemWatcher(String path = ".", String filter = "*.*")
        {
            Path = IOPath.GetFullPath(path);
            Filter = filter;
        }

        public String Path { get; }
        public String Filter { get; set; }
        public Boolean IncludeSubdirectories { get; set; }
        public NotifyFilters NotifyFilter { get; set; } = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite;

        public event FileSystemEventHandler Changed;
        public event FileSystemEventHandler Created;
        public event FileSystemEventHandler Deleted;
        public event RenamedEventHandler Renamed;
        public event ErrorEventHandler Error;

        public Boolean EnableRaisingEvents
        {
            get
            {
                lock (_gate)
                    return _subscription != null;
            }
            set
            {
                if (!value)
                {
                    Stop(false);
                    return;
                }

                Exception error;
                lock (_gate)
                {
                    if (_disposed)
                        throw new ObjectDisposedException(nameof(MemoriaFileSystemWatcher));
                    if (_subscription != null)
                        return;

#if !NET
                    if (String.Equals(Environment.GetEnvironmentVariable("MONO_MANAGED_WATCHER"), "disabled", StringComparison.OrdinalIgnoreCase))
                        return;
#endif

                    Subscription subscription = new Subscription(this);
                    error = subscription.StartError;
                    if (error == null)
                    {
                        _subscription = subscription;
#if !NET
                        // Some game watchers live for the entire game and have no explicit owner.
                        GameLoopManager.Quit += Dispose;
#endif
                        return;
                    }
                }
                ReportError(error);
            }
        }

        public void Dispose()
        {
            Stop(true);
        }

        private void Stop(Boolean dispose, Subscription failed = null)
        {
            Subscription subscription;
            lock (_gate)
            {
                _disposed |= dispose;
                subscription = _subscription;
                if (subscription == null || (failed != null && subscription != failed))
                    return;

                _subscription = null;
#if !NET
                GameLoopManager.Quit -= Dispose;
#endif
            }
            subscription.Stop();
        }

        private void ReportError(Exception error)
        {
#if !NET
            Log.Warning(error, $"[MemoriaFileSystemWatcher] Directory notification error for '{Path}'.");
#endif
            try
            {
                Error?.Invoke(this, new ErrorEventArgs(error));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine(ex);
            }
        }

        // All game filters are literal file names, "*" / "*.*", or a leading "*" followed by a suffix.
        private Boolean Matches(String name)
        {
            if (Filter == "*" || Filter == "*.*")
                return true;

            String fileName = IOPath.GetFileName(name);
            if (Filter.StartsWith("*", StringComparison.Ordinal))
                return fileName.EndsWith(Filter.Substring(1), StringComparison.OrdinalIgnoreCase);

            return String.Equals(fileName, Filter, StringComparison.OrdinalIgnoreCase);
        }

        private sealed class Subscription
        {
            private const Int32 BufferSize = 16384;
            private const Int32 ErrorNotifyEnumDir = 1022;

            private enum FileAction
            {
                Added = 1,
                Removed = 2,
                Modified = 3,
                RenamedOldName = 4,
                RenamedNewName = 5
            }

            private readonly MemoriaFileSystemWatcher _owner;
            private readonly Thread _thread;
            private readonly Object _lock = new Object();
            private readonly ManualResetEvent _ready = new ManualResetEvent(false);
            private IntPtr _directory;
            private volatile Boolean _stopped;
            private String _oldName;

            public Exception StartError { get; private set; }

            public Subscription(MemoriaFileSystemWatcher owner)
            {
                _owner = owner;
                _thread = new Thread(Run) { IsBackground = true, Name = "MemoriaFileSystemWatcher" };
                using (_ready)
                {
                    _thread.Start();
                    // The caller can change a file as soon as EnableRaisingEvents returns.
                    _ready.WaitOne();
                }
            }

            public void Stop()
            {
                lock (_lock)
                {
                    _stopped = true;
                    if (_directory != IntPtr.Zero)
                        CancelIoEx(_directory, IntPtr.Zero);
                }
                // A blocked subscriber must not hold up game shutdown. Only the worker frees native resources.
                if (_thread != Thread.CurrentThread)
                    _thread.Join(2000);
            }

            private void Run()
            {
                const UInt32 FileListDirectory = 1;
                const UInt32 FileFlagBackupSemantics = 0x02000000;
                const UInt32 FileFlagOverlapped = 0x40000000;
                IntPtr completion = IntPtr.Zero;
                GCHandle bufferPin = default;
                GCHandle readPin = default;
                Boolean started = false;
                Boolean pending = false;
                Boolean overflowReported = false;
                try
                {
                    _directory = CreateFileW(_owner.Path, FileListDirectory, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero, FileMode.Open, FileFlagBackupSemantics | FileFlagOverlapped, IntPtr.Zero);
                    if (_directory == new IntPtr(-1))
                        throw new Win32Exception(Marshal.GetLastWin32Error());

                    completion = CreateEventW(IntPtr.Zero, true, false, IntPtr.Zero);
                    if (completion == IntPtr.Zero)
                        throw new Win32Exception(Marshal.GetLastWin32Error());

                    // Keep both addresses stable until the last read completes, including cancellation.
                    Byte[] buffer = new Byte[BufferSize];
                    Overlapped[] read = new Overlapped[1];
                    bufferPin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                    readPin = GCHandle.Alloc(read, GCHandleType.Pinned);
                    while (!_stopped)
                    {
                        read[0] = new Overlapped { Event = completion };
                        lock (_lock)
                        {
                            if (_stopped)
                                return;
                            if (!ReadDirectoryChangesW(_directory, bufferPin.AddrOfPinnedObject(), buffer.Length, _owner.IncludeSubdirectories, _owner.NotifyFilter, IntPtr.Zero, readPin.AddrOfPinnedObject(), IntPtr.Zero))
                                throw new Win32Exception(Marshal.GetLastWin32Error());

                            pending = true;
                            if (!started)
                            {
                                started = true;
                                _ready.Set();
                            }
                        }

                        Boolean success = GetOverlappedResult(_directory, readPin.AddrOfPinnedObject(), out Int32 bytes, true);
                        Int32 error = success ? 0 : Marshal.GetLastWin32Error();
                        pending = false;
                        if (_stopped)
                            return;
                        if (!success && error != ErrorNotifyEnumDir)
                            throw new Win32Exception(error);

                        if (bytes == 0 || !success)
                        {
                            _oldName = null;
                            // Wine can report a change without names. Logging every such change can wake the root watcher again.
                            if (!overflowReported)
                            {
                                overflowReported = true;
                                _owner.ReportError(new IOException("Directory notification buffer overflow."));
                            }
                        }
                        else
                        {
                            overflowReported = false;
                            Dispatch(buffer, bytes);
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (!started)
                        StartError = ex;
                    else if (!_stopped)
                    {
                        _owner.Stop(false, this);
                        _owner.ReportError(ex);
                    }
                }
                finally
                {
                    lock (_lock)
                    {
                        if (pending)
                        {
                            CancelIoEx(_directory, IntPtr.Zero);
                            GetOverlappedResult(_directory, readPin.AddrOfPinnedObject(), out _, true);
                        }
                        if (readPin.IsAllocated)
                            readPin.Free();
                        if (bufferPin.IsAllocated)
                            bufferPin.Free();
                        if (completion != IntPtr.Zero)
                            CloseHandle(completion);
                        if (_directory != IntPtr.Zero && _directory != new IntPtr(-1))
                            CloseHandle(_directory);
                        _directory = IntPtr.Zero;
                        if (!started)
                            _ready.Set();
                    }
                }
            }

            private void Dispatch(Byte[] buffer, Int32 bytes)
            {
                // FILE_NOTIFY_INFORMATION has a 12-byte header followed by a counted UTF-16 relative path.
                const Int32 HeaderSize = 12;
                Int32 offset = 0;
                while (!_stopped && offset <= bytes - HeaderSize)
                {
                    Int32 next = BitConverter.ToInt32(buffer, offset);
                    FileAction action = (FileAction)BitConverter.ToInt32(buffer, offset + 4);
                    Int32 length = BitConverter.ToInt32(buffer, offset + 8);
                    if (length < 0 || length > bytes - offset - HeaderSize || (length & 1) != 0)
                        throw new IOException("Invalid directory notification name length.");

                    String name = Encoding.Unicode.GetString(buffer, offset + HeaderSize, length);
                    String oldName = _oldName;
                    _oldName = null;
                    switch (action)
                    {
                        case FileAction.Added when _owner.Matches(name):
                            _owner.Created?.Invoke(_owner, new FileSystemEventArgs(WatcherChangeTypes.Created, _owner.Path, name));
                            break;
                        case FileAction.Removed when _owner.Matches(name):
                            _owner.Deleted?.Invoke(_owner, new FileSystemEventArgs(WatcherChangeTypes.Deleted, _owner.Path, name));
                            break;
                        case FileAction.Modified when _owner.Matches(name):
                            _owner.Changed?.Invoke(_owner, new FileSystemEventArgs(WatcherChangeTypes.Changed, _owner.Path, name));
                            break;
                        case FileAction.RenamedOldName:
                            _oldName = name;
                            break;
                        case FileAction.RenamedNewName:
                            if (_owner.Matches(name) || (oldName != null && _owner.Matches(oldName)))
                                _owner.Renamed?.Invoke(_owner, new RenamedEventArgs(WatcherChangeTypes.Renamed, _owner.Path, name, oldName ?? String.Empty));
                            break;
                    }

                    if (next == 0)
                        break;
                    if (next < HeaderSize + length || next > bytes - offset - HeaderSize)
                        throw new IOException("Invalid directory notification offset.");
                    offset += next;
                }
            }
        }

        // Unity's NativeOverlapped has a different field order from the Win32 OVERLAPPED structure.
        [StructLayout(LayoutKind.Sequential)]
        private struct Overlapped
        {
            public IntPtr Internal;
            public IntPtr InternalHigh;
            public UInt32 Offset;
            public UInt32 OffsetHigh;
            public IntPtr Event;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr CreateFileW(String path, UInt32 access, FileShare share, IntPtr security, FileMode mode, UInt32 flags, IntPtr template);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr CreateEventW(IntPtr security, Boolean manualReset, Boolean initialState, IntPtr name);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        private static extern Boolean ReadDirectoryChangesW(IntPtr directory, IntPtr buffer, Int32 size, Boolean subtree, NotifyFilters filters, IntPtr bytesReturned, IntPtr overlapped, IntPtr completionRoutine);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern Boolean GetOverlappedResult(IntPtr directory, IntPtr overlapped, out Int32 bytes, Boolean wait);

        [DllImport("kernel32.dll")]
        private static extern Boolean CancelIoEx(IntPtr directory, IntPtr overlapped);

        [DllImport("kernel32.dll")]
        private static extern Boolean CloseHandle(IntPtr handle);
    }
}
