#pragma once

#include <charconv>
#include <cstdint>
#include <string>
#include <string_view>
#include <vector>

namespace sz3d::detail {

/// JSON 字符串转义：" 与 \ 加反斜杠，控制字符（< 0x20）转为 \u00XX，其余字节（含 UTF-8 多字节序列）原样输出。
[[nodiscard]] inline std::string json_escape(std::string_view text) {
  static constexpr char hex[] = "0123456789abcdef";
  std::string out;
  out.reserve(text.size() + 8);
  for (const char ch : text) {
    const auto c = static_cast<unsigned char>(ch);
    if (c == '"') { out += "\\\""; }
    else if (c == '\\') { out += "\\\\"; }
    else if (c < 0x20) {
      out += "\\u00";
      out.push_back(hex[c >> 4]);
      out.push_back(hex[c & 0x0F]);
    } else {
      out.push_back(ch);
    }
  }
  return out;
}

/// 最短往返格式的 double 文本（与区域设置无关）。
[[nodiscard]] inline std::string format_double(double value) {
  char buf[64];
  const auto r = std::to_chars(buf, buf + sizeof(buf), value);
  return std::string(buf, r.ptr);
}

/// 十进制 int64 文本。
[[nodiscard]] inline std::string format_int64(int64_t value) {
  char buf[32];
  const auto r = std::to_chars(buf, buf + sizeof(buf), value);
  return std::string(buf, r.ptr);
}

/// 最小 JSON 写出器：自动处理逗号，调用方保证结构合法（对象内先 key 后值）。
class JsonWriter {
public:
  JsonWriter& begin_object() { value_prefix(); out_.push_back('{'); first_.push_back(true); return *this; }
  JsonWriter& end_object() { first_.pop_back(); out_.push_back('}'); return *this; }
  JsonWriter& begin_array() { value_prefix(); out_.push_back('['); first_.push_back(true); return *this; }
  JsonWriter& end_array() { first_.pop_back(); out_.push_back(']'); return *this; }

  JsonWriter& key(std::string_view name) {
    separator();
    out_.push_back('"');
    out_ += json_escape(name);
    out_ += "\":";
    after_key_ = true;
    return *this;
  }

  JsonWriter& string(std::string_view value) {
    value_prefix();
    out_.push_back('"');
    out_ += json_escape(value);
    out_.push_back('"');
    return *this;
  }

  /// 调用方保证 value 为有限值。
  JsonWriter& number(double value) { value_prefix(); out_ += format_double(value); return *this; }
  JsonWriter& integer(int64_t value) { value_prefix(); out_ += format_int64(value); return *this; }
  /// 写入已格式化好的 JSON 数字文本（调用方保证合法）。
  JsonWriter& raw_number(std::string_view text) { value_prefix(); out_ += text; return *this; }
  JsonWriter& boolean(bool value) { value_prefix(); out_ += value ? "true" : "false"; return *this; }

  [[nodiscard]] const std::string& str() const noexcept { return out_; }

private:
  void separator() {
    if (!first_.empty()) {
      if (!first_.back()) out_.push_back(',');
      first_.back() = false;
    }
  }

  void value_prefix() {
    if (after_key_) { after_key_ = false; return; }
    separator();
  }

  std::string out_;
  std::vector<bool> first_;
  bool after_key_ = false;
};

}  // namespace sz3d::detail
