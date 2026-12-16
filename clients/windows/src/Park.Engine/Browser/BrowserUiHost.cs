using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Park.Engine.Browser;

/// <summary>
/// Dedicated STA UI thread with a Win32 message pump. WebView2 controllers may only be created and
/// used on such a thread; plugin runtime requests arrive on arbitrary worker threads, so browser-mode
/// fetches are marshalled here.
/// </summary>
internal static class BrowserUiHost
{
    private const int WmRun = 0x8001;
    private static readonly object Sync = new();
    private static HostThread? _host;

    public static HostThread Instance
    {
        get
        {
            lock (Sync)
            {
                return _host ??= HostThread.Start();
            }
        }
    }

    internal sealed class HostThread
    {
        private readonly ConcurrentQueue<Action> _queue = new();
        private readonly ManualResetEventSlim _ready = new(false);
        private readonly uint _threadId;
        private readonly nint _hwnd;
        private readonly SynchronizationContext _context;

        internal nint Handle => _hwnd;

        private HostThread(uint threadId, nint hwnd, SynchronizationContext context)
        {
            _threadId = threadId;
            _hwnd = hwnd;
            _context = context;
        }

        public static HostThread Start()
        {
            HostThread? created = null;
            var ready = new ManualResetEventSlim(false);
            var thread = new Thread(() =>
            {
                try
                {
                    var hwnd = HostWindow.Create();
                    var context = new PumpContext();
                    SynchronizationContext.SetSynchronizationContext(context);
                    created = new HostThread(Native.GetCurrentThreadId(), hwnd, context);
                    ready.Set();
                    HostWindow.Pump(hwnd);
                }
                finally
                {
                    ready.Set();
                }
            })
            {
                IsBackground = true,
                Name = "Park.BrowserHost",
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait(TimeSpan.FromSeconds(10));
            return created ?? throw new InvalidOperationException("Browser UI thread failed to start.");
        }

        public Task<T> RunAsync<T>(Func<Task<T>> callback, CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Run()
            {
                ct.ThrowIfCancellationRequested();
                _ = ExecuteAsync(callback, tcs, ct);
            }
            if (Native.GetCurrentThreadId() == _threadId)
            {
                Run();
            }
            else
            {
                _context.Post(_ => Run(), null);
            }
            ct.Register(() => tcs.TrySetCanceled(ct));
            return tcs.Task;
        }

        private async Task ExecuteAsync<T>(Func<Task<T>> callback, TaskCompletionSource<T> tcs, CancellationToken ct)
        {
            try
            {
                var result = await callback().ConfigureAwait(true);
                tcs.TrySetResult(result);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                tcs.TrySetCanceled(ct);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }

        internal sealed class PumpContext : SynchronizationContext
        {
            public override SynchronizationContext CreateCopy() => this;

            public override void Post(SendOrPostCallback d, object? state)
            {
                HostWindow.Post(() => d(state));
            }

            public override void Send(SendOrPostCallback d, object? state)
            {
                if (Native.GetCurrentThreadId() == HostWindow.ThreadId)
                {
                    d(state);
                    return;
                }
                var done = new ManualResetEventSlim(false);
                Exception? error = null;
                HostWindow.Post(() =>
                {
                    try { d(state); }
                    catch (Exception ex) { error = ex; }
                    finally { done.Set(); }
                });
                done.Wait();
                if (error is not null) throw error;
            }
        }
    }

    private static class HostWindow
    {
        private static readonly ConcurrentQueue<Action> Queue = new();
        private static readonly string ClassName = "ParkBrowserHost." + Guid.NewGuid().ToString("N");
        private static nint _hwnd;
        private static uint _threadId;
        private static WndProcDelegate? _proc;

        internal static uint ThreadId => _threadId;

        internal static nint Handle => _hwnd;

        internal static nint Create()
        {
            _proc = WndProc;
            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
                hInstance = Native.GetModuleHandle(null),
                lpszClassName = ClassName,
            };
            if (Native.RegisterClassEx(ref wc) == 0)
            {
                throw new InvalidOperationException("RegisterClassEx failed: " + Marshal.GetLastWin32Error());
            }
            _hwnd = Native.CreateWindowEx(0, ClassName, "ParkBrowserHost", 0x80000000u, -32000, -32000, 1, 1, nint.Zero, nint.Zero, wc.hInstance, nint.Zero);
            if (_hwnd == 0)
            {
                throw new InvalidOperationException("CreateWindowEx failed: " + Marshal.GetLastWin32Error());
            }
            Native.ShowWindow(_hwnd, 8);
            _threadId = Native.GetCurrentThreadId();
            return _hwnd;
        }

        internal static void Post(Action action)
        {
            Queue.Enqueue(action);
            Native.PostMessage(_hwnd, WmRun, nint.Zero, nint.Zero);
        }

        internal static void Pump(nint hwnd)
        {
            while (Native.GetMessage(out var msg, hwnd, 0, 0) > 0)
            {
                if (msg.message == WmRun)
                {
                    while (Queue.TryDequeue(out var action))
                    {
                        try { action(); }
                        catch
                        {
                            // continuation failures are surfaced through their own tasks
                        }
                    }
                    continue;
                }
                Native.TranslateMessage(ref msg);
                Native.DispatchMessage(ref msg);
            }
        }

        private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
        {
            return Native.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public nint hwnd;
        public uint message;
        public nint wParam;
        public nint lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }

    private static class Native
    {
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandle(string? name);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern nint CreateWindowEx(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
        [DllImport("user32.dll")] public static extern bool PostMessage(nint hwnd, uint msg, nint wParam, nint lParam);
        [DllImport("user32.dll")] public static extern bool ShowWindow(nint hwnd, int cmd);
        [DllImport("user32.dll")] public static extern int GetMessage(out MSG msg, nint hwnd, uint min, uint max);
        [DllImport("user32.dll")] public static extern bool TranslateMessage(ref MSG msg);
        [DllImport("user32.dll")] public static extern nint DispatchMessage(ref MSG msg);
        [DllImport("user32.dll")] public static extern nint DefWindowProc(nint hwnd, uint msg, nint wParam, nint lParam);
    }
}
