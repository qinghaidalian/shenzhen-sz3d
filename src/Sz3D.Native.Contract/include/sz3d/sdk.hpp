#pragma once

// Sz3D C++ 算子 SDK 总头文件。算子源文件只需 #include <sz3d/sdk.hpp>；
// 全库唯一的一个 .cpp 中再写 SZ3D_DEFINE_PLUGIN(id, name, version) 生成导出函数。

#include "abi.h"
#include "operator.hpp"
#include "param_spec.hpp"
#include "plugin.hpp"
#include "registry.hpp"
#include "status.hpp"
#include "types.hpp"
#include "utf8.hpp"
