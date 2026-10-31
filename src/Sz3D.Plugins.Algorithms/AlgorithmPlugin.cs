using Sz3D.Plugins.Algorithms.Image3D;
using Sz3D.Plugins.Algorithms.Calibration;
using Sz3D.Plugins.Algorithms.Communication;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Plugins.Algorithms;

public sealed class AlgorithmPlugin : INodePlugin
{
    public string PluginId   => "sz3d.plugin.algorithms";
    public string PluginName => "图像处理 & 标定 & 通讯节点库";
    public string Version    => "1.0.0";

    public IReadOnlyList<NodeTypeDescriptor> NodeTypes =>
    [
        new("sz3d.plugin.algorithms:GaussianBlur","图像处理 2D","高斯滤波",
            "2D 高斯滤波","1.0.0",false,() => new Image2D.GaussianBlurNode()),
        new("sz3d.plugin.algorithms:CannyEdge","图像处理 2D","Canny 边缘检测",
            "Canny 算子边缘检测","1.0.0",false,() => new Image2D.CannyEdgeNode()),
        new("sz3d.plugin.algorithms:Grayscale","图像处理 2D","灰度转换",
            "彩色图像转单通道灰度","1.0.0",false,() => new Image2D.GrayscaleNode()),
        new("sz3d.plugin.algorithms:Threshold","图像处理 2D","二值化",
            "按阈值二值化","1.0.0",false,() => new Image2D.ThresholdNode()),
        new("sz3d.plugin.algorithms:MeanBlur","图像处理 2D","均值滤波",
            "方框核均值滤波","1.0.0",false,() => new Image2D.MeanBlurNode()),
        new("sz3d.plugin.algorithms:MedianBlur","图像处理 2D","中值滤波",
            "中值滤波去椒盐噪声","1.0.0",false,() => new Image2D.MedianBlurNode()),
        new("sz3d.plugin.algorithms:Sharpen","图像处理 2D","图像锐化",
            "锐化核增强边缘","1.0.0",false,() => new Image2D.SharpenNode()),
        new("sz3d.plugin.algorithms:HistogramEqualize","图像处理 2D","直方图均衡化",
            "直方图均衡化增强对比度","1.0.0",false,() => new Image2D.HistogramEqualizeNode()),
        new("sz3d.plugin.algorithms:Dilate","图像处理 2D","形态学膨胀",
            "形态学膨胀","1.0.0",false,() => new Image2D.DilateNode()),
        new("sz3d.plugin.algorithms:Erode","图像处理 2D","形态学腐蚀",
            "形态学腐蚀","1.0.0",false,() => new Image2D.ErodeNode()),
        new("sz3d.plugin.algorithms:AffineTransform","图像处理 2D","仿射变换",
            "缩放与旋转","1.0.0",false,() => new Image2D.AffineTransformNode()),
        new("sz3d.plugin.algorithms:FindContours","图像处理 2D","轮廓检测",
            "查找并绘制轮廓","1.0.0",false,() => new Image2D.FindContoursNode()),
        new("sz3d.plugin.algorithms:IcpRegistration","ICP 点云配准","ICP 配准",
            "点云模板匹配与精配准","1.0.0",false,() => new Image3D.IcpRegistrationNode()),
        new("sz3d.plugin.algorithms:EyeInHand","标定","Eye-In-Hand 手眼标定",
            "相机固定于机器人末端的手眼标定","1.0.0",false,() => new Calibration.EyeInHandCalibrationNode()),
        new("sz3d.plugin.algorithms:TcpClient","通讯","TCP 客户端",
            "TCP/IP 客户端通讯节点","1.0.0",false,() => new Communication.TcpClientNode()),
    ];
}

