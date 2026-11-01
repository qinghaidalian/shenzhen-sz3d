#pragma once

#include <atomic>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <functional>
#include <initializer_list>
#include <memory>
#include <string>
#include <string_view>
#include <utility>
#include <vector>

#include "abi.h"
#include "detail/json_writer.hpp"
#include "detail/parse.hpp"
#include "param_spec.hpp"
#include "status.hpp"
#include "types.hpp"

namespace sz3d {

/// 端口声明。type 为 sz3d_value_type。
struct PortSpec {
  std::string name;
  int32_t type = SZ3D_VALUE_NONE;
  bool optional = false;
};

namespace detail {

/// 描述符 JSON 中的端口 type 文本。
[[nodiscard]] constexpr const char* port_type_name(int32_t type) noexcept {
  switch (type) {
    case SZ3D_VALUE_POINT_CLOUD: return "PointCloud";
    case SZ3D_VALUE_IMAGE: return "Image";
    case SZ3D_VALUE_DOUBLE: return "Double";
    case SZ3D_VALUE_INT: return "Int";
    case SZ3D_VALUE_BOOL: return "Bool";
    case SZ3D_VALUE_STRING: return "String";
    default: return "None";
  }
}

}  // namespace detail

/// 算子元数据（非模板部分）：类型信息、端口与参数列表、构建期检查和描述符 JSON 输出。
class SpecBase {
public:
  virtual ~SpecBase() = default;

  [[nodiscard]] const std::string& type_name() const noexcept { return type_name_; }
  [[nodiscard]] const std::vector<PortSpec>& inputs() const noexcept { return inputs_; }
  [[nodiscard]] const std::vector<PortSpec>& outputs() const noexcept { return outputs_; }
  [[nodiscard]] const std::vector<ParamSpec>& params() const noexcept { return params_; }

  /// 构建期检查（D7.2）：类型名与端口名、参数名规则，重复名称，参数范围与默认值。返回空串表示通过。
  [[nodiscard]] std::string validate() const {
    if (!detail::is_valid_identifier(type_name_)) return "算子类型名不合法（须匹配 [A-Za-z_][A-Za-z0-9_]{0,63}）：" + type_name_;
    const auto prefix = "算子 " + type_name_ + "：";
    for (const auto* ports : {&inputs_, &outputs_}) {
      for (std::size_t i = 0; i < ports->size(); ++i) {
        const auto& port = (*ports)[i];
        if (!detail::is_valid_identifier(port.name)) return prefix + "端口名不合法：" + port.name;
        for (std::size_t j = 0; j < i; ++j) {
          if ((*ports)[j].name == port.name) return prefix + "端口名重复：" + port.name;
        }
      }
    }
    for (std::size_t i = 0; i < params_.size(); ++i) {
      if (auto error = detail::validate_param(params_[i]); !error.empty()) return prefix + error;
      for (std::size_t j = 0; j < i; ++j) {
        if (params_[j].name == params_[i].name) return prefix + "参数名重复：" + params_[i].name;
      }
    }
    return {};
  }

  /// 输出本算子的描述符对象（D2.4）。调用前须先通过 validate()。
  void write_json(detail::JsonWriter& w) const {
    w.begin_object();
    w.key("typeName").string(type_name_);
    w.key("displayName").string(display_name_.empty() ? type_name_ : display_name_);
    w.key("category").string(category_);
    w.key("description").string(description_);
    w.key("version").string(version_);
    w.key("inputs").begin_array();
    for (const auto& port : inputs_) {
      w.begin_object();
      w.key("name").string(port.name);
      w.key("type").string(detail::port_type_name(port.type));
      w.key("optional").boolean(port.optional);
      w.end_object();
    }
    w.end_array();
    w.key("outputs").begin_array();
    for (const auto& port : outputs_) {
      w.begin_object();
      w.key("name").string(port.name);
      w.key("type").string(detail::port_type_name(port.type));
      w.end_object();
    }
    w.end_array();
    w.key("parameters").begin_array();
    for (const auto& p : params_) {
      w.begin_object();
      w.key("name").string(p.name);
      w.key("displayName").string(p.display_name.empty() ? p.name : p.display_name);
      w.key("kind").string(kind_name(p.kind));
      w.key("default").string(detail::format_param_value(p, detail::parse_param_value(p, detail::effective_default(p))));
      if (p.has_range) {
        w.key("min").raw_number(detail::bound_text(p, p.min));
        w.key("max").raw_number(detail::bound_text(p, p.max));
      }
      if (p.has_step) w.key("step").raw_number(detail::bound_text(p, p.step));
      if (!p.unit.empty()) w.key("unit").string(p.unit);
      if (!p.group.empty()) w.key("group").string(p.group);
      if (!p.description.empty()) w.key("description").string(p.description);
      if (p.kind == ParamKind::Enum) {
        w.key("options").begin_array();
        for (const auto& option : p.options) w.string(option);
        w.end_array();
      }
      if (p.kind == ParamKind::FilePath && !p.file_filter.empty()) w.key("fileFilter").string(p.file_filter);
      w.end_object();
    }
    w.end_array();
    w.end_object();
  }

protected:
  std::string type_name_;
  std::string display_name_;
  std::string category_ = "C++ 算子";
  std::string description_;
  std::string version_ = "1.0.0";
  std::vector<PortSpec> inputs_;
  std::vector<PortSpec> outputs_;
  std::vector<ParamSpec> params_;
};

template <class D>
class Spec;

/// 参数链式构建器：s.param_double(...).display(...).range(...)。
template <class D>
class ParamBuilder {
public:
  ParamBuilder(Spec<D>& spec, std::size_t index) noexcept : spec_(&spec), index_(index) {}

  ParamBuilder& display(std::string_view text) { p().display_name = text; return *this; }
  ParamBuilder& description(std::string_view text) { p().description = text; return *this; }
  ParamBuilder& group(std::string_view text) { p().group = text; return *this; }
  ParamBuilder& unit(std::string_view text) { p().unit = text; return *this; }
  ParamBuilder& file_filter(std::string_view filter) { p().file_filter = filter; return *this; }
  ParamBuilder& range(double min, double max) { p().has_range = true; p().min = min; p().max = max; return *this; }
  ParamBuilder& step(double value) { p().has_step = true; p().step = value; return *this; }

  ParamBuilder& default_value(double value) {
    return set_default(p().kind == ParamKind::Int && static_cast<double>(static_cast<int64_t>(value)) == value
                           ? detail::format_int64(static_cast<int64_t>(value))
                           : detail::format_double(value));
  }
  ParamBuilder& default_value(int64_t value) { return set_default(detail::format_int64(value)); }
  ParamBuilder& default_value(int value) { return default_value(static_cast<int64_t>(value)); }
  ParamBuilder& default_value(bool value) { return set_default(value ? "True" : "False"); }
  ParamBuilder& default_value(const char* value) { return set_default(value ? value : ""); }
  ParamBuilder& default_value(std::string_view value) { return set_default(std::string(value)); }

private:
  ParamSpec& p() { return spec_->param_at(index_); }
  ParamBuilder& set_default(std::string value) {
    p().has_default = true;
    p().default_value = std::move(value);
    return *this;
  }

  Spec<D>* spec_;
  std::size_t index_;
};

/// 算子 D 的静态元数据构建器（D7.1/D7.2）。由 D::define(Spec<D>&) 填写，每个算子类型只构建一次。
template <class D>
class Spec final : public SpecBase {
public:
  using Setter = std::function<void(D&, const ParamValue&)>;

  Spec& type(std::string_view name) { type_name_ = name; return *this; }
  Spec& display(std::string_view text) { display_name_ = text; return *this; }
  Spec& category(std::string_view text) { category_ = text; return *this; }
  Spec& description(std::string_view text) { description_ = text; return *this; }
  Spec& version(std::string_view text) { version_ = text; return *this; }

  Spec& input_point_cloud(std::string_view name, bool optional = false) { return input(name, SZ3D_VALUE_POINT_CLOUD, optional); }
  Spec& input_image(std::string_view name, bool optional = false) { return input(name, SZ3D_VALUE_IMAGE, optional); }
  Spec& input_double(std::string_view name, bool optional = false) { return input(name, SZ3D_VALUE_DOUBLE, optional); }
  Spec& input_int(std::string_view name, bool optional = false) { return input(name, SZ3D_VALUE_INT, optional); }
  Spec& input_bool(std::string_view name, bool optional = false) { return input(name, SZ3D_VALUE_BOOL, optional); }
  Spec& input_string(std::string_view name, bool optional = false) { return input(name, SZ3D_VALUE_STRING, optional); }

  Spec& output_point_cloud(std::string_view name) { return output(name, SZ3D_VALUE_POINT_CLOUD); }
  Spec& output_image(std::string_view name) { return output(name, SZ3D_VALUE_IMAGE); }
  Spec& output_double(std::string_view name) { return output(name, SZ3D_VALUE_DOUBLE); }
  Spec& output_int(std::string_view name) { return output(name, SZ3D_VALUE_INT); }
  Spec& output_bool(std::string_view name) { return output(name, SZ3D_VALUE_BOOL); }
  Spec& output_string(std::string_view name) { return output(name, SZ3D_VALUE_STRING); }

  ParamBuilder<D> param_int(std::string_view name, int64_t D::*member) {
    return add(ParamKind::Int, name, [member](D& d, const ParamValue& v) { d.*member = v.i; });
  }
  ParamBuilder<D> param_double(std::string_view name, double D::*member) {
    return add(ParamKind::Double, name, [member](D& d, const ParamValue& v) { d.*member = v.d; });
  }
  ParamBuilder<D> param_bool(std::string_view name, bool D::*member) {
    return add(ParamKind::Bool, name, [member](D& d, const ParamValue& v) { d.*member = v.b; });
  }
  ParamBuilder<D> param_string(std::string_view name, std::string D::*member) {
    return add(ParamKind::String, name, [member](D& d, const ParamValue& v) { d.*member = v.s; });
  }
  ParamBuilder<D> param_file_path(std::string_view name, std::string D::*member) {
    return add(ParamKind::FilePath, name, [member](D& d, const ParamValue& v) { d.*member = v.s; });
  }
  /// 枚举参数：成员存匹配到的选项索引。
  ParamBuilder<D> param_enum(std::string_view name, int D::*member, std::initializer_list<std::string_view> options) {
    auto builder = add(ParamKind::Enum, name, [member](D& d, const ParamValue& v) { d.*member = v.index; });
    auto& spec = params_.back();
    for (const auto option : options) spec.options.emplace_back(option);
    return builder;
  }

  /// 按名称设参：未知名称抛 Error(SZ3D_E_UNKNOWN_PARAM)，解析或越界抛 Error(SZ3D_E_INVALID_PARAM_VALUE)。
  void set(D& instance, std::string_view name, std::string_view value) const {
    for (std::size_t i = 0; i < params_.size(); ++i) {
      if (params_[i].name == name) {
        setters_[i](instance, detail::parse_param_value(params_[i], value));
        return;
      }
    }
    throw Error(SZ3D_E_UNKNOWN_PARAM, "未知参数：" + std::string(name));
  }

  /// 把全部默认值写入新实例。
  void apply_defaults(D& instance) const {
    for (std::size_t i = 0; i < params_.size(); ++i) {
      setters_[i](instance, detail::parse_param_value(params_[i], detail::effective_default(params_[i])));
    }
  }

  /// 仅供 ParamBuilder 使用。
  ParamSpec& param_at(std::size_t index) { return params_[index]; }

private:
  Spec& input(std::string_view name, int32_t type, bool optional) {
    inputs_.push_back(PortSpec{std::string(name), type, optional});
    return *this;
  }
  Spec& output(std::string_view name, int32_t type) {
    outputs_.push_back(PortSpec{std::string(name), type, false});
    return *this;
  }
  ParamBuilder<D> add(ParamKind kind, std::string_view name, Setter setter) {
    ParamSpec spec;
    spec.kind = kind;
    spec.name = name;
    params_.push_back(std::move(spec));
    setters_.push_back(std::move(setter));
    return ParamBuilder<D>(*this, params_.size() - 1);
  }

  std::vector<Setter> setters_;
};

class ExecContext;

/// 所有算子的非模板基类：持有输出缓冲，负责执行前的输入检查与输出到 ABI 值的转换。
class OperatorBase {
public:
  virtual ~OperatorBase() = default;

  /// 本算子类型的元数据。
  [[nodiscard]] virtual const SpecBase& spec_base() const noexcept = 0;
  /// 按名称设参（字符串值，D2.2 格式）。
  virtual void set_param(std::string_view name, std::string_view value) = 0;
  /// 算子逻辑。
  virtual void execute(ExecContext& ctx) = 0;

  /// 执行一次：检查 input_count 与声明一致、把所有输出标为 NONE，然后调用 execute。失败时所有输出保持 NONE。
  void run(const sz3d_value* inputs, int32_t input_count, const int32_t* cancel_flag);

  /// 读取输出：index 按描述符 outputs 顺序。返回的指针在下一次 run 或析构前有效。
  void get_output(int32_t index, sz3d_value& out) const;

private:
  friend class ExecContext;

  struct OutputSlot {
    int32_t type = SZ3D_VALUE_NONE;
    bool written = false;
    PointCloudBuffer cloud;
    ImageBuffer image;
    double f64 = 0;
    int64_t i64 = 0;
    bool boolean = false;
    std::string str;
  };

  OutputSlot& slot(std::string_view port, int32_t expected_type);
  void reset_outputs();

  std::vector<OutputSlot> outputs_;
};

/// 一次执行的上下文：读取输入、写出输出、查询取消。
class ExecContext {
public:
  ExecContext(OperatorBase& op, const sz3d_value* inputs, int32_t input_count, const int32_t* cancel_flag)
      : op_(op), spec_(op.spec_base()), inputs_(inputs), count_(input_count), flag_(cancel_flag),
        clouds_(static_cast<std::size_t>(input_count > 0 ? input_count : 0)),
        images_(static_cast<std::size_t>(input_count > 0 ? input_count : 0)) {}

  /// 输入端口是否已声明且本次有数据（非 NONE）。
  [[nodiscard]] bool has_input(std::string_view port) const noexcept {
    const auto i = index_of(port);
    return i >= 0 && inputs_ != nullptr && inputs_[i].type != SZ3D_VALUE_NONE;
  }

  [[nodiscard]] const PointCloudView& point_cloud(std::string_view port) const {
    const auto i = require(port, SZ3D_VALUE_POINT_CLOUD);
    const auto& c = inputs_[i].u.cloud;
    if (c.count < 0 || (c.count > 0 && (c.x == nullptr || c.y == nullptr || c.z == nullptr))) {
      throw Error(SZ3D_E_INVALID_ARGUMENT, "输入端口 '" + std::string(port) + "' 点云数据无效");
    }
    clouds_[static_cast<std::size_t>(i)] = PointCloudView(c);
    return clouds_[static_cast<std::size_t>(i)];
  }

  [[nodiscard]] const ImageView& image(std::string_view port) const {
    const auto i = require(port, SZ3D_VALUE_IMAGE);
    const auto& img = inputs_[i].u.image;
    const auto format = static_cast<ImageFormat>(img.format);
    const auto ch = channels_of(format);
    if (ch == 0 || img.width <= 0 || img.height <= 0 || img.data == nullptr ||
        static_cast<int64_t>(img.stride_bytes) < static_cast<int64_t>(img.width) * ch) {
      throw Error(SZ3D_E_INVALID_ARGUMENT, "输入端口 '" + std::string(port) + "' 图像数据无效");
    }
    auto& view = images_[static_cast<std::size_t>(i)];
    view = ImageView{img.width, img.height, img.stride_bytes, format, img.data};
    return view;
  }

  [[nodiscard]] double number(std::string_view port) const { return inputs_[require(port, SZ3D_VALUE_DOUBLE)].u.f64; }
  [[nodiscard]] int64_t integer(std::string_view port) const { return inputs_[require(port, SZ3D_VALUE_INT)].u.i64; }
  [[nodiscard]] bool boolean(std::string_view port) const { return inputs_[require(port, SZ3D_VALUE_BOOL)].u.boolean != 0; }
  [[nodiscard]] std::string_view text(std::string_view port) const {
    const auto* s = inputs_[require(port, SZ3D_VALUE_STRING)].u.str;
    return s != nullptr ? std::string_view(s) : std::string_view();
  }

  /// 点云输出缓冲（已 clear，保留容量）。
  PointCloudBuffer& output_point_cloud(std::string_view port) {
    auto& s = op_.slot(port, SZ3D_VALUE_POINT_CLOUD);
    s.cloud.clear();
    return s.cloud;
  }
  /// 图像输出缓冲；调用方用 resize 设定尺寸。
  ImageBuffer& output_image(std::string_view port) { return op_.slot(port, SZ3D_VALUE_IMAGE).image; }

  void set_output(std::string_view port, double value) { op_.slot(port, SZ3D_VALUE_DOUBLE).f64 = value; }
  void set_output(std::string_view port, int64_t value) { op_.slot(port, SZ3D_VALUE_INT).i64 = value; }
  void set_output(std::string_view port, int value) { set_output(port, static_cast<int64_t>(value)); }
  void set_output(std::string_view port, bool value) { op_.slot(port, SZ3D_VALUE_BOOL).boolean = value; }
  void set_output(std::string_view port, std::string value) { op_.slot(port, SZ3D_VALUE_STRING).str = std::move(value); }
  void set_output(std::string_view port, std::string_view value) { set_output(port, std::string(value)); }
  void set_output(std::string_view port, const char* value) { set_output(port, std::string(value ? value : "")); }

  /// 宿主是否已请求取消。cancel_flag 在 ABI 上是 const int32_t*；atomic_ref 需要非 const 引用，
  /// const_cast 只为构造 atomic_ref，SDK 只做 acquire 读、从不写入（D6）。
  [[nodiscard]] bool cancelled() const noexcept {
    return flag_ && std::atomic_ref<int32_t>(*const_cast<int32_t*>(flag_)).load(std::memory_order_acquire) != 0;
  }

  /// 已取消时抛 sz3d::Cancelled（映射为 SZ3D_E_CANCELLED）。
  void throw_if_cancelled() const {
    if (cancelled()) throw Cancelled();
  }

private:
  [[nodiscard]] int32_t index_of(std::string_view port) const noexcept {
    const auto& ins = spec_.inputs();
    for (std::size_t i = 0; i < ins.size(); ++i) {
      if (ins[i].name == port) return static_cast<int32_t>(i);
    }
    return -1;
  }

  [[nodiscard]] int32_t require(std::string_view port, int32_t expected) const {
    const auto i = index_of(port);
    if (i < 0) throw Error(SZ3D_E_INTERNAL, "输入端口 '" + std::string(port) + "' 未声明");
    const auto& v = inputs_[i];
    if (v.type == SZ3D_VALUE_NONE) throw Error(SZ3D_E_MISSING_INPUT, "输入端口 '" + std::string(port) + "' 没有数据");
    if (v.type != expected) {
      throw Error(SZ3D_E_INPUT_TYPE_MISMATCH, "输入端口 '" + std::string(port) + "' 类型不符（期望 " +
                                                  detail::port_type_name(expected) + "，实际 " +
                                                  detail::port_type_name(v.type) + "）");
    }
    return i;
  }

  OperatorBase& op_;
  const SpecBase& spec_;
  const sz3d_value* inputs_;
  int32_t count_;
  const int32_t* flag_;
  mutable std::vector<PointCloudView> clouds_;
  mutable std::vector<ImageView> images_;
};

inline OperatorBase::OutputSlot& OperatorBase::slot(std::string_view port, int32_t expected_type) {
  const auto& outs = spec_base().outputs();
  for (std::size_t i = 0; i < outs.size() && i < outputs_.size(); ++i) {
    if (outs[i].name == port) {
      if (outs[i].type != expected_type) {
        throw Error(SZ3D_E_INTERNAL, "输出端口 '" + std::string(port) + "' 类型不符（声明为 " +
                                         detail::port_type_name(outs[i].type) + "）");
      }
      outputs_[i].written = true;
      return outputs_[i];
    }
  }
  throw Error(SZ3D_E_INTERNAL, "输出端口 '" + std::string(port) + "' 未声明");
}

inline void OperatorBase::reset_outputs() {
  const auto& outs = spec_base().outputs();
  if (outputs_.size() != outs.size()) outputs_.resize(outs.size());
  for (std::size_t i = 0; i < outs.size(); ++i) {
    outputs_[i].type = outs[i].type;
    outputs_[i].written = false;
  }
}

inline void OperatorBase::run(const sz3d_value* inputs, int32_t input_count, const int32_t* cancel_flag) {
  const auto declared = spec_base().inputs().size();
  if (input_count < 0 || static_cast<std::size_t>(input_count) != declared) {
    throw Error(SZ3D_E_INVALID_ARGUMENT, "输入数量不符：声明 " + std::to_string(declared) + "，实际 " + std::to_string(input_count));
  }
  if (input_count > 0 && inputs == nullptr) throw Error(SZ3D_E_INVALID_ARGUMENT, "inputs 为空");
  reset_outputs();
  try {
    ExecContext ctx(*this, input_count > 0 ? inputs : nullptr, input_count, cancel_flag);
    execute(ctx);
  } catch (...) {
    for (auto& s : outputs_) s.written = false;  // 失败时不暴露半成品输出；异常继续上抛
    throw;
  }
}

inline void OperatorBase::get_output(int32_t index, sz3d_value& out) const {
  if (index < 0 || static_cast<std::size_t>(index) >= spec_base().outputs().size()) {
    throw Error(SZ3D_E_INVALID_ARGUMENT, "输出索引越界：" + std::to_string(index));
  }
  std::memset(&out, 0, sizeof(out));
  out.type = SZ3D_VALUE_NONE;
  if (static_cast<std::size_t>(index) >= outputs_.size()) return;
  const auto& s = outputs_[static_cast<std::size_t>(index)];
  if (!s.written) return;
  const auto name = spec_base().outputs()[static_cast<std::size_t>(index)].name;
  switch (s.type) {
    case SZ3D_VALUE_POINT_CLOUD: {
      const auto& c = s.cloud;
      const auto n = c.x.size();
      if (c.y.size() != n || c.z.size() != n) throw Error(SZ3D_E_INTERNAL, "输出点云 '" + name + "' 的 x/y/z 长度不一致");
      const bool color = !c.r.empty() || !c.g.empty() || !c.b.empty();
      if (color && (c.r.size() != n || c.g.size() != n || c.b.size() != n)) {
        throw Error(SZ3D_E_INTERNAL, "输出点云 '" + name + "' 的颜色数组长度不一致");
      }
      const bool normals = !c.nx.empty() || !c.ny.empty() || !c.nz.empty();
      if (normals && (c.nx.size() != n || c.ny.size() != n || c.nz.size() != n)) {
        throw Error(SZ3D_E_INTERNAL, "输出点云 '" + name + "' 的法向数组长度不一致");
      }
      out.u.cloud.count = static_cast<int64_t>(n);
      out.u.cloud.x = c.x.data(); out.u.cloud.y = c.y.data(); out.u.cloud.z = c.z.data();
      if (color && n > 0) { out.u.cloud.r = c.r.data(); out.u.cloud.g = c.g.data(); out.u.cloud.b = c.b.data(); }
      if (normals && n > 0) { out.u.cloud.nx = c.nx.data(); out.u.cloud.ny = c.ny.data(); out.u.cloud.nz = c.nz.data(); }
      break;
    }
    case SZ3D_VALUE_IMAGE: {
      const auto& img = s.image;
      if (img.width <= 0 || img.height <= 0 || img.channels() == 0 ||
          img.data.size() != static_cast<std::size_t>(img.stride()) * static_cast<std::size_t>(img.height)) {
        throw Error(SZ3D_E_INTERNAL, "输出图像 '" + name + "' 尺寸或格式无效");
      }
      out.u.image.width = img.width;
      out.u.image.height = img.height;
      out.u.image.stride_bytes = img.stride();
      out.u.image.format = static_cast<int32_t>(img.format);
      out.u.image.data = img.data.data();
      break;
    }
    case SZ3D_VALUE_DOUBLE: out.u.f64 = s.f64; break;
    case SZ3D_VALUE_INT: out.u.i64 = s.i64; break;
    case SZ3D_VALUE_BOOL: out.u.boolean = s.boolean ? 1 : 0; break;
    case SZ3D_VALUE_STRING: out.u.str = s.str.c_str(); break;
    default: return;
  }
  out.type = s.type;
}

/// CRTP 算子基类：D 需提供 static void define(Spec<D>&) 与 void execute(ExecContext&) override。
template <class D>
class Operator : public OperatorBase {
public:
  /// 本类型的静态元数据（首次访问时调用 D::define 构建，线程安全）。
  static const Spec<D>& spec() {
    static const Spec<D> instance = [] {
      Spec<D> s;
      D::define(s);
      return s;
    }();
    return instance;
  }

  /// 创建新实例并按 Spec 写入全部默认值。元数据未通过构建期检查时抛 Error(SZ3D_E_INTERNAL)。
  static std::unique_ptr<OperatorBase> create_instance() {
    const auto& s = spec();
    if (auto error = s.validate(); !error.empty()) throw Error(SZ3D_E_INTERNAL, error);
    auto instance = std::make_unique<D>();
    s.apply_defaults(*instance);
    return instance;
  }

  [[nodiscard]] const SpecBase& spec_base() const noexcept override { return spec(); }

  void set_param(std::string_view name, std::string_view value) override {
    spec().set(static_cast<D&>(*this), name, value);
  }
};

}  // namespace sz3d
