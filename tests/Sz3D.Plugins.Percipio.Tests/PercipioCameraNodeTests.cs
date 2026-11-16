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
    public async Task TriggerNotConnected_ExecutesContinuousCaptureUntilCanceled()
    {
        using var cancellationSource = new CancellationTokenSource();
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("Trigger is not connected.")
        };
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
            if (fetchCalls == 2)
                cancellationSource.Cancel();

            return Task.FromResult(Result<PercipioFrame>.Ok(new PercipioFrame(default)));
        };

        await node.ExecuteAsync(context, cancellationSource.Token);
        var captureTask = node.ContinuousCaptureTask;
        Assert.NotNull(captureTask);
        await captureTask!;

        Assert.Equal(1, connectCalls);
        Assert.Equal(2, fetchCalls);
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
        using var cancellationSource = new CancellationTokenSource();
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

            cancellationSource.Cancel();
            return Task.FromResult(Result<PercipioFrame>.Ok(new PercipioFrame(default)));
        };

        await node.ExecuteAsync(context, cancellationSource.Token);
        await node.ContinuousCaptureTask!;

        Assert.Equal(2, fetchCalls);
        Assert.Contains(context.Errors, message => message.Contains("temporary frame failure", StringComparison.Ordinal));
        node.Dispose();
    }

    [Fact]
    public async Task ContinuousCapture_LogsFetchExceptionAndEndsWithoutFaulting()
    {
        using var cancellationSource = new CancellationTokenSource();
        var publisher = new FakePointCloudPublisher(cancellationSource);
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
            cancellationSource.Cancel();
            throw new InvalidOperationException("SDK fetch failed");
        };

        await node.ExecuteAsync(context, cancellationSource.Token);
        var task = node.ContinuousCaptureTask;
        Assert.NotNull(task);
        await task!;

        Assert.Contains(context.Errors, message => message.Contains("SDK fetch failed", StringComparison.Ordinal));
        Assert.Equal(1, publisher.BeginCount);
        Assert.Equal(1, publisher.EndCount);
        node.Dispose();
    }

    [Fact]
    public async Task ContinuousCapture_RetriesConnectionAfterConnectionFailure()
    {
        using var cancellationSource = new CancellationTokenSource();
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("Trigger is not connected.")
        };
        var node = new PercipioCameraNode();
        var connectCalls = 0;
        node.ConnectOverride = () =>
        {
            connectCalls++;
            return connectCalls == 1 ? Result.Fail("camera busy") : Result.Ok();
        };
        node.FetchFrameOverride = (_, _) =>
        {
            cancellationSource.Cancel();
            return Task.FromResult(Result<PercipioFrame>.Ok(new PercipioFrame(default)));
        };

        await node.ExecuteAsync(context, cancellationSource.Token);
        await node.ContinuousCaptureTask!;

        Assert.Equal(2, connectCalls);
        Assert.Contains(context.Errors, message => message.Contains("camera busy", StringComparison.Ordinal));
        node.Dispose();
    }

    [Fact]
    public async Task TriggerNotConnected_PublishesMappedPointCloudAndEndsStreamWhenCanceled()
    {
        using var cancellationSource = new CancellationTokenSource();
        var publisher = new FakePointCloudPublisher(cancellationSource);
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

        try
        {
            await node.ExecuteAsync(context, cancellationSource.Token);
            await node.ContinuousCaptureTask!;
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
        using var cancellationSource = new CancellationTokenSource();
        var publisher = new FakePointCloudPublisher(cancellationSource, stopAfter: 3);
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
            await node.ExecuteAsync(context, cancellationSource.Token);
            await node.ContinuousCaptureTask!;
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
    public void TriggerParameterLayout_MatchesCamport4Sdk()
    {
        Assert.Equal(130, Marshal.SizeOf<TY_TRIGGER_PARAM_EX>());
        Assert.Equal(0, Marshal.OffsetOf<TY_TRIGGER_PARAM_EX>(nameof(TY_TRIGGER_PARAM_EX.mode)).ToInt32());
        Assert.Equal(2, Marshal.OffsetOf<TY_TRIGGER_PARAM_EX>(nameof(TY_TRIGGER_PARAM_EX.reserved)).ToInt32());
    }

    private static PercipioFrame CreateDepthFrame(Action? onReleased = null)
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
        });
    }

    private sealed class FakePointCloudPublisher(
        CancellationTokenSource cancellationSource,
        int stopAfter = 1)
        : ILivePointCloudSink, ILivePointCloudPublisher
    {
        public int BeginCount { get; private set; }
        public int EndCount { get; private set; }
        public List<PointCloud> PointClouds { get; } = [];

        public void StartPointCloudStream(int pointCount, double animationAmplitude, int randomSeed) =>
            throw new NotSupportedException();

        public void BeginExternalPointCloudStream() => BeginCount++;

        public void PublishExternalPointCloud(PointCloud pointCloud)
        {
            PointClouds.Add(pointCloud);
            if (PointClouds.Count >= stopAfter)
                cancellationSource.Cancel();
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
        public void LogWarning(string message) => Warnings.Add(message);
        public void LogError(string message) => Errors.Add(message);
    }
}
