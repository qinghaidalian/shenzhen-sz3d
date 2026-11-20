using System.Runtime.InteropServices;
using Sz3D.Core.Infrastructure.Common;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Models;
using Sz3D.Plugins.Percipio.Native;
using Sz3D.Plugins.Percipio.Nodes;

namespace Sz3D.Plugins.Percipio.Tests;

public sealed class PercipioCameraNodeTests
{
    [Fact]
    public void TriggerNotConnected_AllowsContinuousCapture()
    {
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("输入端口 'Trigger' 没有数据。")
        };

        Assert.True(PercipioCameraNode.ShouldCapture(context));
        Assert.True(PercipioCameraNode.ShouldCapture(context));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ConnectedTrigger_ControlsCapture(bool trigger, bool expected)
    {
        var context = new FakeExecutionContext { Trigger = trigger };

        Assert.Equal(expected, PercipioCameraNode.ShouldCapture(context));
    }

    [Fact]
    public async Task TriggerNotConnected_ExecuteReturnsWhileContinuousCaptureRemainsActive()
    {
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("输入端口 'Trigger' 没有数据。")
        };
        var node = new PercipioCameraNode
        {
            ConnectOverride = () => Result.Ok(),
            FetchFrameOverride = (_, _) =>
                Task.FromResult(Result<PercipioFrame>.Ok(new PercipioFrame(default)))
        };

        await node.ExecuteAsync(context, CancellationToken.None);
        var captureTask = node.ContinuousCaptureTask;

        Assert.NotNull(captureTask);
        Assert.False(captureTask!.IsCompleted);

        node.RequestStop();
        await captureTask;

        Assert.Empty(context.Errors);
        node.Dispose();
    }

    [Fact]
    public async Task ConnectedTriggerFalse_DoesNotConnectOrCapture()
    {
        var context = new FakeExecutionContext { Trigger = false };
        var connectCalls = 0;
        var node = new PercipioCameraNode
        {
            ConnectOverride = () =>
            {
                connectCalls++;
                return Result.Fail("unexpected connection");
            }
        };

        await node.ExecuteAsync(context, CancellationToken.None);

        Assert.Equal(0, connectCalls);
        node.Dispose();
    }

    [Fact]
    public async Task ConnectedTriggerTrue_ConnectsAndCapturesOneFrame()
    {
        var context = new FakeExecutionContext { Trigger = true };
        var node = new PercipioCameraNode();
        var connectCalls = 0;
        var fetchCalls = 0;
        node.ConnectOverride = () =>
        {
            connectCalls++;
            return Result.Ok();
        };
        node.FetchFrameOverride = (_, _) =>
        {
            fetchCalls++;
            return Task.FromResult(Result<PercipioFrame>.Ok(new PercipioFrame(default)));
        };

        await node.ExecuteAsync(context, CancellationToken.None);

        Assert.Equal(1, connectCalls);
        Assert.Equal(1, fetchCalls);
        Assert.Contains(context.Infos, message => message.Contains("收到帧", StringComparison.Ordinal));
        node.Dispose();
    }

    [Fact]
    public async Task ContinuousCapture_RetriesTransientFrameFailure()
    {
        var secondFetch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("Trigger is not connected.")
        };
        var node = new PercipioCameraNode
        {
            ConnectOverride = () => Result.Ok()
        };
        var fetchCalls = 0;
        node.FetchFrameOverride = (_, _) =>
        {
            fetchCalls++;
            if (fetchCalls == 1)
                return Task.FromResult(Result<PercipioFrame>.Fail("temporary frame failure"));

            secondFetch.TrySetResult();
            return Task.FromResult(Result<PercipioFrame>.Ok(new PercipioFrame(default)));
        };

        await node.ExecuteAsync(context, CancellationToken.None);
        await secondFetch.Task.WaitAsync(TimeSpan.FromSeconds(2));
        node.RequestStop();
        await node.ContinuousCaptureTask!;

        Assert.True(fetchCalls >= 2);
        Assert.Contains(context.Errors, message =>
            message.Contains("阶段=frame.fetch", StringComparison.Ordinal) &&
            message.Contains("temporary frame failure", StringComparison.Ordinal));
        node.Dispose();
    }

    [Fact]
    public async Task ContinuousCapture_RemainsActiveAfterFirstFrameUntilRequestedStop()
    {
        var firstCloud = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publisher = new FakePointCloudPublisher
        {
            OnPublished = _ => firstCloud.TrySetResult()
        };
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("Trigger is not connected."),
            PointCloudSink = publisher
        };
        var node = new PercipioCameraNode
        {
            EnableColor = false,
            ConnectOverride = () => Result.Ok(),
            CalibrationInfoOverride = new TY_CAMERA_CALIB_INFO()
        };
        node.FetchFrameOverride = (_, _) => Task.FromResult(
            Result<PercipioFrame>.Ok(CreateDepthFrame()));
        PercipioCameraNode.PointCloudMapperOverride = (_, _, _, _) => new PointCloud
        {
            X = [1f],
            Y = [2f],
            Z = [3f]
        };

        try
        {
            await node.ExecuteAsync(context, CancellationToken.None);
            var captureTask = node.ContinuousCaptureTask;
            Assert.NotNull(captureTask);

            await firstCloud.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(captureTask!.IsCompleted);

            node.RequestStop();
            await captureTask;
        }
        finally
        {
            PercipioCameraNode.PointCloudMapperOverride = null;
            node.Dispose();
        }

        Assert.Equal(1, publisher.BeginCount);
        Assert.Equal(1, publisher.EndCount);
        Assert.Contains(context.Infos, message => message.Contains("发布点云成功", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ContinuousCapture_LogsMissingDepthFrameAndRetries()
    {
        var warningSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publisher = new FakePointCloudPublisher();
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("Trigger is not connected."),
            PointCloudSink = publisher,
            OnWarning = message =>
            {
                if (message.Contains("没有有效深度图", StringComparison.Ordinal))
                    warningSeen.TrySetResult();
            }
        };
        var node = new PercipioCameraNode
        {
            EnableColor = false,
            ConnectOverride = () => Result.Ok(),
            CalibrationInfoOverride = new TY_CAMERA_CALIB_INFO()
        };
        node.FetchFrameOverride = (_, _) => Task.FromResult(
            Result<PercipioFrame>.Ok(new PercipioFrame(default)));

        try
        {
            await node.ExecuteAsync(context, CancellationToken.None);
            var captureTask = node.ContinuousCaptureTask;
            Assert.NotNull(captureTask);

            await warningSeen.Task.WaitAsync(TimeSpan.FromSeconds(2));
            node.RequestStop();
            await captureTask!;
        }
        finally
        {
            node.Dispose();
        }

        Assert.Contains(context.Warnings, message => message.Contains("没有有效深度图", StringComparison.Ordinal));
        Assert.Equal(1, publisher.BeginCount);
        Assert.Equal(1, publisher.EndCount);
    }

    [Fact]
    public async Task ContinuousCapture_LogsFetchExceptionAndEndsWithoutFaulting()
    {
        var exceptionSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publisher = new FakePointCloudPublisher();
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("Trigger is not connected."),
            PointCloudSink = publisher
        };
        var node = new PercipioCameraNode
        {
            ConnectOverride = () => Result.Ok()
        };
        node.FetchFrameOverride = (_, _) =>
        {
            exceptionSeen.TrySetResult();
            throw new InvalidOperationException("SDK fetch failed");
        };

        await node.ExecuteAsync(context, CancellationToken.None);
        await exceptionSeen.Task.WaitAsync(TimeSpan.FromSeconds(2));
        node.RequestStop();
        await node.ContinuousCaptureTask!;

        Assert.Contains(context.Errors, message => message.Contains("SDK fetch failed", StringComparison.Ordinal));
        Assert.Equal(1, publisher.BeginCount);
        Assert.Equal(1, publisher.EndCount);
        node.Dispose();
    }

    [Fact]
    public async Task ContinuousCapture_LogsBufferRequeueFailureAndReconnects()
    {
        var releaseErrorSeen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("Trigger is not connected."),
            OnError = message =>
            {
                if (message.Contains("阶段=buffer.enqueue", StringComparison.Ordinal))
                    releaseErrorSeen.TrySetResult();
            }
        };
        var connectCalls = 0;
        var node = new PercipioCameraNode
        {
            ConnectOverride = () =>
            {
                if (Interlocked.Increment(ref connectCalls) > 1)
                    reconnected.TrySetResult();
                return Result.Ok();
            }
        };
        node.FetchFrameOverride = (_, _) =>
        {
            if (Volatile.Read(ref connectCalls) == 1)
                return Task.FromResult(Result<PercipioFrame>.Ok(
                    CreateDepthFrame(releaseResult: Result.Fail("simulated buffer return failure"))));

            return Task.FromResult(Result<PercipioFrame>.Ok(new PercipioFrame(default)));
        };

        await node.ExecuteAsync(context, CancellationToken.None);
        await releaseErrorSeen.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await reconnected.Task.WaitAsync(TimeSpan.FromSeconds(2));
        node.RequestStop();
        await node.ContinuousCaptureTask!;

        Assert.Contains(context.Errors, message =>
            message.Contains("阶段=buffer.enqueue", StringComparison.Ordinal) &&
            message.Contains("simulated buffer return failure", StringComparison.Ordinal));
        Assert.True(connectCalls >= 2);
        node.Dispose();
    }

    [Fact]
    public async Task ContinuousCapture_RetriesConnectionAfterConnectionFailure()
    {
        var secondConnection = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("Trigger is not connected.")
        };
        var node = new PercipioCameraNode();
        var connectCalls = 0;
        node.ConnectOverride = () =>
        {
            connectCalls++;
            if (connectCalls == 1)
                return Result.Fail("camera busy");

            secondConnection.TrySetResult();
            return Result.Ok();
        };
        node.FetchFrameOverride = (_, _) =>
            Task.FromResult(Result<PercipioFrame>.Ok(new PercipioFrame(default)));

        await node.ExecuteAsync(context, CancellationToken.None);
        await secondConnection.Task.WaitAsync(TimeSpan.FromSeconds(2));
        node.RequestStop();
        await node.ContinuousCaptureTask!;

        Assert.Equal(2, connectCalls);
        Assert.Contains(context.Errors, message =>
            message.Contains("接口/组件/触发/图像模式/采集阶段", StringComparison.Ordinal) &&
            message.Contains("camera busy", StringComparison.Ordinal));
        node.Dispose();
    }

    [Fact]
    public async Task TriggerNotConnected_PublishesMappedPointCloudAndEndsStreamWhenStopped()
    {
        var firstCloud = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publisher = new FakePointCloudPublisher();
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("Trigger is not connected."),
            PointCloudSink = publisher
        };
        var pointCloud = new PointCloud
        {
            X = [1f, 2f],
            Y = [3f, 4f],
            Z = [5f, 6f]
        };
        var node = new PercipioCameraNode
        {
            EnableColor = false,
            ConnectOverride = () => Result.Ok(),
            CalibrationInfoOverride = new TY_CAMERA_CALIB_INFO()
        };
        node.FetchFrameOverride = (_, _) => Task.FromResult(
            Result<PercipioFrame>.Ok(CreateDepthFrame()));
        PercipioCameraNode.PointCloudMapperOverride = (_, width, height, _) =>
        {
            Assert.Equal(2, width);
            Assert.Equal(1, height);
            return pointCloud;
        };
        publisher.OnPublished = _ =>
        {
            firstCloud.TrySetResult();
            node.RequestStop();
        };

        try
        {
            await node.ExecuteAsync(context, CancellationToken.None);
            var captureTask = node.ContinuousCaptureTask;
            Assert.NotNull(captureTask);
            await firstCloud.Task.WaitAsync(TimeSpan.FromSeconds(2));
            node.RequestStop();
            await captureTask!;
        }
        finally
        {
            PercipioCameraNode.PointCloudMapperOverride = null;
            node.Dispose();
        }

        Assert.Equal(1, publisher.BeginCount);
        Assert.Equal(1, publisher.EndCount);
        Assert.Single(publisher.PointClouds);
        Assert.Same(pointCloud, publisher.PointClouds[0]);
        Assert.Empty(context.Outputs);
    }

    [Fact]
    public async Task ContinuousCapture_DoesNotRetainImageOutputsAcrossFrames()
    {
        var thirdCloud = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publisher = new FakePointCloudPublisher();
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("Trigger is not connected."),
            PointCloudSink = publisher
        };
        var releasedFrames = 0;
        var node = new PercipioCameraNode
        {
            EnableColor = true,
            ConnectOverride = () => Result.Ok(),
            CalibrationInfoOverride = new TY_CAMERA_CALIB_INFO()
        };
        publisher.OnPublished = count =>
        {
            if (count >= 3)
            {
                thirdCloud.TrySetResult();
                node.RequestStop();
            }
        };
        node.FetchFrameOverride = (_, _) => Task.FromResult(
            Result<PercipioFrame>.Ok(CreateDepthFrame(() => Interlocked.Increment(ref releasedFrames))));
        PercipioCameraNode.PointCloudMapperOverride = (_, _, _, _) => new PointCloud
        {
            X = [1f],
            Y = [2f],
            Z = [3f]
        };

        try
        {
            await node.ExecuteAsync(context, CancellationToken.None);
            var captureTask = node.ContinuousCaptureTask;
            Assert.NotNull(captureTask);
            await thirdCloud.Task.WaitAsync(TimeSpan.FromSeconds(2));
            node.RequestStop();
            await captureTask!;
        }
        finally
        {
            PercipioCameraNode.PointCloudMapperOverride = null;
            node.Dispose();
        }

        Assert.Equal(3, publisher.PointClouds.Count);
        Assert.Equal(3, releasedFrames);
        Assert.Empty(context.Outputs);
    }

    [Fact]
    public void Camport4FrameAndEnumLayouts_MatchSdk()
    {
        Assert.Equal(80, Marshal.SizeOf<TY_ENUM_ENTRY>());
        Assert.Equal(0, Marshal.OffsetOf<TY_ENUM_ENTRY>(nameof(TY_ENUM_ENTRY.description)).ToInt32());
        Assert.Equal(64, Marshal.OffsetOf<TY_ENUM_ENTRY>(nameof(TY_ENUM_ENTRY.value)).ToInt32());
        Assert.Equal(68, Marshal.OffsetOf<TY_ENUM_ENTRY>(nameof(TY_ENUM_ENTRY.reserved)).ToInt32());

        Assert.Equal(80, Marshal.SizeOf<TY_IMAGE_DATA>());
        Assert.Equal(24, Marshal.OffsetOf<TY_IMAGE_DATA>(nameof(TY_IMAGE_DATA.buffer)).ToInt32());
        Assert.Equal(44, Marshal.OffsetOf<TY_IMAGE_DATA>(nameof(TY_IMAGE_DATA.reserved)).ToInt32());

        Assert.Equal(840, Marshal.SizeOf<TY_FRAME_DATA>());
        Assert.Equal(40, Marshal.OffsetOf<TY_FRAME_DATA>(nameof(TY_FRAME_DATA.image)).ToInt32());
    }

    [Fact]
    public void TriggerParameterLayout_MatchesCamport4Sdk()
    {
        Assert.Equal(130, Marshal.SizeOf<TY_TRIGGER_PARAM_EX>());
        Assert.Equal(0, Marshal.OffsetOf<TY_TRIGGER_PARAM_EX>(nameof(TY_TRIGGER_PARAM_EX.mode)).ToInt32());
        Assert.Equal(2, Marshal.OffsetOf<TY_TRIGGER_PARAM_EX>(nameof(TY_TRIGGER_PARAM_EX.reserved)).ToInt32());
    }

    private static PercipioFrame CreateDepthFrame(
        Action? onReleased = null,
        Result? releaseResult = null)
    {
        var buffer = Marshal.AllocHGlobal(sizeof(ushort) * 2);
        Marshal.WriteInt16(buffer, 0, 1000);
        Marshal.WriteInt16(buffer, sizeof(ushort), 2000);
        var frameData = new TY_FRAME_DATA
        {
            validCount = 1,
            image =
            [
                new TY_IMAGE_DATA
                {
                    componentID = TY_COMPONENT_ID.DEPTH_CAM,
                    buffer = buffer,
                    width = 2,
                    height = 1,
                    pixelFormat = (uint)TY_PIXEL_FORMAT.DEPTH16
                }
            ]
        };
        return new PercipioFrame(frameData, () =>
        {
            Marshal.FreeHGlobal(buffer);
            onReleased?.Invoke();
            return releaseResult ?? Result.Ok();
        });
    }

    private sealed class FakePointCloudPublisher
        : ILivePointCloudSink, ILivePointCloudPublisher
    {
        public int BeginCount { get; private set; }
        public int EndCount { get; private set; }
        public Action<int>? OnPublished { get; set; }
        public List<PointCloud> PointClouds { get; } = [];

        public void StartPointCloudStream(int pointCount, double animationAmplitude, int randomSeed) =>
            throw new NotSupportedException();

        public void BeginExternalPointCloudStream() => BeginCount++;

        public void PublishExternalPointCloud(PointCloud pointCloud)
        {
            PointClouds.Add(pointCloud);
            OnPublished?.Invoke(PointClouds.Count);
        }

        public void EndExternalPointCloudStream() => EndCount++;
    }

    private sealed class FakeExecutionContext : INodeExecutionContext
    {
        public bool? Trigger { get; init; }
        public Exception? GetInputException { get; init; }
        public Dictionary<string, object?> Outputs { get; } = [];
        public List<string> Infos { get; } = [];
        public List<string> Warnings { get; } = [];
        public List<string> Errors { get; } = [];
        public Action<string>? OnWarning { get; init; }
        public Action<string>? OnError { get; init; }
        public IProgress<NodeProgress> Progress { get; } = new Progress<NodeProgress>(_ => { });
        public ILiveFrameSink? LiveFrameSink => null;
        public ILivePointCloudSink? PointCloudSink { get; init; }
        public ILivePointCloudSink? LivePointCloudSink => PointCloudSink;

        public T GetInput<T>(string portName)
        {
            if (GetInputException is not null)
                throw GetInputException;

            return (T)(object)Trigger!.Value;
        }

        public void SetOutput<T>(string portName, T value) => Outputs[portName] = value;
        public void LogInfo(string message) => Infos.Add(message);
        public void LogWarning(string message)
        {
            Warnings.Add(message);
            OnWarning?.Invoke(message);
        }
        public void LogError(string message)
        {
            Errors.Add(message);
            OnError?.Invoke(message);
        }
    }
}
