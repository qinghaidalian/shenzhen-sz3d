using System.IO;

namespace Sz3D.Presentation.WPF.Tests;

/// <summary>
/// 需要真实 C++ 算子 DLL 的集成测试。DLL 不存在（CMake 缺失或已跳过原生构建）时测试显示为 Skipped，不算失败（验收 17）。
/// 与 Sz3D.Plugins.Native.Tests 中的同名特性实现相同（两个测试项目互不引用）。
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NativeFactAttribute : FactAttribute
{
    /// <summary>跳过原因。</summary>
    public const string MissingReason = "未构建 C++ 算子（CMake 缺失或已跳过）";

    /// <summary>检查测试所需的 DLL 是否存在。</summary>
    /// <param name="relativeDllPath">相对 <see cref="AppContext.BaseDirectory"/> 的 DLL 路径。</param>
    public NativeFactAttribute(string relativeDllPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(relativeDllPath);
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, relativeDllPath))) Skip = MissingReason;
    }
}
