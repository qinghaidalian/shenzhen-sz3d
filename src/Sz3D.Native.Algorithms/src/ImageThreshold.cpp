#include "ImageThreshold.hpp"

#include <cstdint>

void ImageThreshold::execute(sz3d::ExecContext& ctx) {
  const auto& in = ctx.image("Image");
  auto& out = ctx.output_image("Image");
  out.resize(in.width, in.height, sz3d::ImageFormat::Gray8);

  const auto channels = in.channels();
  const auto high = static_cast<uint8_t>(max_value_);
  const uint8_t above = invert_ ? 0 : high;  // 与 OpenCV THRESH_BINARY 一致：严格大于
  const uint8_t below = invert_ ? high : 0;
  const auto t = static_cast<int32_t>(threshold_);

  for (int32_t y = 0; y < in.height; ++y) {
    if ((y & 63) == 0) ctx.throw_if_cancelled();
    const uint8_t* src = in.row(y);
    uint8_t* dst = out.row(y);
    for (int32_t x = 0; x < in.width; ++x) {
      int32_t gray;
      if (channels == 1) {
        gray = src[x];
      } else {
        const uint8_t* p = src + static_cast<std::ptrdiff_t>(x) * channels;
        gray = (29 * p[0] + 150 * p[1] + 77 * p[2] + 128) >> 8;  // BT.601 近似，p = B, G, R
      }
      dst[x] = gray > t ? above : below;
    }
  }
}

SZ3D_REGISTER_OPERATOR(ImageThreshold)
