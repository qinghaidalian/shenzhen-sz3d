using System.Globalization;
using System.Reflection;
using Sz3D.Core.Infrastructure;

namespace Sz3D.Presentation.WPF.ViewModels;

/// <summary>属性面板中的一个可编辑参数（节点上带 [NodeParameter] 的属性）。</summary>
public sealed class ParameterViewModel : ViewModelBase
{
    private readonly NodeBase _target;
    private readonly PropertyInfo _prop;

    public ParameterViewModel(NodeBase target, PropertyInfo prop)
    {
        _target = target;
        _prop   = prop;
    }

    public string Name => _prop.Name;
    public bool IsBool => _prop.PropertyType == typeof(bool);

    /// <summary>
    /// 以字符串形式读写当前参数值，供项目文件（.rvsp）持久化统一走文本通道。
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
    /// 转换失败（非法输入）时静默忽略，保持原值。
    /// </summary>
    private void TrySetFromString(string value)
    {
        try
        {
            var type = _prop.PropertyType;
            object converted = type.IsEnum
                ? Enum.Parse(type, value, ignoreCase: true)
                : Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
            _prop.SetValue(_target, converted);
        }
        catch { /* 忽略非法输入，回显原值 */ }
    }

    /// <summary>布尔型参数。</summary>
    public bool BoolValue
    {
        get => (bool)(_prop.GetValue(_target) ?? false);
        set { _prop.SetValue(_target, value); OnPropertyChanged(); }
    }
}
