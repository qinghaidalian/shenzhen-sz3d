using System.IO;
using Microsoft.Win32;

namespace Sz3D.Presentation.WPF.Services;

/// <summary>基于 <see cref="Microsoft.Win32"/> 通用对话框的 <see cref="IFileDialogService"/> 实现。</summary>
public sealed class FileDialogService : IFileDialogService
{
    // Sz3D 项目文件过滤器（.sz3d，JSON 格式）；扩展名取自 ProjectSerializer.Extension 单一来源
    private static readonly string ProjectFilter =
        $"Sz3D 项目文件 (*{ProjectSerializer.Extension})|*{ProjectSerializer.Extension}|所有文件 (*.*)|*.*";

    /// <summary>默认起始目录：应用当前工作目录（即程序安装/运行目录）。</summary>
    private static string DefaultDirectory => AppContext.BaseDirectory;

    /// <inheritdoc/>
    public string? OpenProjectFile()
    {
        var dlg = new OpenFileDialog
        {
            Title            = "加载项目",
            Filter           = ProjectFilter,
            DefaultExt       = ProjectSerializer.Extension,
            InitialDirectory = DefaultDirectory,
            CheckFileExists  = true,
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    /// <inheritdoc/>
    public string? SaveProjectFileAs(string suggestedFileName)
    {
        var dlg = new SaveFileDialog
        {
            Title            = "保存项目",
            Filter           = ProjectFilter,
            DefaultExt       = ProjectSerializer.Extension,
            AddExtension     = true,
            InitialDirectory = DefaultDirectory,
            FileName         = suggestedFileName,
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    /// <inheritdoc/>
    public string? OpenFile(string title, string filter, string? initialPath)
    {
        var dlg = new OpenFileDialog
        {
            Title            = title,
            Filter           = filter,
            InitialDirectory = ResolveInitialDirectory(initialPath),
            CheckFileExists  = true,
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    /// <summary>当前路径所在目录存在时用它作起始目录，否则回退到 <see cref="DefaultDirectory"/>。</summary>
    private static string ResolveInitialDirectory(string? initialPath)
    {
        if (string.IsNullOrWhiteSpace(initialPath)) return DefaultDirectory;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(initialPath));
            return !string.IsNullOrEmpty(dir) && Directory.Exists(dir) ? dir : DefaultDirectory;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException
                                       or System.Security.SecurityException)
        {
            // 参数里存的路径格式非法：不是错误，只是没有可用的起始目录，回退缺省目录。
            return DefaultDirectory;
        }
    }
}
