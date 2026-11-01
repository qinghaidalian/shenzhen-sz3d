#pragma once

#include <sz3d/sdk.hpp>

/// 图像二值化：灰度 > Threshold 时取 MaxValue，否则为 0（Invert 时互换），输出 GRAY8。
class ImageThreshold final : public sz3d::Operator<ImageThreshold> {
public:
  static void define(sz3d::Spec<ImageThreshold>& s) {
    s.type("ImageThreshold").display("图像二值化 (C++)").category("C++ 算子")
     .description("按阈值把图像二值化为 8 位灰度图").version("1.0.0");
    s.input_image("Image");
    s.output_image("Image");
    s.param_int("Threshold", &ImageThreshold::threshold_).display("阈值")
     .default_value(128).range(0, 255).step(1).group("基本");
    s.param_int("MaxValue", &ImageThreshold::max_value_).display("最大值")
     .default_value(255).range(0, 255).step(1).group("基本").description("超过阈值的像素取此值");
    s.param_bool("Invert", &ImageThreshold::invert_).display("反转")
     .default_value(false).group("高级");
  }

  void execute(sz3d::ExecContext& ctx) override;

private:
  int64_t threshold_ = 0;
  int64_t max_value_ = 0;
  bool invert_ = false;
};
