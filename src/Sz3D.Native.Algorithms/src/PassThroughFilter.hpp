#pragma once

#include <sz3d/sdk.hpp>

/// 直通滤波：保留指定轴坐标在 [Min, Max] 内的点（Negative 时取反）。
class PassThroughFilter final : public sz3d::Operator<PassThroughFilter> {
public:
  static void define(sz3d::Spec<PassThroughFilter>& s) {
    s.type("PassThroughFilter").display("直通滤波 (C++)").category("C++ 算子")
     .description("保留指定轴坐标落在 [Min, Max] 内的点").version("1.0.0");
    s.input_point_cloud("PointCloud");
    s.output_point_cloud("PointCloud");
    s.param_enum("Axis", &PassThroughFilter::axis_, {"X", "Y", "Z"})
     .display("轴").default_value("Z").group("基本").description("参与比较的坐标轴");
    s.param_double("Min", &PassThroughFilter::min_).display("最小值")
     .default_value(-1000.0).range(-1e6, 1e6).unit("mm").group("基本");
    s.param_double("Max", &PassThroughFilter::max_).display("最大值")
     .default_value(1000.0).range(-1e6, 1e6).unit("mm").group("基本");
    s.param_bool("Negative", &PassThroughFilter::negative_).display("取反")
     .default_value(false).group("高级").description("为真时保留范围以外的点");
  }

  void execute(sz3d::ExecContext& ctx) override;

private:
  int axis_ = 2;
  double min_ = 0;
  double max_ = 0;
  bool negative_ = false;
};
