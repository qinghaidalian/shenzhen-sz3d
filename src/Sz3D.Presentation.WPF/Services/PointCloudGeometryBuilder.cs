using System.Numerics;
using HelixToolkit;
using HelixToolkit.Maths;
using HelixToolkit.SharpDX;
using HelixToolkit.Wpf.SharpDX;
using Sz3D.Core.Infrastructure.Models;

namespace Sz3D.Presentation.WPF.Services;

/// <summary>
/// View 层点云几何体构建器（引用 SharpDX/HelixToolkit，仅 View 层使用）：把
/// <see cref="PointCloud"/> 的 SOA 数组逐元素拷入复用的 <see cref="Vector3Collection"/>（位置）与
/// <see cref="Color4Collection"/>（逐点色），产出/更新一个 <see cref="PointGeometry3D"/>。
/// 复用缓冲 + 容量预留 + 原地覆写，避免每帧大量临时分配；按固定/单帧缩放系数归一化到
/// <c>[0.05, 0.95]</c> 立方体以适配固定相机。逐点颜色带 R/G/B 非空且长度足够的守卫，
/// 不满足则单色回退并记一次 warning，绝不逐点越界。
/// </summary>
public sealed class PointCloudGeometryBuilder
{
    /// <summary>归一化目标立方体下界。</summary>
    private const float NormalizedMin = 0.05f;

    /// <summary>归一化目标立方体跨度（上界 0.95）。</summary>
    private const float NormalizedSpan = 0.9f;

    private readonly Action<string, string>? _log;

    // UI 侧复用缓冲（仅 UI 线程读写），与后台生成缓冲彼此独立、永不交叠。
    private Vector3Collection _positions = [];
    private Color4Collection _colors = [];

    // 固定缩放系数：实时流在首帧（基准范围）算一次后沿用，保持旋转/扰动下视觉稳定。
    private bool _hasFixedScale;
    private float _fixedMinX, _fixedMinY, _fixedMinZ, _fixedScale;

    private bool _loggedColorFallback;
    private bool _loggedInvalidPointCloud;

    /// <summary>以可选日志委托构造。</summary>
    /// <param name="log">日志回调 <c>(level, message)</c>，用于逐点颜色回退等告警；可为 <c>null</c>。</param>
    public PointCloudGeometryBuilder(Action<string, string>? log = null)
    {
        _log = log;
    }

    /// <summary>
    /// 用 <paramref name="cloud"/> 覆写 <paramref name="geometry"/> 的顶点与颜色并触发刷新。
    /// </summary>
    /// <param name="geometry">长期持有、被覆写的点几何体。</param>
    /// <param name="model">承载几何体的点模型（逐点颜色不可用时设其单色基色）。</param>
    /// <param name="cloud">本帧点云（SOA 数组）。</param>
    /// <param name="useFixedScale">
    /// <c>true</c>（实时流）：首帧算一次缩放系数后沿用；<c>false</c>（老链路一次性结果）：按本帧自身范围归一化。
    /// </param>
    public void Update(PointGeometry3D geometry, PointGeometryModel3D model, PointCloud cloud, bool useFixedScale)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(cloud);

        var count = Math.Min(cloud.Count, Math.Min(cloud.Y.Length, cloud.Z.Length));
        if (count == 0)
        {
            _positions = [];
            _colors = [];
            _hasFixedScale = false;
            geometry.Positions = _positions;
            geometry.Colors = null;
            return;
        }

        var validIndices = new List<int>(count);
        for (var i = 0; i < count; i++)
        {
            if (float.IsFinite(cloud.X[i]) && float.IsFinite(cloud.Y[i]) && float.IsFinite(cloud.Z[i]))
                validIndices.Add(i);
        }

        if (validIndices.Count == 0)
        {
            _positions = [];
            _colors = [];
            _hasFixedScale = false;
            geometry.Positions = _positions;
            geometry.Colors = null;
            if (!_loggedInvalidPointCloud)
            {
                _loggedInvalidPointCloud = true;
                _log?.Invoke("warning", "点云不包含有限的 XYZ 坐标，已清空 3D 视图");
            }
            return;
        }

        var validCount = validIndices.Count;

        // 归一化系数（固定或单帧）。
        float minX, minY, minZ, scale;
        if (useFixedScale && _hasFixedScale)
        {
            minX = _fixedMinX; minY = _fixedMinY; minZ = _fixedMinZ; scale = _fixedScale;
        }
        else
        {
            (minX, minY, minZ, scale) = ComputeNormalization(cloud, validIndices);
            if (useFixedScale)
            {
                _fixedMinX = minX; _fixedMinY = minY; _fixedMinZ = minZ; _fixedScale = scale;
                _hasFixedScale = true;
            }
        }

        // 位置缓冲：容量不足（首帧/点数变化）时重建，否则原地覆写并经重建触发刷新。
        var positionsCountChanged = _positions.Count != validCount;
        if (positionsCountChanged)
            _positions = new Vector3Collection(validCount);

        for (var positionIndex = 0; positionIndex < validCount; positionIndex++)
        {
            var sourceIndex = validIndices[positionIndex];
            var x = (cloud.X[sourceIndex] - minX) * scale + NormalizedMin;
            var y = (cloud.Y[sourceIndex] - minY) * scale + NormalizedMin;
            var z = (cloud.Z[sourceIndex] - minZ) * scale + NormalizedMin;
            var p = new Vector3(x, y, z);
            if (positionsCountChanged)
                _positions.Add(p);
            else
                _positions[positionIndex] = p;
        }

        // 逐点颜色守卫：R/G/B 均非空且长度均 >= Count 才走逐点色，否则单色回退。
        var hasPerPointColor =
            cloud.R is { } r && cloud.G is { } g && cloud.B is { } b &&
            r.Length >= count && g.Length >= count && b.Length >= count;

        if (hasPerPointColor)
        {
            var cr = cloud.R!;
            var cg = cloud.G!;
            var cb = cloud.B!;
            var colorsCountChanged = _colors.Count != validCount;
            if (colorsCountChanged)
                _colors = new Color4Collection(validCount);

            for (var colorIndex = 0; colorIndex < validCount; colorIndex++)
            {
                var sourceIndex = validIndices[colorIndex];
                var c = new Color4(cr[sourceIndex] / 255f, cg[sourceIndex] / 255f, cb[sourceIndex] / 255f, 1f);
                if (colorsCountChanged)
                    _colors.Add(c);
                else
                    _colors[colorIndex] = c;
            }
            geometry.Colors = _colors;
        }
        else
        {
            geometry.Colors = null;   // 单色回退：由 model.Color 着色
            if (!_loggedColorFallback)
            {
                _loggedColorFallback = true;
                _log?.Invoke("warning", "点云缺少逐点颜色（R/G/B 为空或长度不足），已回退为单色显示");
            }
        }

        // 原地覆写值类型元素后，主路径先尝试 UpdateVertices()（标脏重传）；
        // 该方法在部分版本对 PointGeometry3D 不触发刷新（见设计 §4.2），故始终再以
        // 「重新指派 Positions 引用」兜底确保变更通知生效（引用翻转必然触发）。
        geometry.UpdateVertices();
        geometry.Positions = _positions;
    }

    private static (float MinX, float MinY, float MinZ, float Scale) ComputeNormalization(
        PointCloud cloud,
        IReadOnlyList<int> validIndices)
    {
        var first = validIndices[0];
        var minX = cloud.X[first];
        var maxX = minX;
        var minY = cloud.Y[first];
        var maxY = minY;
        var minZ = cloud.Z[first];
        var maxZ = minZ;

        for (var i = 1; i < validIndices.Count; i++)
        {
            var index = validIndices[i];
            if (cloud.X[index] < minX) minX = cloud.X[index]; else if (cloud.X[index] > maxX) maxX = cloud.X[index];
            if (cloud.Y[index] < minY) minY = cloud.Y[index]; else if (cloud.Y[index] > maxY) maxY = cloud.Y[index];
            if (cloud.Z[index] < minZ) minZ = cloud.Z[index]; else if (cloud.Z[index] > maxZ) maxZ = cloud.Z[index];
        }

        var span = MathF.Max(MathF.Max(maxX - minX, maxY - minY), maxZ - minZ);
        if (span <= 1e-6f) span = 1f;
        return (minX, minY, minZ, NormalizedSpan / span);
    }

    /// <summary>
    /// 计算把点云等比缩放居中到 <c>[0.05, 0.95]</c> 立方体所需的最小值与统一缩放系数（纯数值，可单测）。
    /// </summary>
    /// <param name="xs">X 分量数组。</param>
    /// <param name="ys">Y 分量数组。</param>
    /// <param name="zs">Z 分量数组。</param>
    /// <param name="count">参与计算的点数（取各数组前 <paramref name="count"/> 个元素）。</param>
    /// <returns>各轴最小值与统一缩放系数 <c>(minX, minY, minZ, scale)</c>。</returns>
    public static (float MinX, float MinY, float MinZ, float Scale) ComputeNormalization(
        float[] xs, float[] ys, float[] zs, int count)
    {
        ArgumentNullException.ThrowIfNull(xs);
        ArgumentNullException.ThrowIfNull(ys);
        ArgumentNullException.ThrowIfNull(zs);
        if (count <= 0)
            return (0f, 0f, 0f, 1f);

        float minX = xs[0], maxX = xs[0];
        float minY = ys[0], maxY = ys[0];
        float minZ = zs[0], maxZ = zs[0];
        for (var i = 1; i < count; i++)
        {
            if (xs[i] < minX) minX = xs[i]; else if (xs[i] > maxX) maxX = xs[i];
            if (ys[i] < minY) minY = ys[i]; else if (ys[i] > maxY) maxY = ys[i];
            if (zs[i] < minZ) minZ = zs[i]; else if (zs[i] > maxZ) maxZ = zs[i];
        }

        var span = MathF.Max(MathF.Max(maxX - minX, maxY - minY), maxZ - minZ);
        if (span <= 1e-6f) span = 1f;
        return (minX, minY, minZ, NormalizedSpan / span);
    }

    /// <summary>
    /// 把 0~255 的字节颜色分量映射为 0~1 的浮点（纯函数，可单测）。
    /// </summary>
    /// <param name="component">0~255 的颜色分量。</param>
    /// <returns>0~1 的浮点值。</returns>
    public static float ByteToFloat(byte component) => component / 255f;
}
