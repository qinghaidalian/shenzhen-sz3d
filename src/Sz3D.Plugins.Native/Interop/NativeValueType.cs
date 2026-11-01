namespace Sz3D.Plugins.Native.Interop;

/// <summary><c>sz3d_value_type</c>。</summary>
internal enum NativeValueType
{
    /// <summary>无数据（可选输入未连线 / 输出未产出）。</summary>
    None = 0,
    /// <summary>点云。</summary>
    PointCloud = 1,
    /// <summary>原始像素图像。</summary>
    Image = 2,
    /// <summary>double。</summary>
    Double = 3,
    /// <summary>int64（C# 端口为 int）。</summary>
    Int = 4,
    /// <summary>int32 0/1。</summary>
    Bool = 5,
    /// <summary>UTF-8，以 NUL 结尾。</summary>
    String = 6,
}
