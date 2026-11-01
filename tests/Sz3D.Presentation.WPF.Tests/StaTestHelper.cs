using System.Runtime.ExceptionServices;
using System.Windows;

namespace Sz3D.Presentation.WPF.Tests;

/// <summary>在独立 STA 线程上运行 WPF 相关测试代码（xUnit 2 没有内置 STA 支持）。</summary>
internal static class StaTestHelper
{
    /// <summary>参数编辑模板字典的 pack URI。</summary>
    public static readonly Uri ParameterEditorsUri =
        new("pack://application:,,,/Sz3D.Presentation.WPF;component/Views/Parameters/ParameterEditors.xaml");

    /// <summary>在新 STA 线程上执行 <paramref name="action"/>，并把线程内异常原样重新抛出。</summary>
    public static void Run(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                // 测试进程没有 Application，先触发 pack:// 协议注册
                _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
                action();
            }
            catch (Exception ex)
            {
                failure = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }

    /// <summary>加载参数编辑模板字典（须在 <see cref="Run"/> 内调用）。</summary>
    public static ResourceDictionary LoadParameterEditors() => new() { Source = ParameterEditorsUri };
}
