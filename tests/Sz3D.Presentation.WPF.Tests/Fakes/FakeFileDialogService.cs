using Sz3D.Presentation.WPF.Services;

namespace Sz3D.Presentation.WPF.Tests.Fakes;

/// <summary>测试用文件对话框：返回预设结果并记录调用。</summary>
internal sealed class FakeFileDialogService : IFileDialogService
{
    /// <summary><see cref="OpenFile"/> 的返回值；<c>null</c> 模拟用户取消。</summary>
    public string? OpenFileResult { get; set; }

    public int OpenProjectFileCalls { get; private set; }

    public List<(string Title, string Filter, string? InitialPath)> OpenFileCalls { get; } = [];

    public string? OpenProjectFile()
    {
        OpenProjectFileCalls++;
        return null;
    }

    public string? SaveProjectFileAs(string suggestedFileName) => null;

    public string? OpenFile(string title, string filter, string? initialPath)
    {
        OpenFileCalls.Add((title, filter, initialPath));
        return OpenFileResult;
    }
}
