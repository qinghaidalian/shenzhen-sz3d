using Sz3D.Presentation.WPF.Services;
using Sz3D.Presentation.WPF.ViewModels;

namespace Sz3D.Presentation.WPF.Tests.Services;

public sealed class LiveCaptureServiceTests
{
    // 同步封送：直接执行，避免依赖真实 Dispatcher。
    private static readonly Action<Action> SyncMarshal = a => a();

    /// <summary>可手动驱动的假采集循环：记录调用、暴露句柄以模拟 onOpened/帧/结束。</summary>
    private sealed class FakeCapture
    {
        private readonly TaskCompletionSource _completion = new();

        public int CallCount { get; private set; }
        public int LastIndex { get; private set; } = int.MinValue;
        public Action? OnOpened { get; private set; }
        public Action<byte[]>? OnFrame { get; private set; }
        public CancellationToken Token { get; private set; }

        public Func<int, Action, Action<byte[]>, Action<string, string>, int, CancellationToken, Task> Factory =>
            (index, onOpened, onFrame, _, _, token) =>
            {
                CallCount++;
                LastIndex = index;
                OnOpened = onOpened;
                OnFrame = onFrame;
                Token = token;
                return _completion.Task;
            };

        /// <summary>模拟采集循环自然结束（如读帧失败阈值）。</summary>
        public void Complete() => _completion.TrySetResult();
    }

    private static LiveCaptureService CreateService(
        out List<bool> capturingLog,
        FakeCapture capture,
        NodeEditorViewModel? editor = null,
        Func<long>? nowMs = null)
    {
        var log = new List<bool>();
        capturingLog = log;
        return new LiveCaptureService(
            editor ?? new NodeEditorViewModel(),
            capturing => log.Add(capturing),
            (_, _) => { },
            SyncMarshal,
            capture.Factory,
            nowMs);
    }

    [Fact]
    public void StartCapture_OpensSessionAndReportsCapturing()
    {
        var capture = new FakeCapture();
        var service = CreateService(out _, capture);

        service.StartCapture(2);

        Assert.Equal(1, capture.CallCount);
        Assert.Equal(2, capture.LastIndex);
        Assert.True(service.IsCapturing);
    }

    [Fact]
    public void RepeatedStartCapture_DoesNotRunTwoActiveSessions()
    {
        var first = new FakeCapture();
        var second = new FakeCapture();
        var sessions = new Queue<FakeCapture>([first, second]);

        var service = new LiveCaptureService(
            new NodeEditorViewModel(),
            _ => { },
            (_, _) => { },
            SyncMarshal,
            (index, onOpened, onFrame, log, fps, token) =>
                sessions.Dequeue().Factory(index, onOpened, onFrame, log, fps, token),
            nowMs: null);

        service.StartCapture(0);
        Assert.True(service.IsCapturing);

        // 第二次 StartCapture：旧会话被取消并以续延衔接；旧循环结束才启动新会话。
        service.StartCapture(0);
        Assert.True(first.Token.IsCancellationRequested);   // 旧会话收到取消

        first.Complete();   // 旧循环结束 → 续延（线程池）启动新会话（second）

        // 续延异步运行，轮询等待新会话就绪（始终恰有一路活动会话，绝不叠加）。
        Assert.True(SpinWait.SpinUntil(() => second.CallCount == 1, TimeSpan.FromSeconds(2)));
        Assert.True(service.IsCapturing);
    }

    [Fact]
    public void StopAll_ResetsCapturingAndReportsStopped_NonBlocking()
    {
        var capture = new FakeCapture();
        var service = CreateService(out var capturingLog, capture);

        service.StartCapture(0);
        service.StopAll();   // 同步 marshal 下不得阻塞/死锁（不 Wait）

        Assert.False(service.IsCapturing);
        Assert.True(capture.Token.IsCancellationRequested);
        Assert.Contains(false, capturingLog);
    }

    [Fact]
    public void LoopNaturalCompletion_ResetsCapturingAndReportsStopped()
    {
        var capture = new FakeCapture();
        var service = CreateService(out var capturingLog, capture);

        service.StartCapture(0);
        Assert.True(service.IsCapturing);

        capture.Complete();   // 模拟连续读帧失败阈值导致循环正常结束

        Assert.False(service.IsCapturing);   // OnLoopEnded 统一复位
        Assert.True(SpinWait.SpinUntil(() => capturingLog.Contains(false), TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void StopAll_IsReentrant_NoActiveSession()
    {
        var capture = new FakeCapture();
        var service = CreateService(out _, capture);

        // 无会话时重复调用不抛异常
        service.StopAll();
        service.StopAll();

        Assert.False(service.IsCapturing);
    }

    [Fact]
    public void PushFrame_ThrottlesRapidFrames_SecondFrameDropped()
    {
        var capture = new FakeCapture();
        var editor = new NodeEditorViewModel();
        // 固定时钟：两帧时间戳相同 → 第二帧必落在限频窗口内被丢弃（确定性，不依赖真实耗时）。
        var service = CreateService(out _, capture, editor, nowMs: () => 1000L);

        service.StartCapture(0);
        capture.OnOpened!();

        var frame = MakeBmp();

        capture.OnFrame!(frame);
        var first = editor.ImageOutput;
        Assert.NotNull(first);   // 首帧更新

        capture.OnFrame!(frame);   // 同一时刻的第二帧应被限频丢弃
        Assert.Same(first, editor.ImageOutput);
    }

    /// <summary>生成一张 2×2 24-bit BMP，供 ImageHelper.BytesToBitmap 解码。</summary>
    private static byte[] MakeBmp(int w = 2, int h = 2)
    {
        int rowSize = (w * 3 + 3) & ~3;
        int dataSize = rowSize * h;
        var bmp = new byte[54 + dataSize];
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        WriteInt(bmp, 2, bmp.Length);
        WriteInt(bmp, 10, 54);
        WriteInt(bmp, 14, 40);
        WriteInt(bmp, 18, w);
        WriteInt(bmp, 22, h);
        bmp[26] = 1;
        bmp[28] = 24;
        WriteInt(bmp, 34, dataSize);
        return bmp;
    }

    private static void WriteInt(byte[] buf, int offset, int value)
    {
        buf[offset]     = (byte)(value & 0xFF);
        buf[offset + 1] = (byte)((value >> 8) & 0xFF);
        buf[offset + 2] = (byte)((value >> 16) & 0xFF);
        buf[offset + 3] = (byte)((value >> 24) & 0xFF);
    }
}
