/*
 * Sz3D C++ 算子 C ABI（ABI 版本 1）。
 *
 * 这是 C++ 算子 DLL 与 C# 宿主之间唯一的跨语言契约：纯 C 头文件、extern "C"、x64 默认调用约定。
 * 内存所有权原则：谁分配谁释放，任何内存都不跨边界释放（详见设计文档 D3）。
 */
#ifndef SZ3D_ABI_H
#define SZ3D_ABI_H

#include <stddef.h>
#include <stdint.h>

#define SZ3D_ABI_VERSION 1u

#ifndef SZ3D_EXPORT
#  ifdef _WIN32
#    define SZ3D_EXPORT __declspec(dllexport)
#  else
#    define SZ3D_EXPORT __attribute__((visibility("default")))
#  endif
#endif

/* 导出函数从不向调用方抛出 C++ 异常（SDK 在每个导出内部捕获全部异常，见 D5）。 */
#ifdef __cplusplus
#  define SZ3D_NOEXCEPT noexcept
#else
#  define SZ3D_NOEXCEPT
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef enum sz3d_status {           /* int32_t */
  SZ3D_OK = 0,
  SZ3D_E_INVALID_ARGUMENT = 1,       /* 空指针、索引越界、input_count 不符 */
  SZ3D_E_UNKNOWN_TYPE = 2,           /* sz3d_create 的 type_name 未注册 */
  SZ3D_E_UNKNOWN_PARAM = 3,
  SZ3D_E_INVALID_PARAM_VALUE = 4,    /* 解析失败 / 越界 / 非法枚举 / 参数间约束不满足 */
  SZ3D_E_MISSING_INPUT = 5,
  SZ3D_E_INPUT_TYPE_MISMATCH = 6,
  SZ3D_E_CANCELLED = 7,
  SZ3D_E_EXECUTION_FAILED = 8,       /* 算子逻辑错误、std::exception */
  SZ3D_E_OUT_OF_MEMORY = 9,          /* std::bad_alloc */
  SZ3D_E_INTERNAL = 10               /* catch(...) 未知异常 / SDK 内部错误 */
} sz3d_status;

typedef enum sz3d_value_type {       /* int32_t */
  SZ3D_VALUE_NONE = 0, SZ3D_VALUE_POINT_CLOUD = 1, SZ3D_VALUE_IMAGE = 2,
  SZ3D_VALUE_DOUBLE = 3, SZ3D_VALUE_INT = 4, SZ3D_VALUE_BOOL = 5, SZ3D_VALUE_STRING = 6
} sz3d_value_type;

typedef enum sz3d_image_format { SZ3D_IMAGE_GRAY8 = 1, SZ3D_IMAGE_BGR8 = 2, SZ3D_IMAGE_BGRA8 = 3 } sz3d_image_format;

typedef struct sz3d_point_cloud {    /* SOA，与 C# PointCloud 一一对应；80 字节 */
  int64_t count;
  const float* x; const float* y; const float* z;           /* 必需 */
  const uint8_t* r; const uint8_t* g; const uint8_t* b;     /* 可选：三者同时为空或同时非空 */
  const float* nx; const float* ny; const float* nz;        /* 可选：三者同时为空或同时非空 */
} sz3d_point_cloud;

typedef struct sz3d_image {          /* 24 字节 */
  int32_t width; int32_t height;
  int32_t stride_bytes;              /* >= width * channels */
  int32_t format;                    /* sz3d_image_format */
  const uint8_t* data;
} sz3d_image;

typedef struct sz3d_value {          /* 88 字节，union 偏移 8 */
  int32_t type;                      /* sz3d_value_type */
  int32_t reserved;                  /* 必须为 0 */
  union {
    sz3d_point_cloud cloud; sz3d_image image;
    double f64; int64_t i64; int32_t boolean; const char* str;   /* str: UTF-8，以 NUL 结尾 */
  } u;
} sz3d_value;

typedef struct sz3d_operator sz3d_operator;  /* 不透明句柄 */

SZ3D_EXPORT uint32_t    sz3d_abi_version(void) SZ3D_NOEXCEPT;
SZ3D_EXPORT const char* sz3d_describe(void) SZ3D_NOEXCEPT;                     /* 失败返回 NULL，并设置 last_error */
SZ3D_EXPORT const char* sz3d_last_error(void) SZ3D_NOEXCEPT;                   /* 永不为 NULL，无错误时为 ""；只读，不清空 last_error（D5） */
SZ3D_EXPORT int32_t     sz3d_create(const char* type_name, sz3d_operator** out_op) SZ3D_NOEXCEPT;
SZ3D_EXPORT void        sz3d_destroy(sz3d_operator* op) SZ3D_NOEXCEPT;          /* 接受 NULL */
SZ3D_EXPORT int32_t     sz3d_set_param(sz3d_operator* op, const char* name, const char* value) SZ3D_NOEXCEPT;
SZ3D_EXPORT int32_t     sz3d_execute(sz3d_operator* op, const sz3d_value* inputs, int32_t input_count,
                                     const int32_t* cancel_flag) SZ3D_NOEXCEPT;   /* cancel_flag 可为 NULL */
SZ3D_EXPORT int32_t     sz3d_get_output(sz3d_operator* op, int32_t index, sz3d_value* out_value) SZ3D_NOEXCEPT;

#ifdef __cplusplus
}  /* extern "C" */
#endif

#ifdef __cplusplus
#  define SZ3D_STATIC_ASSERT(cond, msg) static_assert(cond, msg)
#else
#  define SZ3D_STATIC_ASSERT(cond, msg) _Static_assert(cond, msg)   /* C11；MSVC 需 /std:c11 及以上 */
#endif

SZ3D_STATIC_ASSERT(sizeof(sz3d_point_cloud) == 80, "sz3d_point_cloud must be 80 bytes");
SZ3D_STATIC_ASSERT(sizeof(sz3d_image) == 24, "sz3d_image must be 24 bytes");
SZ3D_STATIC_ASSERT(sizeof(sz3d_value) == 88, "sz3d_value must be 88 bytes");
SZ3D_STATIC_ASSERT(offsetof(sz3d_value, u) == 8, "sz3d_value.u must be at offset 8");

#endif /* SZ3D_ABI_H */
