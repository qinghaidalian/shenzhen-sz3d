#pragma once

#include <cstddef>
#include <cstdint>
#include <span>
#include <vector>

#include "abi.h"

namespace sz3d {

/// 图像像素格式，数值与 sz3d_image_format 一致。
enum class ImageFormat : int32_t {
  Gray8 = SZ3D_IMAGE_GRAY8,
  Bgr8 = SZ3D_IMAGE_BGR8,
  Bgra8 = SZ3D_IMAGE_BGRA8,
};

/// 返回格式的通道数；未知格式返回 0。
[[nodiscard]] constexpr int32_t channels_of(ImageFormat format) noexcept {
  switch (format) {
    case ImageFormat::Gray8: return 1;
    case ImageFormat::Bgr8: return 3;
    case ImageFormat::Bgra8: return 4;
  }
  return 0;
}

/// 输入点云的只读视图（指针由宿主持有，仅在本次执行期间有效）。
class PointCloudView {
public:
  PointCloudView() noexcept = default;
  explicit PointCloudView(const sz3d_point_cloud& cloud) noexcept : c_(cloud) {}

  [[nodiscard]] std::size_t size() const noexcept { return c_.count > 0 ? static_cast<std::size_t>(c_.count) : 0; }
  [[nodiscard]] std::span<const float> x() const noexcept { return {c_.x, size()}; }
  [[nodiscard]] std::span<const float> y() const noexcept { return {c_.y, size()}; }
  [[nodiscard]] std::span<const float> z() const noexcept { return {c_.z, size()}; }
  /// 宿主保证 r/g/b 同时为空或同时非空，因此只检查 r。
  [[nodiscard]] bool has_color() const noexcept { return c_.r != nullptr; }
  [[nodiscard]] std::span<const uint8_t> r() const noexcept { return has_color() ? std::span<const uint8_t>{c_.r, size()} : std::span<const uint8_t>{}; }
  [[nodiscard]] std::span<const uint8_t> g() const noexcept { return has_color() ? std::span<const uint8_t>{c_.g, size()} : std::span<const uint8_t>{}; }
  [[nodiscard]] std::span<const uint8_t> b() const noexcept { return has_color() ? std::span<const uint8_t>{c_.b, size()} : std::span<const uint8_t>{}; }
  /// 宿主保证 nx/ny/nz 同时为空或同时非空，因此只检查 nx。
  [[nodiscard]] bool has_normals() const noexcept { return c_.nx != nullptr; }
  [[nodiscard]] std::span<const float> nx() const noexcept { return has_normals() ? std::span<const float>{c_.nx, size()} : std::span<const float>{}; }
  [[nodiscard]] std::span<const float> ny() const noexcept { return has_normals() ? std::span<const float>{c_.ny, size()} : std::span<const float>{}; }
  [[nodiscard]] std::span<const float> nz() const noexcept { return has_normals() ? std::span<const float>{c_.nz, size()} : std::span<const float>{}; }

private:
  sz3d_point_cloud c_{};
};

/// 输出点云缓冲（SOA）。颜色与法向数组要么为空，要么与 x 等长。
struct PointCloudBuffer {
  std::vector<float> x, y, z;
  std::vector<uint8_t> r, g, b;
  std::vector<float> nx, ny, nz;

  [[nodiscard]] std::size_t size() const noexcept { return x.size(); }

  void reserve(std::size_t n, bool with_color = false, bool with_normals = false) {
    x.reserve(n); y.reserve(n); z.reserve(n);
    if (with_color) { r.reserve(n); g.reserve(n); b.reserve(n); }
    if (with_normals) { nx.reserve(n); ny.reserve(n); nz.reserve(n); }
  }

  void push_back(float px, float py, float pz) { x.push_back(px); y.push_back(py); z.push_back(pz); }
  void push_back_color(uint8_t pr, uint8_t pg, uint8_t pb) { r.push_back(pr); g.push_back(pg); b.push_back(pb); }
  void push_back_normal(float px, float py, float pz) { nx.push_back(px); ny.push_back(py); nz.push_back(pz); }

  /// 清空数据但保留容量，便于跨次执行复用。
  void clear() noexcept {
    x.clear(); y.clear(); z.clear();
    r.clear(); g.clear(); b.clear();
    nx.clear(); ny.clear(); nz.clear();
  }
};

/// 输入图像的只读视图。
struct ImageView {
  int32_t width = 0;
  int32_t height = 0;
  int32_t stride = 0;
  ImageFormat format = ImageFormat::Gray8;
  const uint8_t* data = nullptr;

  [[nodiscard]] int32_t channels() const noexcept { return channels_of(format); }
  [[nodiscard]] const uint8_t* row(int32_t y) const noexcept {
    return data + static_cast<std::ptrdiff_t>(y) * stride;
  }
};

/// 输出图像缓冲，紧凑步长（stride = width × channels）。
struct ImageBuffer {
  int32_t width = 0;
  int32_t height = 0;
  ImageFormat format = ImageFormat::Gray8;
  std::vector<uint8_t> data;

  void resize(int32_t w, int32_t h, ImageFormat f) {
    width = w; height = h; format = f;
    const auto bytes = (w > 0 && h > 0) ? static_cast<std::size_t>(w) * static_cast<std::size_t>(h) * static_cast<std::size_t>(channels_of(f)) : 0;
    data.resize(bytes);
  }

  [[nodiscard]] int32_t channels() const noexcept { return channels_of(format); }
  [[nodiscard]] int32_t stride() const noexcept { return width * channels(); }
  [[nodiscard]] uint8_t* row(int32_t y) noexcept { return data.data() + static_cast<std::ptrdiff_t>(y) * stride(); }
  [[nodiscard]] const uint8_t* row(int32_t y) const noexcept { return data.data() + static_cast<std::ptrdiff_t>(y) * stride(); }
};

}  // namespace sz3d
