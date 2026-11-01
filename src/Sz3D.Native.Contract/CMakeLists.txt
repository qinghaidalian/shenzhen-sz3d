cmake_minimum_required(VERSION 3.25)

# 单独作为顶层工程配置时（仅跑 SDK 自测），自行声明 project 并启用测试。
if(CMAKE_SOURCE_DIR STREQUAL CMAKE_CURRENT_SOURCE_DIR)
  project(Sz3D.Native.Contract LANGUAGES CXX)
  enable_testing()
endif()

# 头文件 SDK：INTERFACE 库 sz3d::sdk
add_library(sz3d_sdk INTERFACE)
add_library(sz3d::sdk ALIAS sz3d_sdk)
target_include_directories(sz3d_sdk INTERFACE "${CMAKE_CURRENT_SOURCE_DIR}/include")
target_compile_features(sz3d_sdk INTERFACE cxx_std_20)

include("${CMAKE_CURRENT_LIST_DIR}/cmake/Sz3DOperatorLibrary.cmake")

option(SZ3D_BUILD_SDK_TESTS "Build the Sz3D C++ SDK selftest (CTest)" ON)

if(SZ3D_BUILD_SDK_TESTS)
  add_executable(sz3d_sdk_selftest tests/sdk_selftest.cpp)
  target_link_libraries(sz3d_sdk_selftest PRIVATE sz3d::sdk)
  if(MSVC)
    target_compile_options(sz3d_sdk_selftest PRIVATE /W4 /permissive- /utf-8 /EHsc /Zc:__cplusplus)
  endif()
  add_test(NAME sz3d_sdk_selftest COMMAND sz3d_sdk_selftest)
endif()
