cmake_minimum_required(VERSION 3.25)
project(Sz3D.Native.Algorithms LANGUAGES CXX)
enable_testing()                                   # 必须紧跟 project()、早于 add_subdirectory
add_subdirectory(../Sz3D.Native.Contract contract) # 契约的 add_test(sz3d_sdk_selftest) 因此被 CTest 收集
sz3d_add_operator_library(Sz3D.Native.Algorithms
  SOURCES src/Plugin.cpp src/VoxelDownsample.cpp src/PassThroughFilter.cpp
          src/ImageThreshold.cpp src/XyzFileReader.cpp)
sz3d_add_operator_library(Sz3D.Native.TestOperators SOURCES testops/TestOperators.cpp)
