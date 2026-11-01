#pragma once

#include <charconv>
#include <cmath>
#include <cstdint>
#include <string_view>
#include <system_error>

namespace sz3d::detail {

[[nodiscard]] constexpr bool is_space_ascii(char c) noexcept {
  return c == ' ' || c == '\t' || c == '\r' || c == '\n' || c == '\f' || c == '\v';
}

/// 去掉前后 ASCII 空白。
[[nodiscard]] constexpr std::string_view trim(std::string_view s) noexcept {
  while (!s.empty() && is_space_ascii(s.front())) s.remove_prefix(1);
  while (!s.empty() && is_space_ascii(s.back())) s.remove_suffix(1);
  return s;
}

[[nodiscard]] constexpr char to_lower_ascii(char c) noexcept {
  return (c >= 'A' && c <= 'Z') ? static_cast<char>(c - 'A' + 'a') : c;
}

/// 不区分 ASCII 大小写的相等比较（非 ASCII 字节按原值比较）。
[[nodiscard]] constexpr bool iequals_ascii(std::string_view a, std::string_view b) noexcept {
  if (a.size() != b.size()) return false;
  for (std::size_t i = 0; i < a.size(); ++i) {
    if (to_lower_ascii(a[i]) != to_lower_ascii(b[i])) return false;
  }
  return true;
}

/// 解析十进制 int64（std::from_chars，与区域设置无关）。允许前后空白，要求其余部分完全被消费。
[[nodiscard]] inline bool parse_int64(std::string_view text, int64_t& out) noexcept {
  const auto s = trim(text);
  if (s.empty()) return false;
  int64_t value = 0;
  const auto r = std::from_chars(s.data(), s.data() + s.size(), value);
  if (r.ec != std::errc{} || r.ptr != s.data() + s.size()) return false;
  out = value;
  return true;
}

/// 解析 double（std::from_chars，与区域设置无关，接受科学计数法）。拒绝 NaN / Inf / 溢出 / 尾随垃圾，允许前后空白。
[[nodiscard]] inline bool parse_double(std::string_view text, double& out) noexcept {
  const auto s = trim(text);
  if (s.empty()) return false;
  double value = 0;
  const auto r = std::from_chars(s.data(), s.data() + s.size(), value, std::chars_format::general);
  if (r.ec != std::errc{} || r.ptr != s.data() + s.size() || !std::isfinite(value)) return false;
  out = value;
  return true;
}

/// 解析 bool：不区分大小写的 true / false，以及 1 / 0。允许前后空白。
[[nodiscard]] inline bool parse_bool(std::string_view text, bool& out) noexcept {
  const auto s = trim(text);
  if (iequals_ascii(s, "true") || s == "1") { out = true; return true; }
  if (iequals_ascii(s, "false") || s == "0") { out = false; return true; }
  return false;
}

}  // namespace sz3d::detail
