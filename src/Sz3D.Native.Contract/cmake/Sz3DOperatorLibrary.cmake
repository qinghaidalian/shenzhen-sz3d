# sz3d_add_operator_library(<name> SOURCES <src>...)
#
# 生成一个 Sz3D C++ 算子 DLL：SHARED 库，链接 sz3d::sdk，静态 CRT，输出到 ${SZ3D_OUTPUT_ROOT}/<Config>。
# 只接受源文件列表：算子 .cpp 必须直接编进 DLL，经静态库链接时注册对象可能被链接器裁掉。

include_guard(GLOBAL)

set(SZ3D_OUTPUT_ROOT "${CMAKE_BINARY_DIR}/bin" CACHE PATH "Sz3D C++ operator DLL output root (per-config subdirectories)")

function(sz3d_add_operator_library name)
  cmake_parse_arguments(PARSE_ARGV 1 ARG "" "" "SOURCES")
  if(NOT ARG_SOURCES)
    message(FATAL_ERROR "sz3d_add_operator_library(${name}): SOURCES is required")
  endif()
  if(ARG_UNPARSED_ARGUMENTS)
    message(FATAL_ERROR "sz3d_add_operator_library(${name}): unexpected arguments: ${ARG_UNPARSED_ARGUMENTS}")
  endif()
  if(NOT CMAKE_SIZEOF_VOID_P EQUAL 8)
    message(FATAL_ERROR "Sz3D C++ operators must be built for x64 (CMAKE_SIZEOF_VOID_P=${CMAKE_SIZEOF_VOID_P})")
  endif()

  add_library(${name} SHARED ${ARG_SOURCES})
  target_link_libraries(${name} PRIVATE sz3d::sdk)
  if(MSVC)
    target_compile_options(${name} PRIVATE /W4 /permissive- /utf-8 /EHsc /Zc:__cplusplus)
  endif()
  set_target_properties(${name} PROPERTIES
    OUTPUT_NAME "${name}"
    MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>"
    RUNTIME_OUTPUT_DIRECTORY "${SZ3D_OUTPUT_ROOT}/$<CONFIG>"
    PDB_OUTPUT_DIRECTORY "${SZ3D_OUTPUT_ROOT}/$<CONFIG>")
endfunction()
