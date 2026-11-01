#include "PassThroughFilter.hpp"

#include <cmath>

void PassThroughFilter::execute(sz3d::ExecContext& ctx) {
  // 参数间约束描述符表达不了，由执行时检查。
  if (min_ > max_) throw sz3d::Error(SZ3D_E_INVALID_PARAM_VALUE, "Min 不能大于 Max");

  const auto& in = ctx.point_cloud("PointCloud");
  auto& out = ctx.output_point_cloud("PointCloud");
  const auto n = in.size();
  const auto xs = in.x(), ys = in.y(), zs = in.z();
  const auto axis = axis_ == 0 ? xs : (axis_ == 1 ? ys : zs);
  const bool with_color = in.has_color();
  const bool with_normals = in.has_normals();

  for (std::size_t i = 0; i < n; ++i) {
    if (i % 65536 == 0) ctx.throw_if_cancelled();
    if (!std::isfinite(xs[i]) || !std::isfinite(ys[i]) || !std::isfinite(zs[i])) continue;  // 非有限点总是剔除
    const double v = axis[i];
    const bool inside = v >= min_ && v <= max_;
    if (inside == negative_) continue;
    out.push_back(xs[i], ys[i], zs[i]);
    if (with_color) out.push_back_color(in.r()[i], in.g()[i], in.b()[i]);
    if (with_normals) out.push_back_normal(in.nx()[i], in.ny()[i], in.nz()[i]);
  }
}

SZ3D_REGISTER_OPERATOR(PassThroughFilter)
