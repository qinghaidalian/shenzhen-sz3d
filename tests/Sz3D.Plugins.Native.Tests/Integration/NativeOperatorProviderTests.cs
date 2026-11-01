using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Plugins.Native.Tests.Integration;

/// <summary>真实目录扫描：有效库、文本文件冒充的 DLL、无导出的 PE、不匹配命名的文件、重复 pluginId（D15、验收 13）。</summary>
[Trait("Category", "Integration")]
public sealed class NativeOperatorProviderTests : IDisposable
{
    private const string Dll = NativeTestLibraries.AlgorithmsDll;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "Sz3D.Native.Tests", Guid.NewGuid().ToString("N"));

    public NativeOperatorProviderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 注册了算子的库在进程生命周期内不释放（D3），其副本仍被锁定；临时目录留给系统清理，不影响测试结论
        }
    }

    private void CopyAlgorithms(string fileName) =>
        File.Copy(NativeTestLibraries.FullPath(Dll), Path.Combine(_dir, fileName));

    private static bool Mentions(OperatorDiagnostic d, string fileName) =>
        d.Message.Contains(fileName, StringComparison.OrdinalIgnoreCase);

    [NativeFact(Dll)]
    public void MixedDirectory_RegistersOnlyValidLibrary_AndReportsEachBadFile()
    {
        CopyAlgorithms("Sz3D.Native.Algorithms.dll");
        File.WriteAllText(Path.Combine(_dir, "Sz3D.Native.Bad.dll"), "这不是一个 DLL");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Sz3D.Plugins.Native.dll"), Path.Combine(_dir, "Sz3D.Native.NoExports.dll"));
        CopyAlgorithms("other.dll");   // 不匹配 Sz3D.Native.*.dll；如果被加载，会因 pluginId 重复而产生诊断

        var (types, diagnostics) = NativeTestLibraries.Discover(_dir);

        Assert.Equal(4, types.Count);
        Assert.All(types, t => Assert.StartsWith("sz3d.native.algorithms:", t.TypeId));

        var info = Assert.Single(diagnostics, d => d.Level == "info");
        Assert.Contains("C++ 算子库 sz3d.native.algorithms 1.0.0 已加载，算子数量=4", info.Message);

        const string badPrefix = "C++ 算子库加载失败 Sz3D.Native.Bad.dll：";
        var bad = Assert.Single(diagnostics, d => Mentions(d, "Sz3D.Native.Bad.dll"));
        Assert.Equal("error", bad.Level);
        Assert.StartsWith(badPrefix, bad.Message);
        Assert.False(string.IsNullOrWhiteSpace(bad.Message[badPrefix.Length..]), "冒号后应带有加载失败原因");

        var noExports = Assert.Single(diagnostics, d => Mentions(d, "Sz3D.Native.NoExports.dll"));
        Assert.Equal("error", noExports.Level);

        Assert.DoesNotContain(diagnostics, d => Mentions(d, "other.dll"));
        Assert.Equal(3, diagnostics.Count);
    }

    [NativeFact(Dll)]
    public void DuplicatePluginId_SecondCopyIsReportedAndSkipped()
    {
        CopyAlgorithms("Sz3D.Native.A.dll");
        CopyAlgorithms("Sz3D.Native.B.dll");

        var (types, diagnostics) = NativeTestLibraries.Discover(_dir);

        Assert.Equal(4, types.Count);
        Assert.Equal(4, types.Select(t => t.TypeId).Distinct(StringComparer.Ordinal).Count());
        var info = Assert.Single(diagnostics, d => d.Level == "info");
        Assert.Contains("（Sz3D.Native.A.dll）", info.Message);
        var error = Assert.Single(diagnostics, d => d.Level == "error");
        Assert.Contains("sz3d.native.algorithms", error.Message);
        Assert.Contains("Sz3D.Native.B.dll", error.Message);
    }
}
