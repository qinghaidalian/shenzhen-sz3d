// 仅供宿主集成测试使用的 C++ 算子（Sz3D.Native.TestOperators.dll），不随产品发布。

#include <algorithm>
#include <chrono>
#include <cstdint>
#include <new>
#include <stdexcept>
#include <string>
#include <thread>

#include <sz3d/sdk.hpp>

SZ3D_DEFINE_PLUGIN("sz3d.native.testops", "Sz3D C++ 测试算子库", "1.0.0")

namespace {

/// 每种端口类型各一对输入/输出（输入均为可选，有数据就原样回显）；参数覆盖全部 6 种 kind，
/// 当前参数值以 "name=value;..." 写到 String 输出 ParamsDump。
class Echo final : public sz3d::Operator<Echo> {
public:
  static void define(sz3d::Spec<Echo>& s) {
    s.type("Echo").display("回显 (C++ 测试)").category("C++ 测试").description("原样回显每种端口类型的输入");
    s.input_point_cloud("PointCloud", true).input_image("Image", true).input_double("Double", true)
     .input_int("Int", true).input_bool("Bool", true).input_string("String", true);
    s.output_point_cloud("PointCloud").output_image("Image").output_double("Double")
     .output_int("Int").output_bool("Bool").output_string("String").output_string("ParamsDump");
    s.param_int("IntParam", &Echo::int_).display("整数").default_value(7).range(-1000, 1000).step(1);
    s.param_double("DoubleParam", &Echo::double_).display("小数").default_value(0.5).range(-1e6, 1e6).step(0.1).unit("mm");
    s.param_bool("BoolParam", &Echo::bool_).display("开关").default_value(true);
    s.param_string("StringParam", &Echo::string_).display("文本").default_value("hello");
    s.param_enum("EnumParam", &Echo::enum_, {"Alpha", "Beta", "Gamma"}).display("选项").default_value("Beta");
    s.param_file_path("FileParam", &Echo::file_).display("文件").default_value("").file_filter("所有文件 (*.*)|*.*");
  }

  void execute(sz3d::ExecContext& ctx) override {
    if (ctx.has_input("PointCloud")) {
      const auto& in = ctx.point_cloud("PointCloud");
      auto& out = ctx.output_point_cloud("PointCloud");
      out.x.assign(in.x().begin(), in.x().end());
      out.y.assign(in.y().begin(), in.y().end());
      out.z.assign(in.z().begin(), in.z().end());
      if (in.has_color()) {
        out.r.assign(in.r().begin(), in.r().end());
        out.g.assign(in.g().begin(), in.g().end());
        out.b.assign(in.b().begin(), in.b().end());
      }
      if (in.has_normals()) {
        out.nx.assign(in.nx().begin(), in.nx().end());
        out.ny.assign(in.ny().begin(), in.ny().end());
        out.nz.assign(in.nz().begin(), in.nz().end());
      }
    }
    if (ctx.has_input("Image")) {
      const auto& in = ctx.image("Image");
      auto& out = ctx.output_image("Image");
      out.resize(in.width, in.height, in.format);
      const auto row_bytes = static_cast<std::size_t>(out.stride());
      for (int32_t y = 0; y < in.height; ++y) std::copy_n(in.row(y), row_bytes, out.row(y));
    }
    if (ctx.has_input("Double")) ctx.set_output("Double", ctx.number("Double"));
    if (ctx.has_input("Int")) ctx.set_output("Int", ctx.integer("Int"));
    if (ctx.has_input("Bool")) ctx.set_output("Bool", ctx.boolean("Bool"));
    if (ctx.has_input("String")) ctx.set_output("String", ctx.text("String"));

    static constexpr const char* enum_names[] = {"Alpha", "Beta", "Gamma"};
    std::string dump;
    dump += "IntParam=" + sz3d::detail::format_int64(int_) + ";";
    dump += "DoubleParam=" + sz3d::detail::format_double(double_) + ";";
    dump += std::string("BoolParam=") + (bool_ ? "True" : "False") + ";";
    dump += "StringParam=" + string_ + ";";
    dump += std::string("EnumParam=") + enum_names[enum_] + ";";
    dump += "FileParam=" + file_;
    ctx.set_output("ParamsDump", std::move(dump));
  }

private:
  int64_t int_ = 0;
  double double_ = 0;
  bool bool_ = false;
  std::string string_;
  int enum_ = 0;
  std::string file_;
};

/// 按 Mode 抛出不同种类的异常，用于验证宿主的错误映射与进程存活。
class Throw final : public sz3d::Operator<Throw> {
public:
  static void define(sz3d::Spec<Throw>& s) {
    s.type("Throw").display("抛出异常 (C++ 测试)").category("C++ 测试").description("按模式抛出异常");
    s.output_bool("Done");
    s.param_enum("Mode", &Throw::mode_, {"StdException", "Sz3dError", "Unknown", "BadAlloc"})
     .display("模式").default_value("StdException");
  }

  void execute(sz3d::ExecContext&) override {
    switch (mode_) {
      case 0: throw std::runtime_error("boom");
      case 1: throw sz3d::Error(1000, "自定义错误码 1000");
      case 2: throw 42;  // 非 std::exception 的未知异常
      default: throw std::bad_alloc();
    }
  }

private:
  int mode_ = 0;
};

/// 每 10 ms 检查一次取消，直到 TimeoutMs 到期；到期后输出 Completed = true。
class WaitForCancel final : public sz3d::Operator<WaitForCancel> {
public:
  static void define(sz3d::Spec<WaitForCancel>& s) {
    s.type("WaitForCancel").display("等待取消 (C++ 测试)").category("C++ 测试").description("循环等待直到被取消或超时");
    s.output_bool("Completed");
    s.param_int("TimeoutMs", &WaitForCancel::timeout_ms_).display("超时 (ms)").default_value(10000).range(0, 600000).step(1);
  }

  void execute(sz3d::ExecContext& ctx) override {
    const auto deadline = std::chrono::steady_clock::now() + std::chrono::milliseconds(timeout_ms_);
    while (std::chrono::steady_clock::now() < deadline) {
      ctx.throw_if_cancelled();
      std::this_thread::sleep_for(std::chrono::milliseconds(10));
    }
    ctx.throw_if_cancelled();
    ctx.set_output("Completed", true);
  }

private:
  int64_t timeout_ms_ = 0;
};

}  // namespace

SZ3D_REGISTER_OPERATOR(Echo)
SZ3D_REGISTER_OPERATOR(Throw)
SZ3D_REGISTER_OPERATOR(WaitForCancel)
