using Sz3D.Plugins.Algorithms.Image2D;

namespace Sz3D.Plugins.Algorithms.Tests;

/// <summary>AlgorithmPlugin 节点类型注册表测试。</summary>
public sealed class AlgorithmPluginTests
{
    [Fact]
    public void NodeTypes_TypeIdsAreUnique()
    {
        var ids = new AlgorithmPlugin().NodeTypes.Select(d => d.TypeId).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Theory]
    [InlineData("GaussianBlur", typeof(GaussianBlurNode))]
    [InlineData("CannyEdge", typeof(CannyEdgeNode))]
    [InlineData("Grayscale", typeof(GrayscaleNode))]
    [InlineData("Threshold", typeof(ThresholdNode))]
    [InlineData("MeanBlur", typeof(MeanBlurNode))]
    [InlineData("MedianBlur", typeof(MedianBlurNode))]
    [InlineData("Sharpen", typeof(SharpenNode))]
    [InlineData("HistogramEqualize", typeof(HistogramEqualizeNode))]
    [InlineData("Dilate", typeof(DilateNode))]
    [InlineData("Erode", typeof(ErodeNode))]
    [InlineData("AffineTransform", typeof(AffineTransformNode))]
    [InlineData("FindContours", typeof(FindContoursNode))]
    public void NodeTypes_Image2DEntryIsRegistered(string name, Type nodeType)
    {
        var descriptor = Assert.Single(
            new AlgorithmPlugin().NodeTypes,
            d => d.TypeId == $"sz3d.plugin.algorithms:{name}");

        Assert.Equal("图像处理 2D", descriptor.Category);
        Assert.IsType(nodeType, descriptor.Factory());
    }

    [Fact]
    public void NodeTypes_ContainsTwelveImage2DEntries()
    {
        Assert.Equal(12, new AlgorithmPlugin().NodeTypes.Count(d => d.Category == "图像处理 2D"));
    }
}
