using System.Reflection;
using System.Runtime.InteropServices;
using Sz3D.Plugins.Percipio.Native;

namespace Sz3D.Plugins.Percipio.Tests;

public sealed class TYApiTests
{
    [Fact]
    public void TYInitLib_MapsToCamport4NativeEntryPoint()
    {
        var method = typeof(TYApi).GetMethod(nameof(TYApi.TYInitLib), BindingFlags.Public | BindingFlags.Static);
        var import = method?.GetCustomAttribute<DllImportAttribute>();

        Assert.NotNull(method);
        Assert.NotNull(import);
        Assert.Equal("_TYInitLib", import!.EntryPoint);
        Assert.Equal("tycam.dll", import.Value);
    }
}
