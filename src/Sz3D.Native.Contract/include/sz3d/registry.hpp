#pragma once

#include <memory>
#include <string>
#include <string_view>
#include <vector>

#include "abi.h"
#include "detail/json_writer.hpp"
#include "operator.hpp"
#include "status.hpp"

namespace sz3d {

/// 算子注册表。DLL 内用 Registry::instance()（Meyers 单例）；测试可以构造独立实例。
class Registry {
public:
  using SpecFn = const SpecBase& (*)();
  using FactoryFn = std::unique_ptr<OperatorBase> (*)();

  struct Entry {
    SpecFn spec;
    FactoryFn factory;
  };

  /// 进程（DLL）内唯一实例；函数内 static，线程安全初始化，且早于任何注册对象使用。
  static Registry& instance() {
    static Registry registry;
    return registry;
  }

  /// 注册算子类型 T（T 派生自 Operator<T>）。只记录函数指针，不在静态初始化期间构建元数据。
  template <class T>
  void add() {
    entries_.push_back(Entry{[]() -> const SpecBase& { return T::spec(); }, &T::create_instance});
  }

  [[nodiscard]] const std::vector<Entry>& entries() const noexcept { return entries_; }

  /// 按类型名创建实例；未注册时抛 Error(SZ3D_E_UNKNOWN_TYPE)。
  [[nodiscard]] std::unique_ptr<OperatorBase> create(std::string_view type_name) const {
    for (const auto& e : entries_) {
      if (e.spec().type_name() == type_name) return e.factory();
    }
    throw Error(SZ3D_E_UNKNOWN_TYPE, "未知算子类型：" + std::string(type_name));
  }

  /// 生成插件描述符 JSON（D2.4）。任一算子未通过构建期检查或类型名重复时抛 Error(SZ3D_E_INTERNAL)。
  [[nodiscard]] std::string describe(std::string_view plugin_id, std::string_view plugin_name, std::string_view version) const {
    for (std::size_t i = 0; i < entries_.size(); ++i) {
      const auto& spec = entries_[i].spec();
      if (auto error = spec.validate(); !error.empty()) throw Error(SZ3D_E_INTERNAL, error);
      for (std::size_t j = 0; j < i; ++j) {
        if (entries_[j].spec().type_name() == spec.type_name()) {
          throw Error(SZ3D_E_INTERNAL, "算子类型名重复：" + spec.type_name());
        }
      }
    }
    detail::JsonWriter w;
    w.begin_object();
    w.key("abiVersion").integer(SZ3D_ABI_VERSION);
    w.key("pluginId").string(plugin_id);
    w.key("pluginName").string(plugin_name);
    w.key("version").string(version);
    w.key("operators").begin_array();
    for (const auto& e : entries_) e.spec().write_json(w);
    w.end_array();
    w.end_object();
    return w.str();
  }

private:
  std::vector<Entry> entries_;
};

namespace detail {

/// SZ3D_REGISTER_OPERATOR 生成的静态注册对象。
template <class T>
struct Registrar {
  Registrar() { Registry::instance().add<T>(); }
};

}  // namespace detail
}  // namespace sz3d

/// 在算子 .cpp 末尾使用：把 T 注册进本 DLL 的注册表。算子 .cpp 必须直接编进 DLL（不要经静态库），否则注册对象可能被链接器裁掉。
#define SZ3D_REGISTER_OPERATOR(T) \
  namespace { [[maybe_unused]] const ::sz3d::detail::Registrar<T> sz3d_registrar_##T{}; }
