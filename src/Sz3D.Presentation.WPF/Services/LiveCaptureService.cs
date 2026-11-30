using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Plugins.Cameras.Local2D;
using Sz3D.Presentation.WPF.ViewModels;

namespace Sz3D.Presentation.WPF.Services;

/// <summary>
/// 实时采集会话服务（UI 层）：实现 <see cref="ILiveFrameSink"/>，集中管理本地摄像头采集
/// 的生命周期、线程封送、限频与日志。保证同一时刻仅一路采集（重复运行先停旧再开新），
/// 「停止」与「关闭应用」非阻塞地取消采集并释放设备，帧经 <see cref="System.Windows.Threading.Dispatcher"/>
/// 封送回 UI 线程更新 2D 视图。
/// </summary>
public sealed class LiveCaptureService : ILiveFrameSink, ILiveImagePublisher
{
    /// <summary>采集侧目标帧率（源头限速）。</summary>
    private const int TargetFps = 15;

    /// <summary>UI 侧丢帧最小间隔（毫秒），略宽于采集间隔，仅在积压时作为兜底闸。</summary>
    private const long MinUiUpdateIntervalMs = 50;

    private readonly NodeEditorViewModel _editor;
    private readonly Action<bool> _onCapturingChanged;
    private readonly Action<string, string> _appendLog;
    private readonly Action<Action> _marshal;
    private readonly Func<int, Action, Action<byte[]>, Action<string, string>, int, CancellationToken, Task> _captureFactory;
    private readonly Func<long> _nowMs;

    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private long _lastUiUpdateTicks;
    private bool _hasPushed;

    /// <summary>用默认依赖（真实采集循环 + Dispatcher 封送）构造。</summary>
    /// <param name="editor">承载 2D 视图图像输出的编辑器视图模型。</param>
    /// <param name="onCapturingChanged">采集状态变化回送（<c>true</c>=采集中、<c>false</c>=已停止）。</param>
    /// <param name="appendLog">写日志委托 <c>(level, message)</c>，由调用方注入。</param>
    public LiveCaptureService(
        NodeEditorViewModel editor,
        Action<bool> onCapturingChanged,
        Action<string, string> appendLog)
        : this(editor, onCapturingChanged, appendLog, marshal: null, captureFactory: null, nowMs: null)
    {
    }

    /// <summary>可注入封送委托与采集循环工厂的构造函数（便于单元测试）。</summary>
    /// <param name="editor">承载 2D 视图图像输出的编辑器视图模型。</param>
    /// <param name="onCapturingChanged">采集状态变化回送。</param>
    /// <param name="appendLog">写日志委托 <c>(level, message)</c>。</param>
    /// <param name="marshal">封送委托；<c>null</c> 时默认走 <c>Application.Current.Dispatcher.InvokeAsync</c>。</param>
    /// <param name="captureFactory">采集循环工厂；<c>null</c> 时默认为 <see cref="LocalCameraCaptureLoop.RunAsync"/>。</param>
    /// <param name="nowMs">毫秒级时间源（用于限频），<c>null</c> 时默认 <c>Environment.TickCount64</c>；供测试注入可控时钟。</param>
    public LiveCaptureService(
        NodeEditorViewModel editor,
        Action<bool> onCapturingChanged,
        Action<string, string> appendLog,
        Action<Action>? marshal,
        Func<int, Action, Action<byte[]>, Action<string, string>, int, CancellationToken, Task>? captureFactory,
        Func<long>? nowMs)
    {
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(onCapturingChanged);
        ArgumentNullException.ThrowIfNull(appendLog);

        _editor = editor;
        _onCapturingChanged = onCapturingChanged;
        _appendLog = appendLog;
        _marshal = marshal ?? DefaultMarshal;
        _captureFactory = captureFactory ?? LocalCameraCaptureLoop.RunAsync;
        _nowMs = nowMs ?? (() => Environment.TickCount64);
    }

    /// <summary>是否正在采集——状态栏文本的单一数据源（锁内按「是否有活动会话」判定）。</summary>
    public bool IsCapturing
    {
        get
        {
            lock (_gate)
                return _loop is { IsCompleted: false };
        }
    }

    /// <inheritdoc />
    public void StartCapture(int cameraIndex)
    {
        lock (_gate)
        {
            if (_loop is { IsCompleted: false })
            {
                // 已有活动会话：取消旧会话，异步衔接（等旧循环结束后再开新会话，不在 UI 线程阻塞）
                var oldCts = _cts;
                var oldLoop = _loop;
                LogMarshaled("info", "已停止上一路采集，重新开始");
                oldCts?.Cancel();
                oldLoop.ContinueWith(
                    _ => StartInternal(cameraIndex),
                    CancellationToken.None,
                    TaskContinuationOptions.None,
                    TaskScheduler.Default);
            }
            else
            {
                StartInternal(cameraIndex);
            }
        }
    }

    /// <summary>停止全部采集：取消并清空登记，非阻塞（不在调用线程等待后台任务结束）。可重入。</summary>
    public void StopAll()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _cts;
            _cts = null;
            _loop = null;   // IsCapturing 当即变 false
        }

        cts?.Cancel();      // 设备释放由循环 finally 保证，不在此 Wait
        _marshal(() => _onCapturingChanged(false));
    }

    /// <summary>在锁内启动一路新采集会话。</summary>
    private void StartInternal(int cameraIndex)
    {
        var cts = new CancellationTokenSource();
        _cts = cts;
        var loop = _captureFactory(
            cameraIndex,
            () => _marshal(() => _onCapturingChanged(true)),
            PushFrame,
            LogMarshaled,
            TargetFps,
            cts.Token);
        _loop = loop;
        loop.ContinueWith(OnLoopEnded, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>采集循环结束后的统一收尾：若仍是当前会话则清登记并回送「已停止」。</summary>
    private void OnLoopEnded(Task completed)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(completed, _loop)) return;   // 已被新会话替换，忽略
            _cts = null;
            _loop = null;
        }
        _marshal(() => _onCapturingChanged(false));
    }

    /// <inheritdoc />
    /// <remarks>与本地摄像头帧共用限频与解码路径（如 3D 相机的彩色流）。</remarks>
    public void PublishExternalImage(byte[] encodedImage)
    {
        ArgumentNullException.ThrowIfNull(encodedImage);
        PushFrame(encodedImage);
    }

    /// <summary>后台线程产出的一帧：限频 → 解码判空 → 封送回 UI 线程更新 2D 视图。</summary>
    private void PushFrame(byte[] bytes)
    {
        var nowMs = _nowMs();
        if (_hasPushed && nowMs - _lastUiUpdateTicks < MinUiUpdateIntervalMs) return;   // 丢弃积压帧

        var bitmap = ImageHelper.BytesToBitmap(bytes);
        if (bitmap is null)
        {
            LogMarshaled("warning", "帧解码失败，已丢弃");
            return;
        }

        _lastUiUpdateTicks = nowMs;
        _hasPushed = true;
        _marshal(() => _editor.PushLiveFrame(bitmap));
    }

    /// <summary>封送写日志：统一在 UI 线程调用注入的 <c>_appendLog</c>，避免后台线程直写 Logs。</summary>
    private void LogMarshaled(string level, string message) =>
        _marshal(() => _appendLog(level, message));

    /// <summary>默认封送：经 <c>Application.Current.Dispatcher.InvokeAsync</c>；无 Dispatcher 时直接执行。</summary>
    private static void DefaultMarshal(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null)
            action();
        else
            dispatcher.InvokeAsync(action);
    }
}
