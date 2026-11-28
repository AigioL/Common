#if WINDOWS
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Windows.Win32.System.Threading;

/// <summary>
/// 轻量级纯 Win32 消息循环上下文（基于隐藏顶层工具窗口 + 内置 <see cref="global::System.Threading.SynchronizationContext"/>）
/// <para>适用于无 WinForms/WPF 依赖下为 <c>WH_KEYBOARD_LL</c> 等低级钩子及跨线程 <c>Send/Post</c> 提供标准 Win32 消息泵</para>
/// </summary>
public sealed partial class LightMessageLoop : IDisposable
{
    /// <summary>
    /// https://learn.microsoft.com/zh-cn/windows/win32/winmsg/wm-quit
    /// </summary>
    const uint WM_QUIT = 0x0012;

    /// <summary>
    /// https://learn.microsoft.com/zh-cn/windows/win32/winmsg/wm-app
    /// </summary>
    const uint WM_APP = 0x8000;

    /// <summary>
    /// 唤醒消息循环处理 <see cref="_workQueue"/> 中的委托
    /// </summary>
    const uint WM_APP_INVOKE = WM_APP + 1;

    /// <summary>
    /// 请求在消息循环线程上安全调用 <c>PostQuitMessage(0)</c>
    /// </summary>
    const uint WM_APP_EXIT = WM_APP + 2;

    const uint ERROR_CLASS_ALREADY_EXISTS = 1410;
    const string MessageWindowClassName = "AigioL.LightMessageLoop.MessageWindow";

    static readonly Lock s_classLock = new();
    static bool s_classRegistered;
    static readonly ConcurrentDictionary<HWND, LightMessageLoop> s_instances = new();

    readonly Lock _lockObject = new();
    readonly ConcurrentQueue<WorkItem> _workQueue = new();
    readonly Dictionary<HWND, MessageLoopCallback> _windowCallbacks = new();

    volatile bool _disposed;
    volatile bool _exitRequested;
    volatile bool _running;
    int _invokePosted;
    uint _threadId;
    int _managedThreadId;
    HWND _hwnd;
    TaskCompletionSource? _exitCompletionSource;
    LightMessageLoopSynchronizationContext? _synchronizationContext;

    /// <summary>
    /// 消息处理回调委托
    /// </summary>
    /// <param name="msg">消息，类型为结构 global::Windows.Win32.UI.WindowsAndMessaging.MSG 的指针</param>
    /// <returns>如果消息已处理返回 <see langword="true"/>，否则返回 <see langword="false"/></returns>
    public delegate bool MessageLoopCallback(nint msg);

    /// <summary>
    /// 消息循环退出事件
    /// </summary>
    public event EventHandler? Exited;

    /// <summary>
    /// 消息循环空闲事件
    /// </summary>
    public event EventHandler? Idle;

    /// <summary>
    /// 未处理异常事件
    /// </summary>
    public event EventHandler<UnhandledExceptionEventArgs>? UnhandledException;

    /// <summary>
    /// 当前消息循环是否正在运行
    /// </summary>
    public bool IsRunning => _running;

    /// <summary>
    /// 当前消息循环的 Win32 线程 Id
    /// </summary>
    public uint ThreadId => _threadId;

    /// <summary>
    /// 内部消息窗口（<c>HWND_MESSAGE</c>）句柄
    /// </summary>
    public unsafe nint MessageWindowHandle => (nint)_hwnd.Value;

    /// <summary>
    /// 当前消息循环绑定的 <see cref="global::System.Threading.SynchronizationContext"/>（仅在运行期间非空）
    /// </summary>
    public global::System.Threading.SynchronizationContext? SynchronizationContext => _synchronizationContext;

    /// <summary>
    /// 注册窗口消息处理回调
    /// </summary>
    /// <param name="hwnd">窗口句柄</param>
    /// <param name="callback">消息处理回调</param>
    public void RegisterWindow(nint hwnd, MessageLoopCallback callback)
    {
        ThrowIfDisposed();

        lock (_lockObject)
        {
            _windowCallbacks[new HWND(hwnd)] = callback;
        }
    }

    /// <summary>
    /// 注销窗口消息处理回调
    /// </summary>
    /// <param name="hwnd">窗口句柄</param>
    public void UnregisterWindow(nint hwnd)
    {
        ThrowIfDisposed();

        lock (_lockObject)
        {
            _windowCallbacks.Remove(new HWND(hwnd));
        }
    }

    /// <summary>
    /// 运行消息循环（阻塞调用）
    /// </summary>
    /// <param name="onStarted">在消息窗口与 <see cref="global::System.Threading.SynchronizationContext"/> 初始化完成后、进入 <c>GetMessage</c> 之前触发的可选回调</param>
    public void Run(Action<global::System.Threading.SynchronizationContext>? onStarted = null)
    {
        ThrowIfDisposed();

        if (_running)
        {
            throw new InvalidOperationException("消息循环已在运行中");
        }

        // 创建 HWND_MESSAGE 窗口会同步确保当前线程已建立 Win32 消息队列，彻底避免 PostThreadMessage 竞态丢消息
        var hwnd = CreateMessageWindow();
        var prevSyncCtx = global::System.Threading.SynchronizationContext.Current;
        var syncCtx = new LightMessageLoopSynchronizationContext(this);

        _hwnd = hwnd;
        _threadId = PInvoke.GetCurrentThreadId();
        _managedThreadId = Environment.CurrentManagedThreadId;
        _synchronizationContext = syncCtx;
        _exitRequested = false;
        Interlocked.Exchange(ref _invokePosted, 0);
        _exitCompletionSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s_instances[hwnd] = this;
        _running = true;

        global::System.Threading.SynchronizationContext.SetSynchronizationContext(syncCtx);

        try
        {
            onStarted?.Invoke(syncCtx);
            RunCore();
        }
        finally
        {
            _running = false;
            _exitRequested = true;

            // 先唤醒所有仍在等待 Send 完成的调用方，避免退出期间跨线程死锁
            CancelPendingWorkItems();

            global::System.Threading.SynchronizationContext.SetSynchronizationContext(prevSyncCtx);
            _synchronizationContext = null;

            s_instances.TryRemove(hwnd, out _);
            _hwnd = HWND.Null;
            _threadId = 0;
            _managedThreadId = 0;

            if (!hwnd.IsNull)
            {
                PInvoke.DestroyWindow(hwnd);
            }

            _exitCompletionSource?.TrySetResult();

            try
            {
                Exited?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex) when (!IsUnrecoverableException(ex))
            {
                HandleException(ex);
            }
        }
    }

    /// <summary>
    /// 异步运行消息循环
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns></returns>
    public Task RunAsync(CancellationToken cancellationToken = default)
    {
        return Task.Factory.StartNew(
            () => RunWithCancellation(cancellationToken),
            cancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);
    }

    /// <summary>
    /// 退出消息循环
    /// </summary>
    public void Exit()
    {
        if (!_running)
        {
            return;
        }

        _exitRequested = true;

        if (Environment.CurrentManagedThreadId == _managedThreadId)
        {
            PInvoke.PostQuitMessage(0);
            return;
        }

        var hwnd = _hwnd;
        if (!hwnd.IsNull)
        {
            PInvoke.PostMessage(hwnd, WM_APP_EXIT, default, default);
        }
        else
        {
            var tid = _threadId;
            if (tid != 0)
            {
                PInvoke.PostThreadMessage(tid, WM_QUIT, default, default);
            }
        }
    }

    /// <summary>
    /// 异步等待消息循环退出
    /// </summary>
    /// <returns></returns>
    public Task WaitForExitAsync()
    {
        ThrowIfDisposed();

        if (!_running)
        {
            return Task.CompletedTask;
        }

        return _exitCompletionSource?.Task ?? Task.CompletedTask;
    }

    /// <summary>
    /// 处理单个消息（非阻塞）
    /// </summary>
    /// <returns>如果处理了消息返回 true，否则返回 false</returns>
    public unsafe bool ProcessSingleMessage()
    {
        ThrowIfDisposed();

        if (PInvoke.PeekMessage(out var msg, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
        {
            var lpMsgLocal = &msg;
            ProcessMessage(lpMsgLocal);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 处理所有待处理的消息（非阻塞）
    /// </summary>
    /// <returns>处理的消息数量</returns>
    public unsafe int ProcessAllMessages()
    {
        ThrowIfDisposed();

        int processedCount = 0;
        while (!_exitRequested && PInvoke.PeekMessage(out var msg, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
        {
            var lpMsgLocal = &msg;
            ProcessMessage(lpMsgLocal);
            processedCount++;

            // 防止无限循环
            if (processedCount > 1000)
            {
                break;
            }
        }

        return processedCount;
    }

    void RunWithCancellation(CancellationToken cancellationToken)
    {
        using var registration = cancellationToken.Register(Exit);
        Run();
    }

    unsafe void RunCore()
    {
        bool hasIdleBeenRaised = false;

        while (!_exitRequested && !_disposed)
        {
            try
            {
                // 使用 GetMessage 进行阻塞等待；返回值 >0 为正常消息，0 为 WM_QUIT，-1 为错误
                var result = PInvoke.GetMessage(out var msg, HWND.Null, 0, 0).Value;

                if (result == 0) // WM_QUIT
                {
                    break;
                }
                else if (result == -1) // 错误
                {
                    var error = Marshal.GetLastWin32Error();
                    throw new Win32Exception(error, "GetMessage 失败");
                }
                else
                {
                    var lpMsgLocal = &msg;
                    ProcessMessage(lpMsgLocal);
                    hasIdleBeenRaised = false;
                }
            }
            catch (Exception ex) when (!IsUnrecoverableException(ex))
            {
                HandleException(ex);
            }

            // 检查是否需要触发空闲事件
            if (!_exitRequested && !hasIdleBeenRaised && !PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE))
            {
                OnIdle();
                hasIdleBeenRaised = true;
            }
        }
    }

    unsafe void ProcessMessage(MSG* msg)
    {
        bool handled = false;
        var hwnd = msg->hwnd;

        // 首先尝试窗口特定的回调（锁外调用，避免回调重入 Register/Unregister/Dispose 死锁）
        if (!hwnd.IsNull)
        {
            MessageLoopCallback? callback = null;
            lock (_lockObject)
            {
                _windowCallbacks.TryGetValue(hwnd, out callback);
            }

            if (callback != null)
            {
                try
                {
                    handled = callback((nint)msg);
                }
                catch (Exception ex) when (!IsUnrecoverableException(ex))
                {
                    HandleException(ex);
                }
            }
        }

        // 如果没有被处理，使用默认的消息处理
        if (!handled)
        {
            // 检查是否是退出消息
            if (msg->message == WM_QUIT)
            {
                _exitRequested = true;
                return;
            }

            // 直接在消息循环托管帧中处理内部调度与退出消息，避免在 USER32 -> WndProc 回调栈内安装 WH_KEYBOARD_LL 等钩子
            if (hwnd == _hwnd)
            {
                if (msg->message == WM_APP_INVOKE)
                {
                    DrainWorkQueue();
                    return;
                }
                else if (msg->message == WM_APP_EXIT)
                {
                    _exitRequested = true;
                    PInvoke.PostQuitMessage(0);
                    return;
                }
            }

            // 标准消息处理
            PInvoke.TranslateMessage(msg);
            PInvoke.DispatchMessage(msg);
        }
    }

    internal void PostWork(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);

        if (!_running || _exitRequested || _disposed)
        {
            return;
        }

        _workQueue.Enqueue(new WorkItem(d, state, waitEvent: null));
        SignalWorkQueued();
    }

    internal void SendWork(SendOrPostCallback d, object? state)
    {
        ArgumentNullException.ThrowIfNull(d);

        if (Environment.CurrentManagedThreadId == _managedThreadId)
        {
            d(state);
            return;
        }

        if (!_running || _exitRequested || _disposed)
        {
            throw new ObjectDisposedException(nameof(LightMessageLoop), "消息循环未运行或已退出");
        }

        using var waitEvent = new ManualResetEventSlim(false);
        var item = new WorkItem(d, state, waitEvent);
        _workQueue.Enqueue(item);
        SignalWorkQueued();

        // 若入队瞬间循环刚好退出，兜底检查避免永久阻塞
        if (!_running || _exitRequested || _disposed)
        {
            CancelPendingWorkItems();
        }

        waitEvent.Wait();
        item.Exception?.Throw();
    }

    void SignalWorkQueued()
    {
        if (Interlocked.Exchange(ref _invokePosted, 1) == 0)
        {
            var hwnd = _hwnd;
            if (!hwnd.IsNull)
            {
                if (!PInvoke.PostMessage(hwnd, WM_APP_INVOKE, default, default))
                {
                    Interlocked.Exchange(ref _invokePosted, 0);
                }
            }
            else
            {
                Interlocked.Exchange(ref _invokePosted, 0);
            }
        }
    }

    void DrainWorkQueue()
    {
        Interlocked.Exchange(ref _invokePosted, 0);

        while (!_exitRequested && !_disposed && _workQueue.TryDequeue(out var item))
        {
            item.Execute(this);
        }

        if (!_exitRequested && !_disposed && !_workQueue.IsEmpty)
        {
            SignalWorkQueued();
        }
    }

    void CancelPendingWorkItems()
    {
        while (_workQueue.TryDequeue(out var item))
        {
            item.CancelOnShutdown();
        }
    }

    static unsafe HWND CreateMessageWindow()
    {
        var hModule = PInvoke.GetModuleHandle((PCWSTR)null);
        var hInstance = new HINSTANCE(hModule.Value);

        EnsureWindowClassRegistered(hInstance);

        fixed (char* pClassName = MessageWindowClassName)
        {
            // 创建挂在桌面上的不可见 0x0 顶层工具窗口（不带 WS_VISIBLE，永不显示、不进任务栏与 Alt+Tab），
            // 与 WinForms 隐藏 Form 一致将当前线程完整初始化为桌面 GUI 消息泵线程，保障 WH_KEYBOARD_LL 等低级钩子稳定触发
            var hwnd = PInvoke.CreateWindowEx(
                WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE,
                pClassName,
                default,
                WINDOW_STYLE.WS_POPUP,
                0, 0, 0, 0,
                HWND.Null,
                default,
                hInstance,
                null);

            if (hwnd.IsNull)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateWindowEx 创建隐藏消息窗口失败");
            }

            return hwnd;
        }
    }

    static unsafe void EnsureWindowClassRegistered(HINSTANCE hInstance)
    {
        if (s_classRegistered)
        {
            return;
        }

        lock (s_classLock)
        {
            if (s_classRegistered)
            {
                return;
            }

            fixed (char* pClassName = MessageWindowClassName)
            {
                WNDCLASSEXW_RAW wc = new()
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW_RAW),
                    lpfnWndProc = &WndProc,
                    hInstance = (nint)hInstance.Value,
                    lpszClassName = pClassName,
                };

                var atom = RegisterClassExRaw(in wc);
                if (atom == 0)
                {
                    var err = (uint)Marshal.GetLastWin32Error();
                    if (err != ERROR_CLASS_ALREADY_EXISTS)
                    {
                        throw new Win32Exception(unchecked((int)err), "RegisterClassExW 注册消息窗口类失败");
                    }
                }

                s_classRegistered = true;
            }
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)]
    private static unsafe partial ushort RegisterClassExRaw(in WNDCLASSEXW_RAW lpWndClass);

    [StructLayout(LayoutKind.Sequential)]
    unsafe struct WNDCLASSEXW_RAW
    {
        public uint cbSize;
        public uint style;
        public delegate* unmanaged[Stdcall]<HWND, uint, WPARAM, LPARAM, LRESULT> lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public char* lpszMenuName;
        public char* lpszClassName;
        public nint hIconSm;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        if (msg == WM_APP_INVOKE)
        {
            if (s_instances.TryGetValue(hwnd, out var loop))
            {
                loop.DrainWorkQueue();
            }
            return default;
        }
        else if (msg == WM_APP_EXIT)
        {
            if (s_instances.TryGetValue(hwnd, out var loop))
            {
                loop._exitRequested = true;
            }
            PInvoke.PostQuitMessage(0);
            return default;
        }

        return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    void OnIdle()
    {
        try
        {
            Idle?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (!IsUnrecoverableException(ex))
        {
            HandleException(ex);
        }
    }

    void HandleException(Exception ex)
    {
        try
        {
            var args = new UnhandledExceptionEventArgs(ex, false);
            UnhandledException?.Invoke(this, args);
        }
        catch
        {
            // 防止异常处理本身引发异常
        }

#if DEBUG
        // 在调试模式下输出异常信息
        Debug.WriteLine($"LightMessageLoop 未处理异常: {ex}");
#endif
    }

    static bool IsUnrecoverableException(Exception ex)
    {
        return ex is OutOfMemoryException ||
               ex is StackOverflowException ||
               ex is AccessViolationException ||
               ex is SEHException;
    }

    void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, nameof(LightMessageLoop));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_running)
        {
            Exit();
        }

        lock (_lockObject)
        {
            _windowCallbacks.Clear();
        }
    }

    sealed class WorkItem(SendOrPostCallback callback, object? state, ManualResetEventSlim? waitEvent)
    {
        public ExceptionDispatchInfo? Exception { get; private set; }

        public void Execute(LightMessageLoop owner)
        {
            try
            {
                callback(state);
            }
            catch (Exception ex) when (!IsUnrecoverableException(ex))
            {
                if (waitEvent != null)
                {
                    Exception = ExceptionDispatchInfo.Capture(ex);
                }
                else
                {
                    owner.HandleException(ex);
                }
            }
            finally
            {
                try
                {
                    waitEvent?.Set();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        public void CancelOnShutdown()
        {
            if (waitEvent != null)
            {
                Exception ??= ExceptionDispatchInfo.Capture(
                    new ObjectDisposedException(nameof(LightMessageLoop), "消息循环已退出，Send 调用被中止"));
                try
                {
                    waitEvent.Set();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }

    sealed class LightMessageLoopSynchronizationContext(LightMessageLoop loop) : global::System.Threading.SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => loop.PostWork(d, state);

        public override void Send(SendOrPostCallback d, object? state) => loop.SendWork(d, state);

        public override global::System.Threading.SynchronizationContext CreateCopy() => this;
    }
}
#endif