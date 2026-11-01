#pragma once

#include <cstdint>
#include <exception>
#include <stdexcept>
#include <string>

#include "abi.h"

namespace sz3d {

/// 携带 ABI 状态码的算子错误。状态码可以是任意 int32_t（第三方自定义码原样传给宿主）。
class Error : public std::runtime_error {
public:
  /// 用状态码和 UTF-8 消息构造。
  Error(int32_t status, const std::string& message) : std::runtime_error(message), status_(status) {}

  /// 只有状态码、没有消息时使用默认文案。
  explicit Error(int32_t status) : Error(status, "C++ 算子错误") {}

  /// 返回 ABI 状态码；SZ3D_OK 被视为 SDK 内部错误。
  [[nodiscard]] int32_t status() const noexcept { return status_ == SZ3D_OK ? SZ3D_E_INTERNAL : status_; }

private:
  int32_t status_;
};

/// 执行被宿主取消。由 ExecContext::throw_if_cancelled 抛出，映射为 SZ3D_E_CANCELLED。
class Cancelled : public std::exception {
public:
  [[nodiscard]] const char* what() const noexcept override { return "已取消"; }
};

}  // namespace sz3d
