using System.Globalization;
using System.Windows.Input;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Presentation.WPF.Commands;
using Sz3D.Presentation.WPF.Services;

namespace Sz3D.Presentation.WPF.ViewModels;

/// <summary>
/// 属性面板中的一个可编辑参数。只通过 <see cref="INodeParameterSource"/> 读写，
/// C# 节点（[NodeParameter] 反射适配）与 C++ 原生节点（自描述）共用同一套编辑器。
/// </summary>
public sealed class ParameterViewModel : ViewModelBase
{
    /// <summary>浏览对话框的缺省过滤器。</summary>
    private const string DefaultFileFilter = "所有文件 (*.*)|*.*";

    /// <summary><see cref="Math.Round(double, int)"/> 允许的最大小数位数。</summary>
    private const int MaxRoundDecimals = 15;

    private readonly INodeParameterSource _source;
    private readonly ParameterDescriptor _descriptor;
    private readonly Action<string, string>? _log;
    private readonly IFileDialogService? _dialogs;
    private bool _showGroupHeader;

    /// <summary>创建一个绑定到节点参数源中某个参数的视图模型。</summary>
    /// <param name="source">参数所属节点的参数源。</param>
    /// <param name="descriptor">该参数的描述符。</param>
    /// <param name="log">日志回调 <c>(level, message)</c>，用于记录非法输入；可为 <c>null</c>。</param>
    /// <param name="dialogs">文件对话框服务，供文件路径参数的浏览按钮使用；为 <c>null</c> 时浏览不可用。</param>
    public ParameterViewModel(
        INodeParameterSource source,
        ParameterDescriptor descriptor,
        Action<string, string>? log = null,
        IFileDialogService? dialogs = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(descriptor);
        _source     = source;
        _descriptor = descriptor;
        _log        = log;
        _dialogs    = dialogs;

        EditorKind = descriptor.Kind switch
        {
            ParameterKind.Bool     => ParameterEditorKind.Bool,
            ParameterKind.Enum     => ParameterEditorKind.Enum,
            ParameterKind.FilePath => ParameterEditorKind.FilePath,
            ParameterKind.Int or ParameterKind.Double
                when descriptor.Minimum is not null && descriptor.Maximum is not null
                                   => ParameterEditorKind.NumericRange,
            _                      => ParameterEditorKind.Text,
        };
        ToolTip = BuildToolTip(descriptor);
        BrowseCommand = new RelayCommand<object>(_ => Browse(), _ => _dialogs is not null);
    }

    /// <summary>参数名（持久化键）。</summary>
    public string Name => _descriptor.Name;

    /// <summary>面板显示名。</summary>
    public string DisplayName => _descriptor.DisplayName;

    /// <summary>标签文本：有单位时为 <c>显示名 (单位)</c>，否则为显示名。</summary>
    public string Label => string.IsNullOrEmpty(_descriptor.Unit)
        ? DisplayName
        : $"{DisplayName} ({_descriptor.Unit})";

    /// <summary>标签提示：参数说明与范围/步长；都没有时为 <c>null</c>（不显示提示）。</summary>
    public string? ToolTip { get; }

    /// <summary>参数编辑类型。</summary>
    public ParameterKind Kind => _descriptor.Kind;

    /// <summary>属性面板选用的编辑器种类。</summary>
    public ParameterEditorKind EditorKind { get; }

    /// <summary>是否为布尔参数。</summary>
    public bool IsBool => Kind == ParameterKind.Bool;

    /// <summary>分组名（可为 <c>null</c>），分组标题的文字来源。</summary>
    public string? Group => _descriptor.Group;

    /// <summary>是否在本参数上方显示分组标题（由 <see cref="NodeEditorViewModel"/> 设置）。</summary>
    public bool ShowGroupHeader
    {
        get => _showGroupHeader;
        internal set => Set(ref _showGroupHeader, value);
    }

    /// <summary>
    /// 以字符串形式读写当前参数值，供项目文件（.sz3d）持久化统一走文本通道。
    /// 设值失败（非法输入）时保持原值并记 warning。
    /// </summary>
    public string SerializedValue
    {
        get => _source.GetValue(Name);
        set
        {
            TrySet(value);
            NotifyValueChanged();
        }
    }

    /// <summary>文本框绑定的参数值。</summary>
    public string Text
    {
        get => _source.GetValue(Name);
        set
        {
            TrySet(value);
            NotifyValueChanged();
        }
    }

    /// <summary>
    /// 布尔型参数值。非 bool 参数读取时返回 false、写入时忽略；bool 参数写入 <c>True</c> / <c>False</c>。
    /// </summary>
    public bool BoolValue
    {
        get => IsBool && bool.TryParse(_source.GetValue(Name), out var b) && b;
        set
        {
            if (!IsBool) return;
            TrySet(value ? "True" : "False");
            NotifyValueChanged();
        }
    }

    /// <summary>枚举参数的可选项；非枚举参数为空列表。</summary>
    public IReadOnlyList<string> Options => _descriptor.Options ?? [];

    /// <summary>
    /// 下拉框选中项：读取时在 <see cref="Options"/> 中不区分大小写匹配当前值，匹配不到为 <c>null</c>。
    /// 写入 <c>null</c> 时直接忽略（来自 ComboBox 自身的回写，不是用户操作）。
    /// </summary>
    public string? SelectedOption
    {
        get
        {
            var current = _source.GetValue(Name);
            return Options.FirstOrDefault(o => string.Equals(o, current, StringComparison.OrdinalIgnoreCase));
        }
        set
        {
            if (value is null) return;
            TrySet(value);
            NotifyValueChanged();
        }
    }

    /// <summary>最小值（滑条用）。</summary>
    public double? Minimum => _descriptor.Minimum;

    /// <summary>最大值（滑条用）。</summary>
    public double? Maximum => _descriptor.Maximum;

    /// <summary>步长（滑条用）。</summary>
    public double? Step => _descriptor.Step;

    /// <summary>
    /// 滑条绑定的数值。读取：先按 InvariantCulture 解析当前值，失败再按当前区域性，都失败返回 <see cref="Minimum"/>。
    /// 写入：量化到步长 → 限制到范围 → 与当前值相等则不写（幂等）→ 否则写回。
    /// </summary>
    public double NumericValue
    {
        get
        {
            var text = _source.GetValue(Name);
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return v;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out v)) return v;
            return Minimum ?? 0;
        }
        set
        {
            if (!double.IsFinite(value)) return;

            var q = value;
            if (Step is { } s && s > 0 && double.IsFinite(s))
            {
                // 以 0 为基准按步长取整，再按步长的小数位数舍入，消除二进制浮点噪声（0.30000000000000004 → 0.3）。
                q = Math.Round(value / s, MidpointRounding.AwayFromZero) * s;
                q = Math.Round(q, Decimals(s));
            }
            if (Kind == ParameterKind.Int)
                q = Math.Round(q, MidpointRounding.AwayFromZero);
            q = Math.Clamp(q, Minimum ?? double.NegativeInfinity, Maximum ?? double.PositiveInfinity);

            var current = _source.GetValue(Name);
            if (double.TryParse(current, NumberStyles.Float, CultureInfo.InvariantCulture, out var cur) && cur == q)
            {
                // 值未变：不写回、不记日志，只让滑条回到量化后的位置。
                OnPropertyChanged();
                return;
            }

            TrySet(Kind == ParameterKind.Int
                ? ((long)q).ToString(CultureInfo.InvariantCulture)
                : q.ToString("R", CultureInfo.InvariantCulture));
            NotifyValueChanged();
        }
    }

    /// <summary>浏览文件命令：选中文件后写入 <see cref="Text"/>；未注入对话框服务时不可执行。</summary>
    public ICommand BrowseCommand { get; }

    private void Browse()
    {
        if (_dialogs is null) return;
        var path = _dialogs.OpenFile(DisplayName, _descriptor.FileFilter ?? DefaultFileFilter, Text);
        if (path is not null)
            Text = path;
    }

    /// <summary>
    /// 经参数源写入；失败时保持原值，并以 warning 级别写入日志面板（文案与旧实现逐字一致）。
    /// </summary>
    private void TrySet(string? value)
    {
        var result = _source.SetValue(Name, value);
        if (!result.IsSuccess)
            _log?.Invoke("warning",
                $"参数「{_source.OwnerName}.{Name}」输入值「{value}」无法设置为 {_descriptor.ValueTypeName}，已保留原值：{result.Error}");
    }

    /// <summary>成功或失败都刷新所有值绑定，使界面回显真实值。</summary>
    private void NotifyValueChanged()
    {
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(SerializedValue));
        OnPropertyChanged(nameof(BoolValue));
        OnPropertyChanged(nameof(SelectedOption));
        OnPropertyChanged(nameof(NumericValue));
    }

    /// <summary>步长按 "R" 往返格式表示时的小数位数（上限 15）。</summary>
    private static int Decimals(double step)
    {
        var text = step.ToString("R", CultureInfo.InvariantCulture);
        if (text.Contains('E', StringComparison.OrdinalIgnoreCase))
        {
            // "R" 只在 |step| ≥ 1E15 时对大数用科学计数法，此类步长是整数、没有小数部分；
            // 先判断范围再转 decimal，避免超出 decimal 范围（约 7.9E28）抛 OverflowException。
            if (Math.Abs(step) >= 1)
                return 0;
            // 小数的科学计数法（如 1E-05）：借助 decimal 展开为定点形式再计数。
            text = ((decimal)step).ToString(CultureInfo.InvariantCulture);
        }
        var dot = text.IndexOf('.');
        return dot < 0 ? 0 : Math.Min(text.Length - dot - 1, MaxRoundDecimals);
    }

    private static string? BuildToolTip(ParameterDescriptor d)
    {
        static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        var range = "";
        if (d.Minimum is not null || d.Maximum is not null)
            range = $"范围 [{F(d.Minimum ?? double.NegativeInfinity)}, {F(d.Maximum ?? double.PositiveInfinity)}]";
        if (d.Step is { } step)
            range = range.Length == 0 ? $"步长 {F(step)}" : $"{range}，步长 {F(step)}";

        var parts = new[] { d.Description, range }.Where(p => !string.IsNullOrEmpty(p)).ToArray();
        return parts.Length == 0 ? null : string.Join(Environment.NewLine, parts);
    }
}
