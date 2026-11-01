#pragma once

#include <sz3d/sdk.hpp>

/// 体素降采样：按立方体体素合并点云。
class VoxelDownsample final : public sz3d::Operator<VoxelDownsample> {
public:
  static void define(sz3d::Spec<VoxelDownsample>& s) {
    s.type("VoxelDownsample").display("体素降采样 (C++)").category("C++ 算子")
     .description("按立方体体素合并点云，降低点数").version("1.0.0");
    s.input_point_cloud("PointCloud");
    s.output_point_cloud("PointCloud");
    s.param_double("LeafSize", &VoxelDownsample::leaf_size_).display("体素尺寸")
     .default_value(5.0).range(0.001, 10000).step(0.5).unit("mm").group("基本")
     .description("体素立方体边长");
    s.param_enum("Method", &VoxelDownsample::method_, {"Centroid", "First"})
     .display("方法").default_value("Centroid").group("基本").description("体素内代表点的取法");
    s.param_bool("KeepColor", &VoxelDownsample::keep_color_).display("保留颜色")
     .default_value(true).group("高级");
  }

  void execute(sz3d::ExecContext& ctx) override;

private:
  double leaf_size_ = 0;
  int method_ = 0;
  bool keep_color_ = false;  // 初值由 Spec 默认值覆盖
};
