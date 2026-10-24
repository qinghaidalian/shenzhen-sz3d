using OpenCvSharp;

namespace Sz3D.Plugins.Cameras.Local2D;

/// <summary>
/// 本地摄像头采集循环（纯 OpenCvSharp，零 WPF 依赖）。
/// 打开设备、按目标帧率循环抓帧并编码为 JPEG 字节回调；
/// 自身不停止会话、不触碰外部状态，致命时正常返回或结束，设备由 <c>using</c> 的 finally 释放。
/// </summary>
public static class LocalCameraCaptureLoop
{
    private const int ReadFailureThreshold = 30;

    /// <summary>
    /// 运行一路采集循环直到被取消或致命失败。
    /// </summary>
    /// <param name="index">本地摄像头设备索引。</param>
    /// <param name="onOpened">设备成功打开后立即调用一次（UI 侧据此回送「实时采集中」）。</param>
    /// <param name="onFrame">每成功读取并编码一帧时回调一次，参数为 JPEG 字节。</param>
    /// <param name="log">日志回调 <c>(level, message)</c>，由调用方封送后写入日志视图。</param>
    /// <param name="targetFps">目标采集帧率（源头限速，避免后台 CPU 满载）。</param>
    /// <param name="cancellationToken">取消信号，取消后循环退出并释放设备。</param>
    /// <returns>表示采集循环的异步任务。</returns>
    public static async Task RunAsync(
        int index,
        Action onOpened,
        Action<byte[]> onFrame,
        Action<string, string> log,
        int targetFps,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onOpened);
        ArgumentNullException.ThrowIfNull(onFrame);
        ArgumentNullException.ThrowIfNull(log);

        var intervalMs = Math.Max(1, 1000 / Math.Max(1, targetFps));

        try
        {
            using var capture = new VideoCapture(index);
            if (!capture.IsOpened())
            {
                log("error", $"打不开摄像头(index={index})：设备不存在或被占用");
                return;   // finally（using）仍会释放
            }

            onOpened();
            log("info", "摄像头已打开，开始采集");

            using var mat = new Mat();
            var consecutiveReadFailures = 0;

            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    if (!capture.Read(mat) || mat.Empty())
                    {
                        consecutiveReadFailures++;
                        if (consecutiveReadFailures == 1)
                            log("warning", "读帧失败或空帧，已跳过");
                        if (consecutiveReadFailures >= ReadFailureThreshold)
                        {
                            log("error", "连续读帧失败，结束采集");
                            return;   // 由调用方的收尾逻辑统一复位状态
                        }
                    }
                    else
                    {
                        consecutiveReadFailures = 0;
                        if (!Cv2.ImEncode(".jpg", mat, out var buffer))
                            log("warning", "帧编码失败，已跳过");
                        else
                            onFrame(buffer);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // 单帧读取/编码异常可恢复：记日志后继续下一轮，不中断整个循环
                    log("warning", $"读帧/编码异常，已跳过：{ex.Message}");
                }

                await Task.Delay(intervalMs, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            log("info", "采集已停止，摄像头已释放");
        }
        catch (Exception ex)
        {
            log("error", $"采集循环异常：{ex.Message}");
        }
    }
}
