#pragma once

#include <cmath>
#include <cstdint>
#include <string>
#include <string_view>
#include <vector>

#include "detail/json_writer.hpp"
#include "detail/parse.hpp"
#include "status.hpp"

namespace sz3d {

/// 参数种类，对应描述符 JSON 的 kind 字段。
enum class ParamKind { Int, Double, Bool, String, Enum, FilePath };

/// 描述符 JSON 中的 kind 文本。
[[nodiscard]] constexpr const char* kind_name(ParamKind kind) noexcept {
  switch (kind) {
    case ParamKind::Int: return "int";
    case ParamKind::Double: return "double";
    case ParamKind::Bool: return "bool";
    case ParamKind::String: return "string";
    case ParamKind::Enum: return "enum";
    case ParamKind::FilePath: return "filePath";
  }
  return "string";
}

/// 解析后的参数值；按 kind 使用对应字段（enum 同时有 index 与规范化选项文本 s）。
struct ParamValue {
  int64_t i = 0;
  double d = 0;
  bool b = false;
  int index = 0;
  std::string s;
};

/// 参数元数据（非模板部分）。由 Spec<D>::param_* 创建，经 ParamBuilder 链式填写。
struct ParamSpec {
  ParamKind kind = ParamKind::String;
  std::string name;
  std::string display_name;
  std::string description;
  std::string group;
  std::string unit;
  std::string file_filter;
  bool has_default = false;
  std::string default_value;
  bool has_range = false;
  double min = 0;
  double max = 0;
  bool has_step = false;
  double step = 0;
  std::vector<std::string> options;
};

namespace detail {

/// 名称规则 [A-Za-z_][A-Za-z0-9_]{0,63}。
[[nodiscard]] constexpr bool is_valid_identifier(std::string_view name) noexcept {
  if (name.empty() || name.size() > 64) return false;
  for (std::size_t i = 0; i < name.size(); ++i) {
    const char c = name[i];
    const bool alpha = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '_';
    const bool digit = c >= '0' && c <= '9';
    if (!(alpha || (i > 0 && digit))) return false;
  }
  return true;
}

/// 范围数值文本：int 参数的整数边界按整数输出（避免 to_chars 最短格式产生 6e+05），其余按最短往返格式。
[[nodiscard]] inline std::string bound_text(const ParamSpec& p, double value) {
  if (p.kind == ParamKind::Int && std::trunc(value) == value && std::fabs(value) < 9.2e18) {
    return format_int64(static_cast<int64_t>(value));
  }
  return format_double(value);
}

[[nodiscard]] inline std::string range_text(const ParamSpec& p) {
  return "[" + bound_text(p, p.min) + ", " + bound_text(p, p.max) + "]";
}

/// 按参数元数据解析并校验字符串值（D2.2 的格式）。失败抛 Error(SZ3D_E_INVALID_PARAM_VALUE)。
[[nodiscard]] inline ParamValue parse_param_value(const ParamSpec& p, std::string_view raw) {
  ParamValue v;
  const std::string text(raw);
  switch (p.kind) {
    case ParamKind::Int:
      if (!parse_int64(raw, v.i)) throw Error(SZ3D_E_INVALID_PARAM_VALUE, p.name + " 不是有效的整数：" + text);
      if (p.has_range && (static_cast<double>(v.i) < p.min || static_cast<double>(v.i) > p.max)) {
        throw Error(SZ3D_E_INVALID_PARAM_VALUE, p.name + " 超出范围 " + range_text(p) + "：" + text);
      }
      v.d = static_cast<double>(v.i);
      break;
    case ParamKind::Double:
      if (!parse_double(raw, v.d)) throw Error(SZ3D_E_INVALID_PARAM_VALUE, p.name + " 不是有效的数值：" + text);
      if (p.has_range && (v.d < p.min || v.d > p.max)) {
        throw Error(SZ3D_E_INVALID_PARAM_VALUE, p.name + " 超出范围 " + range_text(p) + "：" + text);
      }
      break;
    case ParamKind::Bool:
      if (!parse_bool(raw, v.b)) throw Error(SZ3D_E_INVALID_PARAM_VALUE, p.name + " 不是有效的布尔值（True/False）：" + text);
      break;
    case ParamKind::Enum: {
      for (std::size_t i = 0; i < p.options.size(); ++i) {
        if (iequals_ascii(p.options[i], raw)) {
          v.index = static_cast<int>(i);
          v.s = p.options[i];
          return v;
        }
      }
      std::string joined;
      for (std::size_t i = 0; i < p.options.size(); ++i) {
        if (i > 0) joined += "/";
        joined += p.options[i];
      }
      throw Error(SZ3D_E_INVALID_PARAM_VALUE, p.name + " 不是有效选项（可选：" + joined + "）：" + text);
    }
    case ParamKind::String:
    case ParamKind::FilePath:
      v.s = text;
      break;
  }
  return v;
}

/// 已解析值的规范化文本（D2.2 格式）。
[[nodiscard]] inline std::string format_param_value(const ParamSpec& p, const ParamValue& v) {
  switch (p.kind) {
    case ParamKind::Int: return format_int64(v.i);
    case ParamKind::Double: return format_double(v.d);
    case ParamKind::Bool: return v.b ? "True" : "False";
    case ParamKind::Enum:
    case ParamKind::String:
    case ParamKind::FilePath: return v.s;
  }
  return v.s;
}

/// 实际使用的默认值：显式给出的值；否则 int/double 取 min（无 min 时为 0，再限制到 max），bool 为 False，enum 为第一项，字符串为空。
[[nodiscard]] inline std::string effective_default(const ParamSpec& p) {
  if (p.has_default) return p.default_value;
  switch (p.kind) {
    case ParamKind::Int: return format_int64(p.has_range ? static_cast<int64_t>(p.min) : 0);
    case ParamKind::Double: return format_double(p.has_range ? p.min : 0.0);
    case ParamKind::Bool: return "False";
    case ParamKind::Enum: return p.options.empty() ? std::string() : p.options.front();
    case ParamKind::String:
    case ParamKind::FilePath: return {};
  }
  return {};
}

/// 构建期检查单个参数；返回空串表示通过，否则为错误描述。
[[nodiscard]] inline std::string validate_param(const ParamSpec& p) {
  if (!is_valid_identifier(p.name)) return "参数名不合法（须匹配 [A-Za-z_][A-Za-z0-9_]{0,63}）：" + p.name;
  if (p.has_range) {
    if (!std::isfinite(p.min) || !std::isfinite(p.max)) return "参数 " + p.name + " 的范围必须是有限值";
    if (p.min > p.max) return "参数 " + p.name + " 的范围 min 大于 max：" + range_text(p);
    if (p.kind == ParamKind::Int && (std::trunc(p.min) != p.min || std::trunc(p.max) != p.max)) {
      return "参数 " + p.name + " 是整数，范围必须是整数：" + range_text(p);
    }
  }
  if (p.has_step && (!std::isfinite(p.step) || p.step <= 0)) return "参数 " + p.name + " 的步长必须大于 0";
  if (p.kind == ParamKind::Enum) {
    if (p.options.empty()) return "枚举参数 " + p.name + " 没有选项";
    for (std::size_t i = 0; i < p.options.size(); ++i) {
      if (p.options[i].empty()) return "枚举参数 " + p.name + " 含空选项";
      for (std::size_t j = 0; j < i; ++j) {
        if (iequals_ascii(p.options[i], p.options[j])) return "枚举参数 " + p.name + " 的选项重复：" + p.options[i];
      }
    }
  }
  try {
    (void)parse_param_value(p, effective_default(p));
  } catch (const Error& e) {
    return "参数 " + p.name + " 的默认值无效：" + e.what();
  }
  return {};
}

}  // namespace detail
}  // namespace sz3d
