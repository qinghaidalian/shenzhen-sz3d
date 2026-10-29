using System.Globalization;
using System.Reflection;
using Sz3D.Core.Infrastructure;

namespace Sz3D.Presentation.WPF.ViewModels;

/// <summary>属性面板中的一个可编辑参数（节点上带 [NodeParameter] 的属性）。</summary>
public sealed class ParameterViewModel : ViewModelBase
{
    private readonly NodeBase _target;
    private readonly PropertyInfo _prop;
    private readonly Action<string, string>? _log;

    /// <summary>创建一个绑定到节点属性的参数视图模型。</summary>
    /// <param name="target">参数所属的节点实例。</param>
    /// <param name="prop">带 [NodeParameter] 的属性。</param>
    /// <param name="log">日志回调 <c>(level, message)</c>，用于记录非法输入；可为 <c>null</c>。</param>
    public ParameterViewModel(NodeBase target, PropertyInfo prop, Action<string, string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(prop);
        _target = target;
        _prop   = prop;
        _log    = log;
    }

    public string Name => _prop.Name;
    public bool IsBool => _prop.PropertyType == typeof(bool);

    /// <summary>
    /// 以字符串形式读写当前参数值，供项目文件（.sz3d）持久化统一走文本通道。
    /// bool/数值/字符串/枚举皆可，设值失败（非法输入）时静默忽略并保持原值。
    /// </summary>
    public string SerializedValue
    {
        get => _prop.GetValue(_target)?.ToString() ?? "";
        set
        {
            TrySetFromString(value);
            // 通知界面刷新（Text / BoolValue 共享底层属性）
            OnPropertyChanged(nameof(Text));
            OnPropertyChanged(nameof(BoolValue));
        }
    }

    /// <summary>文本型参数（int/double/float/string/枚举 等）。</summary>
    public string Text
    {
        get => _prop.GetValue(_target)?.ToString() ?? "";
        set
        {
            TrySetFromString(value);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// 把字符串按目标属性类型转换后写回。枚举走 <see cref="Enum.Parse(Type, string, bool)"/>
    /// （大小写不敏感，兼容枚举名与底层数值），其余走 <see cref="Convert.ChangeType(object, Type, IFormatProvider)"/>。
    /// 转换失败（非法输入）时保持原值，并以 warning 级别写入日志面板。
    /// </summary>
    private void TrySetFromString(string value)
    {
        var type = _prop.PropertyType;
        try
        {
            object converted = type.IsEnum
                ? Enum.Parse(type, value, ignoreCase: true)
                : Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
            _prop.SetValue(_target, converted);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException
                                       or OverflowException or ArgumentException
                                       or TargetInvocationException)
        {
            // 非法输入属于用户操作，不是崩溃：记 warning 后保留原值（界面随 OnPropertyChanged 回显原值）。
            // TargetInvocationException 来自节点属性 setter 自身的校验，取内部异常信息。
            var reason = (ex as TargetInvocationException)?.InnerException?.Message ?? ex.Message;
            _log?.Invoke("warning",
                $"参数「{_target.GetType().Name}.{Name}」输入值「{value}」无法设置为 {type.Name}，已保留原值：{reason}");
        }
    }

    /// <summary>
    /// 布尔型参数。属性面板对所有参数都绑定了 CheckBox（仅靠 IsBool 控制可见性，
    /// 折叠的控件绑定依然会求值），因此非 bool 参数读取时返回 false、写入时忽略，不做强转。
    /// </summary>
    public bool BoolValue
    {
        get => IsBool && _prop.GetValue(_target) is true;
        set
        {
            if (!IsBool) return;
            _prop.SetValue(_target, value);
            OnPropertyChanged();
        }
    }
}
