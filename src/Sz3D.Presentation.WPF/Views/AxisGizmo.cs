using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Camera = HelixToolkit.Wpf.SharpDX.Camera;
using ProjectionCamera = HelixToolkit.Wpf.SharpDX.ProjectionCamera;

namespace Sz3D.Presentation.WPF.Views;

/// <summary>
/// 细线风格的 XYZ 坐标轴指示器（叠加在 3D 视口角落，随相机朝向实时旋转）。
/// 纯 WPF 2D 绘制，不占用 D3D 资源，线宽可通过 <see cref="AxisThickness"/> 调整。
/// </summary>
public sealed class AxisGizmo : FrameworkElement
{
    /// <summary>被跟踪的相机（通常绑定到 Viewport3DX.Camera）。</summary>
    public static readonly DependencyProperty CameraProperty = DependencyProperty.Register(
        nameof(Camera), typeof(Camera), typeof(AxisGizmo),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>坐标轴线宽（像素）。</summary>
    public static readonly DependencyProperty AxisThicknessProperty = DependencyProperty.Register(
        nameof(AxisThickness), typeof(double), typeof(AxisGizmo),
        new FrameworkPropertyMetadata(1.2, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>轴标签字号。</summary>
    public static readonly DependencyProperty LabelFontSizeProperty = DependencyProperty.Register(
        nameof(LabelFontSize), typeof(double), typeof(AxisGizmo),
        new FrameworkPropertyMetadata(15.0, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Typeface LabelTypeface =
        new(new FontFamily("Segoe UI"), FontStyles.Italic, FontWeights.Bold, FontStretches.Normal);

    private static readonly (Vector3D Axis, Brush Brush, string Label)[] Axes =
    [
        (new Vector3D(1, 0, 0), Freeze(new SolidColorBrush(Color.FromRgb(0xE0, 0x20, 0x20))), "X"),
        (new Vector3D(0, 1, 0), Freeze(new SolidColorBrush(Color.FromRgb(0x20, 0xD0, 0x20))), "Y"),
        (new Vector3D(0, 0, 1), Freeze(new SolidColorBrush(Color.FromRgb(0x30, 0x50, 0xF0))), "Z"),
    ];

    private Vector3D _lastLook;
    private Vector3D _lastUp;

    /// <summary>初始化指示器；加载期间按帧检查相机朝向变化。</summary>
    public AxisGizmo()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) => CompositionTarget.Rendering += OnRendering;
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnRendering;
    }

    /// <summary>被跟踪的相机。</summary>
    public Camera? Camera
    {
        get => (Camera?)GetValue(CameraProperty);
        set => SetValue(CameraProperty, value);
    }

    /// <summary>坐标轴线宽（像素）。</summary>
    public double AxisThickness
    {
        get => (double)GetValue(AxisThicknessProperty);
        set => SetValue(AxisThicknessProperty, value);
    }

    /// <summary>轴标签字号。</summary>
    public double LabelFontSize
    {
        get => (double)GetValue(LabelFontSizeProperty);
        set => SetValue(LabelFontSizeProperty, value);
    }

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    // 相机交互不一定触发依赖属性变更，这里按帧比较朝向，仅在变化时重绘。
    private void OnRendering(object? sender, EventArgs e)
    {
        if (Camera is not ProjectionCamera cam)
            return;

        if (cam.LookDirection != _lastLook || cam.UpDirection != _lastUp)
        {
            _lastLook = cam.LookDirection;
            _lastUp = cam.UpDirection;
            InvalidateVisual();
        }
    }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext dc)
    {
        if (Camera is not ProjectionCamera cam)
            return;

        // 相机基：forward = 视线方向，right = forward × up，trueUp = right × forward。
        // 世界轴在屏幕上的投影 = (axis·right, -axis·trueUp)（WPF 的 y 轴向下）。
        var forward = cam.LookDirection;
        if (forward.LengthSquared < 1e-12)
            return;
        forward.Normalize();

        var right = Vector3D.CrossProduct(forward, cam.UpDirection);
        if (right.LengthSquared < 1e-12)
            return;
        right.Normalize();
        var trueUp = Vector3D.CrossProduct(right, forward);

        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0)
            return;

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var length = size * 0.32;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // 按深度从远到近绘制，靠近观察者的轴盖在上面。
        var ordered = Axes
            .Select(a => (a.Axis, a.Brush, a.Label, Depth: Vector3D.DotProduct(a.Axis, forward)))
            .OrderByDescending(a => a.Depth);

        foreach (var (axis, brush, label, _) in ordered)
        {
            var dir = new Vector(Vector3D.DotProduct(axis, right), -Vector3D.DotProduct(axis, trueUp));
            var tip = center + dir * length;

            var pen = new Pen(brush, AxisThickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(pen, center, tip);
            DrawArrowHead(dc, brush, tip, dir, length);

            var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                LabelTypeface, LabelFontSize, Brushes.White, dpi);
            var labelPos = center + dir * (length + LabelFontSize * 0.8);
            dc.DrawText(text, new Point(labelPos.X - text.Width / 2, labelPos.Y - text.Height / 2));
        }
    }

    // 小三角箭头；轴几乎正对视线时投影很短，箭头随之缩小，避免糊成一团。
    private static void DrawArrowHead(DrawingContext dc, Brush brush, Point tip, Vector dir, double length)
    {
        var projected = dir.Length;
        if (projected < 1e-3)
            return;

        var unit = dir / projected;
        var headLength = Math.Min(7.0, length * projected * 0.35);
        var headHalfWidth = headLength * 0.4;
        var normal = new Vector(-unit.Y, unit.X);
        var basePoint = tip - unit * headLength;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(tip, isFilled: true, isClosed: true);
            ctx.LineTo(basePoint + normal * headHalfWidth, isStroked: false, isSmoothJoin: false);
            ctx.LineTo(basePoint - normal * headHalfWidth, isStroked: false, isSmoothJoin: false);
        }
        geometry.Freeze();
        dc.DrawGeometry(brush, null, geometry);
    }
}
