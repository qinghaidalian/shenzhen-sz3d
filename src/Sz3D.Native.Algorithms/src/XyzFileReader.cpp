#include "XyzFileReader.hpp"

#include <array>
#include <filesystem>
#include <fstream>
#include <string_view>
#include <system_error>

#include <sz3d/detail/parse.hpp>

namespace {

bool is_separator(char c) noexcept { return c == ' ' || c == ',' || c == '\t'; }

/// 取前三列并解析；任一列缺失或解析失败返回 false。
bool parse_xyz(std::string_view line, std::array<double, 3>& xyz) noexcept {
  std::size_t column = 0;
  std::size_t pos = 0;
  while (column < 3) {
    while (pos < line.size() && is_separator(line[pos])) ++pos;
    if (pos >= line.size()) return false;
    const auto start = pos;
    while (pos < line.size() && !is_separator(line[pos])) ++pos;
    if (!sz3d::detail::parse_double(line.substr(start, pos - start), xyz[column])) return false;
    ++column;
  }
  return true;
}

}  // namespace

void XyzFileReader::execute(sz3d::ExecContext& ctx) {
  const auto path = sz3d::utf8_path(file_path_);
  std::error_code ec;
  if (file_path_.empty() || !std::filesystem::is_regular_file(path, ec)) {
    throw sz3d::Error(SZ3D_E_EXECUTION_FAILED, "点云文件不存在：" + file_path_);
  }
  std::ifstream file(path, std::ios::binary);
  if (!file) throw sz3d::Error(SZ3D_E_EXECUTION_FAILED, "无法打开点云文件：" + file_path_);

  auto& out = ctx.output_point_cloud("PointCloud");
  std::string line;
  int64_t line_no = 0;
  std::array<double, 3> xyz{};
  while (std::getline(file, line)) {
    if (line_no % 65536 == 0) ctx.throw_if_cancelled();
    ++line_no;
    if (line_no <= skip_header_lines_) continue;
    std::string_view view(line);
    if (line_no == 1 && view.starts_with("\xEF\xBB\xBF")) view.remove_prefix(3);  // UTF-8 BOM
    view = sz3d::detail::trim(view);
    if (view.empty()) continue;
    if (!comment_prefix_.empty() && view.starts_with(comment_prefix_)) continue;
    if (!parse_xyz(view, xyz)) continue;
    out.push_back(static_cast<float>(xyz[0] * scale_), static_cast<float>(xyz[1] * scale_), static_cast<float>(xyz[2] * scale_));
  }
}

SZ3D_REGISTER_OPERATOR(XyzFileReader)
