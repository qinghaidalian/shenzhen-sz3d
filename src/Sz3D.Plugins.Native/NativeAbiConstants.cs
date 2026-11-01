namespace Sz3D.Plugins.Native;

/// <summary>与 <c>abi.h</c> 对应的常量及宿主侧读取上限。</summary>
internal static class NativeAbiConstants
{
    /// <summary>宿主支持的 ABI 版本（<c>SZ3D_ABI_VERSION</c>）。</summary>
    public const uint AbiVersion = 1;

    /// <summary>自描述 JSON 的最大字节数（不含 NUL）；达到此长度仍未遇到 NUL 视为非法。</summary>
    public const int MaxDescriptorBytes = 1 << 20;

    /// <summary>原生字符串（last_error、String 输出）的最大字节数。</summary>
    public const int MaxStringBytes = 16 * 1024 * 1024;
}
