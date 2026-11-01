namespace Sz3D.Plugins.Native.Descriptors;

/// <summary>描述符中的一个端口。</summary>
internal sealed class NativePortDescriptorDto
{
    /// <summary>端口名。</summary>
    public string? Name { get; set; }

    /// <summary>端口类型：PointCloud | Image | Double | Int | Bool | String。</summary>
    public string? Type { get; set; }

    /// <summary>是否可选（仅输入有效）。</summary>
    public bool? Optional { get; set; }
}
