#pragma once

#include <cstdint>
#include <exception>
#include <memory>
#include <new>
#include <string>
#include <string_view>

#include "abi.h"
#include "operator.hpp"
#include "registry.hpp"
#include "status.hpp"

/// 不透明句柄的实际定义（只在 DLL 内部可见）。
struct sz3d_operator {
  std::unique_ptr<sz3d::OperatorBase> impl;
};

namespace sz3d::detail {

/// 每线程的最后错误消息。默认空串，因此 sz3d_last_error 永不返回 NULL。
inline thread_local std::string tl_last_error;

inline void clear_last_error() noexcept { tl_last_error.clear(); }

/// 赋值本身可能 bad_alloc：失败时清空，保证从不抛出（catch 分支内调用）。
inline void set_last_error(std::string_view message) noexcept {
  try {
    tl_last_error.assign(message);
  } catch (...) {
    tl_last_error.clear();
  }
}

/// 状态码导出的统一包装（D5 catch 链）：入口清空 last_error，异常映射为状态码。
template <class F>
int32_t guarded(F&& body) noexcept {
  try {
    clear_last_error();
    body();
    return SZ3D_OK;
  } catch (const Cancelled&) {
    set_last_error("已取消");
    return SZ3D_E_CANCELLED;
  } catch (const Error& e) {
    set_last_error(e.what());
    return e.status();
  } catch (const std::bad_alloc&) {
    set_last_error("内存不足");
    return SZ3D_E_OUT_OF_MEMORY;
  } catch (const std::exception& e) {
    set_last_error(e.what());
    return SZ3D_E_EXECUTION_FAILED;
  } catch (...) {
    set_last_error("未知 C++ 异常");
    return SZ3D_E_INTERNAL;
  }
}

/// sz3d_describe 的实现：函数内 static 惰性生成（线程安全；生成抛异常时下次调用重试）。失败返回 NULL。
inline const char* export_describe(const char* plugin_id, const char* plugin_name, const char* version) noexcept {
  try {
    clear_last_error();
    static const std::string json = Registry::instance().describe(plugin_id, plugin_name, version);
    return json.c_str();
  } catch (const Cancelled&) {
    set_last_error("已取消");
  } catch (const Error& e) {
    set_last_error(e.what());
  } catch (const std::bad_alloc&) {
    set_last_error("内存不足");
  } catch (const std::exception& e) {
    set_last_error(e.what());
  } catch (...) {
    set_last_error("未知 C++ 异常");
  }
  return nullptr;
}

inline int32_t export_create(const char* type_name, sz3d_operator** out_op) noexcept {
  return guarded([&] {
    if (out_op == nullptr) throw Error(SZ3D_E_INVALID_ARGUMENT, "out_op 为空");
    *out_op = nullptr;
    if (type_name == nullptr) throw Error(SZ3D_E_INVALID_ARGUMENT, "type_name 为空");
    auto impl = Registry::instance().create(type_name);
    *out_op = new sz3d_operator{std::move(impl)};
  });
}

inline void export_destroy(sz3d_operator* op) noexcept {
  clear_last_error();
  try {
    delete op;
  } catch (...) {
    set_last_error("析构异常");
  }
}

inline int32_t export_set_param(sz3d_operator* op, const char* name, const char* value) noexcept {
  return guarded([&] {
    if (op == nullptr || name == nullptr || value == nullptr) throw Error(SZ3D_E_INVALID_ARGUMENT, "op、name 或 value 为空");
    op->impl->set_param(name, value);
  });
}

inline int32_t export_execute(sz3d_operator* op, const sz3d_value* inputs, int32_t input_count, const int32_t* cancel_flag) noexcept {
  return guarded([&] {
    if (op == nullptr) throw Error(SZ3D_E_INVALID_ARGUMENT, "op 为空");
    op->impl->run(inputs, input_count, cancel_flag);
  });
}

inline int32_t export_get_output(sz3d_operator* op, int32_t index, sz3d_value* out_value) noexcept {
  return guarded([&] {
    if (op == nullptr || out_value == nullptr) throw Error(SZ3D_E_INVALID_ARGUMENT, "op 或 out_value 为空");
    op->impl->get_output(index, *out_value);
  });
}

}  // namespace sz3d::detail

/// 在全库唯一的一个 .cpp 中使用：生成 abi.h 声明的全部 8 个 extern "C" 导出（D2.2，按 D5 逐导出表包装）。
#define SZ3D_DEFINE_PLUGIN(PLUGIN_ID, PLUGIN_NAME, PLUGIN_VERSION)                                              \
  extern "C" SZ3D_EXPORT uint32_t sz3d_abi_version(void) noexcept { return SZ3D_ABI_VERSION; }                  \
  extern "C" SZ3D_EXPORT const char* sz3d_describe(void) noexcept {                                             \
    return ::sz3d::detail::export_describe(PLUGIN_ID, PLUGIN_NAME, PLUGIN_VERSION);                             \
  }                                                                                                             \
  extern "C" SZ3D_EXPORT const char* sz3d_last_error(void) noexcept { return ::sz3d::detail::tl_last_error.c_str(); } \
  extern "C" SZ3D_EXPORT int32_t sz3d_create(const char* type_name, sz3d_operator** out_op) noexcept {          \
    return ::sz3d::detail::export_create(type_name, out_op);                                                    \
  }                                                                                                             \
  extern "C" SZ3D_EXPORT void sz3d_destroy(sz3d_operator* op) noexcept { ::sz3d::detail::export_destroy(op); }  \
  extern "C" SZ3D_EXPORT int32_t sz3d_set_param(sz3d_operator* op, const char* name, const char* value) noexcept { \
    return ::sz3d::detail::export_set_param(op, name, value);                                                   \
  }                                                                                                             \
  extern "C" SZ3D_EXPORT int32_t sz3d_execute(sz3d_operator* op, const sz3d_value* inputs, int32_t input_count, \
                                              const int32_t* cancel_flag) noexcept {                            \
    return ::sz3d::detail::export_execute(op, inputs, input_count, cancel_flag);                                \
  }                                                                                                             \
  extern "C" SZ3D_EXPORT int32_t sz3d_get_output(sz3d_operator* op, int32_t index, sz3d_value* out_value) noexcept { \
    return ::sz3d::detail::export_get_output(op, index, out_value);                                             \
  }
