#pragma once

#include <filesystem>
#include <string>
#include <string_view>

namespace sz3d {

/// 把 UTF-8 字符串转换为 std::filesystem::path（经 char8_t 构造），保证中文路径在 Windows 上可以打开。
[[nodiscard]] inline std::filesystem::path utf8_path(std::string_view utf8) {
  std::u8string u8;
  u8.reserve(utf8.size());
  for (const char c : utf8) u8.push_back(static_cast<char8_t>(c));
  return std::filesystem::path(u8);
}

}  // namespace sz3d
