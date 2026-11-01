#pragma once

#include <string>

#include <sz3d/sdk.hpp>

/// 读取 XYZ 文本点云：每行前三列为 x y z（空格、逗号或制表符分隔）。
class XyzFileReader final : public sz3d::Operator<XyzFileReader> {
public:
  static void define(sz3d::Spec<XyzFileReader>& s) {
    s.type("XyzFileReader").display("读取 XYZ 点云 (C++)").category("C++ 算子")
     .description("从文本文件读取 x y z 点云").version("1.0.0");
    s.output_point_cloud("PointCloud");
    s.param_file_path("FilePath", &XyzFileReader::file_path_).display("文件路径")
     .default_value("").file_filter("点云文本 (*.xyz;*.txt;*.csv)|*.xyz;*.txt;*.csv|所有文件 (*.*)|*.*")
     .group("基本");
    s.param_int("SkipHeaderLines", &XyzFileReader::skip_header_lines_).display("跳过表头行数")
     .default_value(0).range(0, 1000).step(1).group("高级");
    s.param_string("CommentPrefix", &XyzFileReader::comment_prefix_).display("注释前缀")
     .default_value("#").group("高级").description("以此前缀开头的行被跳过");
    s.param_double("Scale", &XyzFileReader::scale_).display("缩放")
     .default_value(1.0).range(1e-6, 1e6).group("高级").description("坐标乘以该系数");
  }

  void execute(sz3d::ExecContext& ctx) override;

private:
  std::string file_path_;
  int64_t skip_header_lines_ = 0;
  std::string comment_prefix_;
  double scale_ = 1;
};
