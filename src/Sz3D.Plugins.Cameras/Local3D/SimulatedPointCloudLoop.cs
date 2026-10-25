using Sz3D.Core.Infrastructure.Models;

namespace Sz3D.Plugins.Cameras.Local3D;

/// <summary>
/// 模拟点云生成循环（纯逻辑，零 WPF/SharpDX 依赖）。
/// 在后台线程持续生成 500 万~600 万点的模拟实验点云，对一组稳定基准点集施加
/// 正弦扰动 + 绕 Y 轴缓慢旋转，并按高度/到中心距离渐变上色，按目标帧率循环刷新。
/// 使用 3 缓冲环（A/B/C）轮转复用数组、每帧原地覆写，避免每帧分配压垮 GC；
/// 自身不停止会话、不触碰外部状态，致命时正常返回或结束。
/// </summary>
public static class SimulatedPointCloudLoop
{
    /// <summary>缓冲环组数（A/B/C）。推出的那组在 UI 消费完成前不被复用，消除撕裂窗口。</summary>
    private const int RingSize = 3;

    /// <summary>
    /// 运行一路点云生成循环直到被取消或致命失败。
    /// </summary>
    /// <param name="pointCount">每帧生成的点数。</param>
    /// <param name="amplitude">正弦扰动幅度（控制起伏可见强度）。</param>
    /// <param name="seed">随机种子（可复现基准点集）。</param>
    /// <param name="onStarted">首帧前立即调用一次（UI 侧据此回送「流进行中」）。</param>
    /// <param name="onCloud">每生成一帧时回调一次，参数为复用缓冲封装的 <see cref="PointCloud"/>。</param>
    /// <param name="log">日志回调 <c>(level, message)</c>，由调用方封送后写入日志视图。</param>
    /// <param name="targetFps">目标生成帧率（源头限速，避免后台 CPU/GC 满载）。</param>
    /// <param name="cancellationToken">取消信号，取消后循环退出。</param>
    /// <returns>表示生成循环的异步任务。</returns>
    public static async Task RunAsync(
        int pointCount,
        double amplitude,
        int seed,
        Action onStarted,
        Action<PointCloud> onCloud,
        Action<string, string> log,
        int targetFps,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onStarted);
        ArgumentNullException.ThrowIfNull(onCloud);
        ArgumentNullException.ThrowIfNull(log);

        var intervalMs = Math.Max(1, 1000 / Math.Max(1, targetFps));

        try
        {
            onStarted();
            log("info", "3D 点云流已启动，开始生成");

            // 循环外用 Random(seed) 生成稳定基准点集（分布在单位立方体内），循环内只做扰动/旋转。
            var random = new Random(seed);
            var baseX = new float[pointCount];
            var baseY = new float[pointCount];
            var baseZ = new float[pointCount];
            for (var i = 0; i < pointCount; i++)
            {
                baseX[i] = (float)(random.NextDouble() * 2.0 - 1.0);
                baseY[i] = (float)(random.NextDouble() * 2.0 - 1.0);
                baseZ[i] = (float)(random.NextDouble() * 2.0 - 1.0);
            }

            // 3 缓冲环：每组一套 float[] 位置 + byte[] 颜色，轮转填充复用（仅后台线程读写）。
            var ringX = new float[RingSize][];
            var ringY = new float[RingSize][];
            var ringZ = new float[RingSize][];
            var ringR = new byte[RingSize][];
            var ringG = new byte[RingSize][];
            var ringB = new byte[RingSize][];
            for (var k = 0; k < RingSize; k++)
            {
                ringX[k] = new float[pointCount];
                ringY[k] = new float[pointCount];
                ringZ[k] = new float[pointCount];
                ringR[k] = new byte[pointCount];
                ringG[k] = new byte[pointCount];
                ringB[k] = new byte[pointCount];
            }

            var ring = 0;
            var phase = 0.0;
            const double phaseStep = 0.08;     // 每帧相位推进，形成持续起伏
            const double rotationStep = 0.015; // 每帧绕 Y 轴旋转角增量（弧度）
            var theta = 0.0;

            const float amplitudeFactor = 3.0f; // 扰动内部波数系数，让不同点错相位呈现起伏

            while (!cancellationToken.IsCancellationRequested)
            {
                var x = ringX[ring];
                var y = ringY[ring];
                var z = ringZ[ring];
                var r = ringR[ring];
                var g = ringG[ring];
                var b = ringB[ring];

                var cosT = (float)Math.Cos(theta);
                var sinT = (float)Math.Sin(theta);
                var amp = (float)amplitude;

                // 原地覆写当前环组：正弦扰动 + 绕 Y 轴旋转 + 按高度/距离渐变上色（纯数组、无 LINQ 逐点分配）
                for (var i = 0; i < pointCount; i++)
                {
                    var bx = baseX[i];
                    var by = baseY[i];
                    var bz = baseZ[i];

                    // 正弦扰动：沿各点基准坐标错相位起伏
                    var offset = amp * (float)Math.Sin(phase + amplitudeFactor * (bx + by + bz));
                    var px = bx + offset;
                    var py = by + offset;
                    var pz = bz + offset;

                    // 绕 Y 轴旋转：x' = x·cosθ - z·sinθ，z' = x·sinθ + z·cosθ
                    x[i] = px * cosT - pz * sinT;
                    y[i] = py;
                    z[i] = px * sinT + pz * cosT;

                    // 上色：按高度 Y（[-1,1] → [0,1]）渐变，低→蓝、高→红
                    var t = Math.Clamp((py + 1.0f) * 0.5f, 0f, 1f);
                    r[i] = (byte)(t * 255f);
                    g[i] = (byte)((1f - Math.Abs(t - 0.5f) * 2f) * 255f);
                    b[i] = (byte)((1f - t) * 255f);
                }

                onCloud(new PointCloud { X = x, Y = y, Z = z, R = r, G = g, B = b });

                ring = (ring + 1) % RingSize;
                phase += phaseStep;
                theta += rotationStep;

                await Task.Delay(intervalMs, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            log("info", "3D 点云流已停止");
        }
        catch (Exception ex)
        {
            log("error", $"点云生成异常：{ex.Message}");
        }
    }
}
