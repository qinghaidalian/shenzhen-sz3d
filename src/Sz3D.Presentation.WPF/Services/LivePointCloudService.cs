using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Models;
using Sz3D.Plugins.Cameras.Local3D;

namespace Sz3D.Presentation.WPF.Services;

/// <summary>
/// 实时点云会话服务（UI 层）：实现 <see cref="ILivePointCloudSink"/>，集中管理模拟点云流
/// 的生命周期、线程封送、限频与日志。保证同一时刻仅一路流（重复运行先停旧再开新），
/// 「停止」与「关闭应用」非阻塞地取消流，帧经 <see cref="System.Windows.Threading.Dispatcher"/>
/// 封送回 UI 线程更新 3D 视图。本服务不引用 SharpDX——仅转发线程中立的 <see cref="PointCloud"/>，
/// SharpDX 转换由 View 层注入的 renderer 负责。
/// </summary>
public sealed class LivePointCloudService : ILivePointCloudSink, ILivePointCloudPublisher
{
    /// <summary>生成侧目标帧率（源头限速）。</summary>
    private const int TargetFps = 15;

    /// <summary>UI 侧丢帧最小间隔（毫秒），略宽于生成间隔，仅在积压时作为兜底闸。</summary>
    private const long MinUiUpdateIntervalMs = 50;

    private readonly Action<bool> _onStreamingChanged;
    private readonly Action<string, string> _appendLog;
    private readonly Action<Action> _marshal;
    private readonly Func<int, double, int, Action, Action<PointCloud>, Action<string, string>, int, CancellationToken, Task> _loopFactory;
    private readonly Func<long> _nowMs;

    private readonly object _gate = new();
    private Action<PointCloud>? _onLiveCloud;   // renderer，后设（View 层 UpdateLiveCloud）
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private bool _externalStreaming;
    private long _nextExternalSessionId;
    private long _activeExternalSessionId;
    private readonly AsyncLocal<long> _externalSessionId = new();
    private long _lastUiUpdateTicks;
    private bool _hasPushed;

    /// <summary>用默认依赖（真实生成循环 + Dispatcher 封送）构造。</summary>
    /// <param name="onStreamingChanged">流状态变化回送（<c>true</c>=流中、<c>false</c>=已停止）。</param>
    /// <param name="appendLog">写日志委托 <c>(level, message)</c>，由调用方注入。</param>
    public LivePointCloudService(
        Action<bool> onStreamingChanged,
        Action<string, string> appendLog)
        : this(onStreamingChanged, appendLog, marshal: null, loopFactory: null, nowMs: null)
    {
    }

    /// <summary>可注入封送委托与生成循环工厂的构造函数（便于单元测试）。</summary>
    /// <param name="onStreamingChanged">流状态变化回送。</param>
    /// <param name="appendLog">写日志委托 <c>(level, message)</c>。</param>
    /// <param name="marshal">封送委托；<c>null</c> 时默认走 <c>Application.Current.Dispatcher.InvokeAsync</c>。</param>
    /// <param name="loopFactory">生成循环工厂；<c>null</c> 时默认为 <see cref="SimulatedPointCloudLoop.RunAsync"/>。</param>
    /// <param name="nowMs">毫秒级时间源（用于限频），<c>null</c> 时默认 <c>Environment.TickCount64</c>；供测试注入可控时钟。</param>
    public LivePointCloudService(
        Action<bool> onStreamingChanged,
        Action<string, string> appendLog,
        Action<Action>? marshal,
        Func<int, double, int, Action, Action<PointCloud>, Action<string, string>, int, CancellationToken, Task>? loopFactory,
        Func<long>? nowMs)
    {
        ArgumentNullException.ThrowIfNull(onStreamingChanged);
        ArgumentNullException.ThrowIfNull(appendLog);

        _onStreamingChanged = onStreamingChanged;
        _appendLog = appendLog;
        _marshal = marshal ?? DefaultMarshal;
        _loopFactory = loopFactory ?? SimulatedPointCloudLoop.RunAsync;
        _nowMs = nowMs ?? (() => Environment.TickCount64);
    }

    /// <summary>后设实时点云 renderer（View 层在 <c>MainWindow</c> 构造末尾注入，早于任何 Run）。</summary>
    /// <param name="renderer">UI 线程回调，接收一帧 <see cref="PointCloud"/> 并更新 3D 视图。</param>
    public void SetRenderer(Action<PointCloud> renderer) => _onLiveCloud = renderer;

    /// <summary>是否正在流——状态栏文本的单一数据源（锁内按「是否有活动流」判定）。</summary>
    public bool IsStreaming
    {
        get
        {
            lock (_gate)
                return _externalStreaming || _loop is { IsCompleted: false };
        }
    }

    /// <inheritdoc />
    public void StartPointCloudStream(int pointCount, double animationAmplitude, int randomSeed)
    {
        lock (_gate)
        {
            if (_loop is { IsCompleted: false })
            {
                // 已有活动流：取消旧流，异步衔接（等旧循环结束后再开新流，不在 UI 线程阻塞）
                var oldLoop = _loop;
                LogMarshaled("info", "已停止上一路点云流，重新开始");
                _cts?.Cancel();
                oldLoop.ContinueWith(
                    _ => StartInternal(pointCount, animationAmplitude, randomSeed),
                    CancellationToken.None,
                    TaskContinuationOptions.None,
                    TaskScheduler.Default);
            }
            else
            {
                StartInternal(pointCount, animationAmplitude, randomSeed);
            }
        }
    }

    /// <summary>Begins a camera-owned point-cloud stream.</summary>
    public void BeginExternalPointCloudStream()
    {
        CancellationTokenSource? oldCts;
        lock (_gate)
        {
            oldCts = _cts;
            _cts = null;
            _loop = null;
            _activeExternalSessionId = ++_nextExternalSessionId;
            _externalSessionId.Value = _activeExternalSessionId;
            _externalStreaming = true;
            _hasPushed = false;
        }

        oldCts?.Cancel();
        LogMarshaled("info", "3D 相机外部点云流已开始。");
        _marshal(() => _onStreamingChanged(true));
    }

    /// <summary>Publishes one point cloud from a camera-owned stream.</summary>
    public void PublishExternalPointCloud(PointCloud pointCloud)
    {
        ArgumentNullException.ThrowIfNull(pointCloud);
        long sessionId;
        lock (_gate)
        {
            if (!_externalStreaming ||
                (_externalSessionId.Value != 0 && _externalSessionId.Value != _activeExternalSessionId))
                return;

            sessionId = _activeExternalSessionId;
            if (!_hasPushed)
                LogMarshaled("info", $"3D 视图收到首帧相机点云，点数={pointCloud.Count}。");
        }

        PushExternalCloud(pointCloud, sessionId);
    }

    /// <summary>Ends a camera-owned point-cloud stream.</summary>
    public void EndExternalPointCloudStream()
    {
        lock (_gate)
        {
            if (!_externalStreaming ||
                (_externalSessionId.Value != 0 && _externalSessionId.Value != _activeExternalSessionId))
                return;

            _externalStreaming = false;
            _activeExternalSessionId = 0;
        }

        LogMarshaled("info", "3D 相机外部点云流已结束。");
        _marshal(() => _onStreamingChanged(false));
    }

    /// <summary>停止全部点云流：取消并清空登记，非阻塞（不在调用线程等待后台任务结束）。可重入。</summary>
    public void StopAll()
    {
        CancellationTokenSource? cts;
        var shouldNotify = false;
        lock (_gate)
        {
            cts = _cts;
            _cts = null;
            _loop = null;   // IsStreaming 当即变 false
            shouldNotify = _externalStreaming || cts is not null;
            _externalStreaming = false;
            _activeExternalSessionId = 0;
        }

        cts?.Cancel();      // 不在此 Wait
        if (shouldNotify)
            _marshal(() => _onStreamingChanged(false));
    }

    /// <summary>在锁内启动一路新点云流。</summary>
    private void StartInternal(int pointCount, double amplitude, int seed)
    {
        var cts = new CancellationTokenSource();
        _cts = cts;
        var loop = _loopFactory(
            pointCount,
            amplitude,
            seed,
            () => _marshal(() => _onStreamingChanged(true)),
            PushCloud,
            LogMarshaled,
            TargetFps,
            cts.Token);
        _loop = loop;
        loop.ContinueWith(OnLoopEnded, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>生成循环结束后的统一收尾：若仍是当前流则清登记并回送「已停止」。</summary>
    private void OnLoopEnded(Task completed)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(completed, _loop)) return;   // 已被新流替换，忽略
            _cts = null;
            _loop = null;
        }
        _marshal(() => _onStreamingChanged(false));
    }

    /// <summary>后台线程产出的一帧模拟点云：限频后封送回 UI 线程。</summary>
    private void PushCloud(PointCloud cloud) => PushCloudCore(cloud, sessionId: 0);

    /// <summary>后台线程产出的一帧外部点云：再次核验会话，丢弃迟到帧。</summary>
    private void PushExternalCloud(PointCloud cloud, long sessionId) => PushCloudCore(cloud, sessionId);

    private void PushCloudCore(PointCloud cloud, long sessionId)
    {
        lock (_gate)
        {
            if (sessionId != 0 && (!_externalStreaming || sessionId != _activeExternalSessionId))
                return;
        }

        var nowMs = _nowMs();
        if (_hasPushed && nowMs - _lastUiUpdateTicks < MinUiUpdateIntervalMs) return;   // 丢弃积压帧

        _lastUiUpdateTicks = nowMs;
        _hasPushed = true;
        _marshal(() =>
        {
            // StopAll or a newer external session may invalidate a callback after it was queued.
            // Recheck while holding the same gate so cleanup cannot race the renderer invocation.
            lock (_gate)
            {
                if (sessionId != 0 && (!_externalStreaming || sessionId != _activeExternalSessionId))
                    return;

                _onLiveCloud?.Invoke(cloud);   // renderer 未注入时静默丢帧
            }
        });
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
