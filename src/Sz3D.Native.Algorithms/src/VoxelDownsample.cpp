#include "VoxelDownsample.hpp"

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <limits>
#include <unordered_map>
#include <vector>

namespace {

constexpr double MaxVoxelsPerAxis = 2097152.0;  // 2^21：每轴 21 位，三轴打包成 63 位键
constexpr std::size_t CancelCheckInterval = 65536;

struct Accumulator {
  double x = 0, y = 0, z = 0;
  double r = 0, g = 0, b = 0;
  double nx = 0, ny = 0, nz = 0;
  uint32_t count = 0;
  std::size_t first = 0;  // 首个点的输入索引（First 方法）
};

bool is_finite_point(float x, float y, float z) noexcept {
  return std::isfinite(x) && std::isfinite(y) && std::isfinite(z);
}

uint8_t to_byte(double v) noexcept {
  const auto rounded = std::lround(v);
  return static_cast<uint8_t>(rounded < 0 ? 0 : (rounded > 255 ? 255 : rounded));
}

}  // namespace

// 算法（设计 D8）：
// 1. 跳过非有限点（NaN/Inf），求有限点包围盒的最小值 min。
// 2. 体素坐标 i = floor((p - min) / leaf)；任一轴的体素坐标达到 2^21 时报错（键位宽不够）。
// 3. 三轴体素坐标各取 21 位打包成 63 位键 key = ix | iy << 21 | iz << 42。
// 4. unordered_map<key, slot> 按首次出现顺序分配输出槽位，输出顺序确定。
// 5. Centroid：用 double 累加 xyz、颜色、法向后求平均，法向重新归一化（长度为 0 时置 0）；First：取体素内第一个点。
// 6. 输入有颜色且 KeepColor 时输出颜色；输入有法向时总是输出法向。
// 7. 每处理 65536 个点检查一次取消。
void VoxelDownsample::execute(sz3d::ExecContext& ctx) {
  const auto& in = ctx.point_cloud("PointCloud");
  auto& out = ctx.output_point_cloud("PointCloud");
  const auto n = in.size();
  const auto xs = in.x(), ys = in.y(), zs = in.z();
  const auto rs = in.r(), gs = in.g(), bs = in.b();
  const auto nxs = in.nx(), nys = in.ny(), nzs = in.nz();
  const bool with_color = in.has_color() && keep_color_;
  const bool with_normals = in.has_normals();
  const bool centroid = method_ == 0;

  double min_x = std::numeric_limits<double>::infinity();
  double min_y = min_x, min_z = min_x;
  std::size_t finite_count = 0;
  for (std::size_t i = 0; i < n; ++i) {
    if (i % CancelCheckInterval == 0) ctx.throw_if_cancelled();
    if (!is_finite_point(xs[i], ys[i], zs[i])) continue;
    min_x = std::min(min_x, static_cast<double>(xs[i]));
    min_y = std::min(min_y, static_cast<double>(ys[i]));
    min_z = std::min(min_z, static_cast<double>(zs[i]));
    ++finite_count;
  }
  if (finite_count == 0) return;  // 输出空点云

  const double leaf = leaf_size_;
  std::unordered_map<uint64_t, uint32_t> slots;
  slots.reserve(finite_count);
  std::vector<Accumulator> acc;

  for (std::size_t i = 0; i < n; ++i) {
    if (i % CancelCheckInterval == 0) ctx.throw_if_cancelled();
    if (!is_finite_point(xs[i], ys[i], zs[i])) continue;
    const double fx = std::floor((xs[i] - min_x) / leaf);
    const double fy = std::floor((ys[i] - min_y) / leaf);
    const double fz = std::floor((zs[i] - min_z) / leaf);
    if (fx >= MaxVoxelsPerAxis || fy >= MaxVoxelsPerAxis || fz >= MaxVoxelsPerAxis) {
      throw sz3d::Error(SZ3D_E_INVALID_PARAM_VALUE, "体素尺寸过小，体素数超出范围");
    }
    const uint64_t key = static_cast<uint64_t>(fx) | (static_cast<uint64_t>(fy) << 21) | (static_cast<uint64_t>(fz) << 42);
    const auto [it, inserted] = slots.try_emplace(key, static_cast<uint32_t>(acc.size()));
    if (inserted) {
      acc.emplace_back();
      acc.back().first = i;
    }
    auto& a = acc[it->second];
    ++a.count;
    if (!centroid) continue;
    a.x += xs[i]; a.y += ys[i]; a.z += zs[i];
    if (with_color) { a.r += rs[i]; a.g += gs[i]; a.b += bs[i]; }
    if (with_normals) { a.nx += nxs[i]; a.ny += nys[i]; a.nz += nzs[i]; }
  }

  out.reserve(acc.size(), with_color, with_normals);
  for (const auto& a : acc) {
    if (!centroid) {
      const auto i = a.first;
      out.push_back(xs[i], ys[i], zs[i]);
      if (with_color) out.push_back_color(rs[i], gs[i], bs[i]);
      if (with_normals) out.push_back_normal(nxs[i], nys[i], nzs[i]);
      continue;
    }
    const double c = a.count;
    out.push_back(static_cast<float>(a.x / c), static_cast<float>(a.y / c), static_cast<float>(a.z / c));
    if (with_color) out.push_back_color(to_byte(a.r / c), to_byte(a.g / c), to_byte(a.b / c));
    if (with_normals) {
      const double len = std::sqrt(a.nx * a.nx + a.ny * a.ny + a.nz * a.nz);
      if (len > 0 && std::isfinite(len)) {
        out.push_back_normal(static_cast<float>(a.nx / len), static_cast<float>(a.ny / len), static_cast<float>(a.nz / len));
      } else {
        out.push_back_normal(0.0f, 0.0f, 0.0f);
      }
    }
  }
}

SZ3D_REGISTER_OPERATOR(VoxelDownsample)
