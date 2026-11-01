// Sz3D C++ SDK 自测（CTest：sz3d_sdk_selftest）。覆盖设计 D15 表中 C++ SDK 一行的全部用例；任一失败时返回非 0。

#include <clocale>
#include <cstdio>
#include <cstring>
#include <string>
#include <string_view>

#include <sz3d/sdk.hpp>

SZ3D_DEFINE_PLUGIN("sz3d.selftest", "SDK 自测", "0.0.1")

namespace {

int g_failures = 0;
int g_checks = 0;

void check(bool ok, const char* expr, int line) {
  ++g_checks;
  if (!ok) {
    ++g_failures;
    std::printf("FAIL (line %d): %s\n", line, expr);
  }
}

#define CHECK(expr) check(static_cast<bool>(expr), #expr, __LINE__)

/// 无输入算子：输出 cancelled() 结果与 Method 的枚举索引。
class Probe final : public sz3d::Operator<Probe> {
public:
  static void define(sz3d::Spec<Probe>& s) {
    s.type("Probe").display("探针").category("自测");
    s.output_bool("Cancelled").output_int("MethodIndex").output_double("LeafSize").output_string("Untouched");
    s.param_double("LeafSize", &Probe::leaf_).default_value(5.0).range(0.001, 10000).step(0.5);
    s.param_enum("Method", &Probe::method_, {"Centroid", "First"}).default_value("Centroid");
  }
  void execute(sz3d::ExecContext& ctx) override {
    ctx.set_output("Cancelled", ctx.cancelled());
    ctx.set_output("MethodIndex", method_);
    ctx.set_output("LeafSize", leaf_);
  }

private:
  double leaf_ = 0;
  int method_ = 0;
};

/// 有一个必需输入的算子。
class OneInput final : public sz3d::Operator<OneInput> {
public:
  static void define(sz3d::Spec<OneInput>& s) {
    s.type("OneInput");
    s.input_double("Value");
    s.output_double("Value");
  }
  void execute(sz3d::ExecContext& ctx) override { ctx.set_output("Value", ctx.number("Value") * 2); }
};

/// 两个类型名相同的算子：只放进局部 Registry，用于重复名检查。
class DupA final : public sz3d::Operator<DupA> {
public:
  static void define(sz3d::Spec<DupA>& s) { s.type("Dup"); }
  void execute(sz3d::ExecContext&) override {}
};
class DupB final : public sz3d::Operator<DupB> {
public:
  static void define(sz3d::Spec<DupB>& s) { s.type("Dup"); }
  void execute(sz3d::ExecContext&) override {}
};

struct Dummy {
  int64_t i = 0;
  double d = 0;
  int e = 0;
};

bool contains(std::string_view text, std::string_view part) { return text.find(part) != std::string_view::npos; }

void test_json_escape() {
  using sz3d::detail::json_escape;
  CHECK(json_escape("a\"b") == "a\\\"b");
  CHECK(json_escape("a\\b") == "a\\\\b");
  CHECK(json_escape("a\nb") == "a\\u000ab");
  CHECK(json_escape(std::string_view("a\x01" "b", 3)) == "a\\u0001b");
  CHECK(json_escape("体素尺寸") == "体素尺寸");

  sz3d::detail::JsonWriter w;
  w.begin_object().key("k").string("中文\"").key("a").begin_array().integer(1).number(0.5).boolean(true).end_array().end_object();
  CHECK(w.str() == "{\"k\":\"中文\\\"\",\"a\":[1,0.5,true]}");
}

void test_parse() {
  using namespace sz3d::detail;
  const char* old = std::setlocale(LC_ALL, nullptr);
  const std::string saved = old ? old : "C";
  const bool german = std::setlocale(LC_ALL, "de-DE") != nullptr || std::setlocale(LC_ALL, "German") != nullptr;
  if (!german) std::printf("note: de-DE locale unavailable, parse_double tested under current locale\n");
  double d = 0;
  CHECK(parse_double("0.5", d) && d == 0.5);
  CHECK(parse_double(" 2.5e3 ", d) && d == 2500.0);
  CHECK(parse_double("-1e-6", d) && d == -1e-6);
  std::setlocale(LC_ALL, saved.c_str());

  CHECK(!parse_double("nan", d));
  CHECK(!parse_double("NaN", d));
  CHECK(!parse_double("inf", d));
  CHECK(!parse_double("-Infinity", d));
  CHECK(!parse_double("1e999", d));
  CHECK(!parse_double("1.5abc", d));
  CHECK(!parse_double("0,5", d));
  CHECK(!parse_double("", d));
  CHECK(!parse_double("   ", d));

  int64_t i = 0;
  CHECK(parse_int64(" -42 ", i) && i == -42);
  CHECK(!parse_int64("12x", i));
  CHECK(!parse_int64("1.5", i));
  CHECK(!parse_int64("99999999999999999999", i));

  bool b = false;
  CHECK(parse_bool("True", b) && b);
  CHECK(parse_bool("FALSE", b) && !b);
  CHECK(parse_bool(" 1 ", b) && b);
  CHECK(parse_bool("0", b) && !b);
  CHECK(!parse_bool("yes", b));
}

void test_spec_checks() {
  {
    sz3d::Spec<Dummy> s;
    s.type("Ok");
    s.param_double("LeafSize", &Dummy::d).default_value(5.0).range(0.001, 10000);
    CHECK(s.validate().empty());
  }
  {
    sz3d::Spec<Dummy> s;
    s.type("DupParam");
    s.param_int("A", &Dummy::i);
    s.param_int("A", &Dummy::i);
    CHECK(contains(s.validate(), "参数名重复"));
  }
  {
    sz3d::Spec<Dummy> s;
    s.type("OutOfRange");
    s.param_double("LeafSize", &Dummy::d).default_value(0.0).range(0.001, 10000);
    CHECK(contains(s.validate(), "默认值无效"));
  }
  {
    sz3d::Spec<Dummy> s;
    s.type("BadEnumDefault");
    s.param_enum("Method", &Dummy::e, {"Centroid", "First"}).default_value("Median");
    CHECK(contains(s.validate(), "默认值无效"));
  }
  {
    sz3d::Spec<Dummy> s;
    s.type("MinMax");
    s.param_double("V", &Dummy::d).range(10, 1);
    CHECK(contains(s.validate(), "min 大于 max"));
  }
  {
    sz3d::Spec<Dummy> s;
    s.type("BadName");
    s.param_int("1abc", &Dummy::i);
    CHECK(contains(s.validate(), "参数名不合法"));
  }
  {
    sz3d::Spec<Dummy> s;
    s.type("has space");
    CHECK(contains(s.validate(), "算子类型名不合法"));
  }
  {
    // int 参数的范围按整数输出（不是 6e+05）
    sz3d::Spec<Dummy> s;
    s.type("IntRange");
    s.param_int("TimeoutMs", &Dummy::i).default_value(10000).range(0, 600000).step(1);
    CHECK(s.validate().empty());
    sz3d::detail::JsonWriter w;
    s.write_json(w);
    CHECK(contains(w.str(), "\"min\":0,\"max\":600000,\"step\":1"));
  }
}

void test_registry_duplicate() {
  sz3d::Registry registry;
  registry.add<DupA>();
  registry.add<DupB>();
  bool threw = false;
  try {
    (void)registry.describe("x", "x", "1.0.0");
  } catch (const sz3d::Error& e) {
    threw = e.status() == SZ3D_E_INTERNAL && contains(e.what(), "算子类型名重复");
  }
  CHECK(threw);
}

void test_describe() {
  const char* json = sz3d_describe();
  CHECK(json != nullptr);
  if (json != nullptr) {
    const std::string_view j(json);
    CHECK(contains(j, "\"abiVersion\":1"));
    CHECK(contains(j, "\"pluginId\":\"sz3d.selftest\""));
    CHECK(contains(j, "\"typeName\":\"Probe\""));
    CHECK(contains(j, "\"kind\":\"double\",\"default\":\"5\",\"min\":0.001,\"max\":10000,\"step\":0.5"));
    CHECK(contains(j, "\"options\":[\"Centroid\",\"First\"]"));
  }
  CHECK(std::strcmp(sz3d_last_error(), "") == 0);
  CHECK(sz3d_abi_version() == SZ3D_ABI_VERSION);
}

void test_set_param() {
  sz3d_operator* op = nullptr;
  CHECK(sz3d_create("Probe", &op) == SZ3D_OK && op != nullptr);
  CHECK(sz3d_set_param(op, "LeafSize", "0") == SZ3D_E_INVALID_PARAM_VALUE);
  CHECK(std::strcmp(sz3d_last_error(), "LeafSize 超出范围 [0.001, 10000]：0") == 0);
  CHECK(sz3d_set_param(op, "LeafSize", "abc") == SZ3D_E_INVALID_PARAM_VALUE);
  CHECK(sz3d_set_param(op, "Nope", "1") == SZ3D_E_UNKNOWN_PARAM);
  CHECK(sz3d_set_param(nullptr, "LeafSize", "1") == SZ3D_E_INVALID_ARGUMENT);
  CHECK(sz3d_set_param(op, "LeafSize", nullptr) == SZ3D_E_INVALID_ARGUMENT);
  CHECK(sz3d_set_param(op, "LeafSize", "2.5") == SZ3D_OK);
  CHECK(std::strcmp(sz3d_last_error(), "") == 0);

  // enum：不区分 ASCII 大小写，成员存选项索引
  CHECK(sz3d_set_param(op, "Method", "first") == SZ3D_OK);
  CHECK(sz3d_execute(op, nullptr, 0, nullptr) == SZ3D_OK);
  sz3d_value v{};
  CHECK(sz3d_get_output(op, 1, &v) == SZ3D_OK && v.type == SZ3D_VALUE_INT && v.u.i64 == 1);
  CHECK(sz3d_get_output(op, 2, &v) == SZ3D_OK && v.type == SZ3D_VALUE_DOUBLE && v.u.f64 == 2.5);
  CHECK(sz3d_set_param(op, "Method", "centroid") == SZ3D_OK);
  CHECK(sz3d_execute(op, nullptr, 0, nullptr) == SZ3D_OK);
  CHECK(sz3d_get_output(op, 1, &v) == SZ3D_OK && v.type == SZ3D_VALUE_INT && v.u.i64 == 0);
  CHECK(sz3d_set_param(op, "Method", "bogus") == SZ3D_E_INVALID_PARAM_VALUE);
  CHECK(std::strcmp(sz3d_last_error(), "Method 不是有效选项（可选：Centroid/First）：bogus") == 0);

  // 未写的输出为 NONE；索引越界
  CHECK(sz3d_get_output(op, 3, &v) == SZ3D_OK && v.type == SZ3D_VALUE_NONE);
  CHECK(sz3d_get_output(op, 4, &v) == SZ3D_E_INVALID_ARGUMENT);
  CHECK(sz3d_get_output(op, 0, nullptr) == SZ3D_E_INVALID_ARGUMENT);
  sz3d_destroy(op);
  sz3d_destroy(nullptr);
}

void test_cancelled_and_execute() {
  sz3d_operator* op = nullptr;
  CHECK(sz3d_create("Probe", &op) == SZ3D_OK);
  sz3d_value v{};
  // sz3d_execute(op, NULL, 0, NULL) 对无输入算子成功；cancel_flag 为 NULL 时 cancelled() == false
  CHECK(sz3d_execute(op, nullptr, 0, nullptr) == SZ3D_OK);
  CHECK(sz3d_get_output(op, 0, &v) == SZ3D_OK && v.type == SZ3D_VALUE_BOOL && v.u.boolean == 0);
  int32_t flag = 0;
  CHECK(sz3d_execute(op, nullptr, 0, &flag) == SZ3D_OK);
  CHECK(sz3d_get_output(op, 0, &v) == SZ3D_OK && v.u.boolean == 0);
  flag = 1;
  CHECK(sz3d_execute(op, nullptr, 0, &flag) == SZ3D_OK);
  CHECK(sz3d_get_output(op, 0, &v) == SZ3D_OK && v.u.boolean == 1);
  // input_count 与声明不符
  sz3d_value one{};
  CHECK(sz3d_execute(op, &one, 1, nullptr) == SZ3D_E_INVALID_ARGUMENT);
  sz3d_destroy(op);

  CHECK(sz3d_create("OneInput", &op) == SZ3D_OK);
  CHECK(sz3d_execute(op, nullptr, 1, nullptr) == SZ3D_E_INVALID_ARGUMENT);
  CHECK(sz3d_execute(op, nullptr, 0, nullptr) == SZ3D_E_INVALID_ARGUMENT);
  sz3d_value in{};
  in.type = SZ3D_VALUE_NONE;
  CHECK(sz3d_execute(op, &in, 1, nullptr) == SZ3D_E_MISSING_INPUT);
  CHECK(sz3d_get_output(op, 0, &v) == SZ3D_OK && v.type == SZ3D_VALUE_NONE);
  in.type = SZ3D_VALUE_INT;
  in.u.i64 = 3;
  CHECK(sz3d_execute(op, &in, 1, nullptr) == SZ3D_E_INPUT_TYPE_MISMATCH);
  in.type = SZ3D_VALUE_DOUBLE;
  in.u.f64 = 1.25;
  CHECK(sz3d_execute(op, &in, 1, nullptr) == SZ3D_OK);
  CHECK(sz3d_get_output(op, 0, &v) == SZ3D_OK && v.type == SZ3D_VALUE_DOUBLE && v.u.f64 == 2.5);
  sz3d_destroy(op);
}

void test_last_error_read_only() {
  sz3d_operator* op = reinterpret_cast<sz3d_operator*>(static_cast<uintptr_t>(1));
  CHECK(sz3d_create("NoSuchType", &op) == SZ3D_E_UNKNOWN_TYPE);
  CHECK(op == nullptr);
  const std::string first = sz3d_last_error();
  const std::string second = sz3d_last_error();
  CHECK(!first.empty());
  CHECK(std::strcmp(first.c_str(), second.c_str()) == 0);
  CHECK(sz3d_abi_version() == SZ3D_ABI_VERSION);
  CHECK(std::strcmp(sz3d_last_error(), first.c_str()) == 0);
  CHECK(sz3d_create("Probe", &op) == SZ3D_OK);
  CHECK(std::strcmp(sz3d_last_error(), "") == 0);
  sz3d_destroy(op);
  CHECK(sz3d_create(nullptr, &op) == SZ3D_E_INVALID_ARGUMENT);
  CHECK(sz3d_create("Probe", nullptr) == SZ3D_E_INVALID_ARGUMENT);
}

}  // namespace

SZ3D_REGISTER_OPERATOR(Probe)
SZ3D_REGISTER_OPERATOR(OneInput)

int main() {
  test_json_escape();
  test_parse();
  test_spec_checks();
  test_registry_duplicate();
  test_describe();
  test_set_param();
  test_cancelled_and_execute();
  test_last_error_read_only();
  std::printf("%d checks, %d failures\n", g_checks, g_failures);
  return g_failures == 0 ? 0 : 1;
}
