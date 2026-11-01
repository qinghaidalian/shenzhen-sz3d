# C++ 算子开发指南

> 适用对象：要用 C++ 给 Sz3D 写算子的开发者。
> 读完这篇，你应该能新建一个算子、让它的参数出现在 WPF 属性面板里、构建并调试它。
> 设计细节见 `.agents/tasks/cpp-operator-sdk/design.md`，执行流程总览见 [算子调用流程.md §7](算子调用流程.md#7-c-算子)。

---

## 1. 工程布局

```
src/
  Sz3D.Native.Contract/             # C++ 算子契约：头文件 SDK（CMake INTERFACE 库 sz3d::sdk），只依赖标准库
    CMakeLists.txt
    cmake/Sz3DOperatorLibrary.cmake # sz3d_add_operator_library() 辅助函数
    include/sz3d/abi.h              # 纯 C ABI（唯一的跨语言契约，ABI 版本 1）
    include/sz3d/sdk.hpp            # 总头文件：算子源文件只需 #include <sz3d/sdk.hpp>
    include/sz3d/operator.hpp       # Operator<D>、Spec<D>、ParamBuilder、ExecContext
    include/sz3d/types.hpp          # PointCloudView/Buffer、ImageView/Buffer、ImageFormat
    include/sz3d/status.hpp         # sz3d::Error / sz3d::Cancelled
    include/sz3d/registry.hpp       # SZ3D_REGISTER_OPERATOR
    include/sz3d/plugin.hpp         # SZ3D_DEFINE_PLUGIN（生成全部 extern "C" 导出）
    include/sz3d/utf8.hpp           # utf8_path()：中文路径
    include/sz3d/detail/...         # JSON 写出、与区域无关的数值解析
    tests/sdk_selftest.cpp          # CTest 自测
  Sz3D.Native.Algorithms/           # 示例 C++ 算子库（CMake 顶层工程）
    CMakeLists.txt
    CMakePresets.json               # x64-debug / x64-release（VS“打开文件夹”用）
    src/Plugin.cpp                  # SZ3D_DEFINE_PLUGIN(...)，全库唯一
    src/VoxelDownsample.hpp/.cpp    # 体素降采样 (C++)
    src/PassThroughFilter.hpp/.cpp  # 直通滤波 (C++)
    src/ImageThreshold.hpp/.cpp     # 图像二值化 (C++)
    src/XyzFileReader.hpp/.cpp      # 读取 XYZ 点云 (C++)
    testops/TestOperators.cpp       # Sz3D.Native.TestOperators.dll，仅供测试，不随应用发布
  Sz3D.Plugins.Native/              # C# 桥接插件：加载 DLL、把算子注册成普通节点
    build/Sz3D.Native.props         # 路径与开关属性
    build/Sz3D.Native.targets       # dotnet build 时调用 CMake 并复制 DLL
artifacts/native/                   # CMake 构建目录（build/）与产物（bin/<Config>/），已在 .gitignore 中
```

C++ 工程不在 `Sz3D.sln` 里。`dotnet build Sz3D.sln` 构建桥接项目时会自动调用 CMake（见 §8）。

---

## 2. 五分钟上手

### 2.1 一个完整的算子

下面就是仓库里的 `src/Sz3D.Native.Algorithms/src/VoxelDownsample.hpp`。算子作者只写算子类和一行注册宏，不需要手写任何 `extern "C"` 函数。

```cpp
// VoxelDownsample.hpp
#pragma once
#include <sz3d/sdk.hpp>

/// 体素降采样：按立方体体素合并点云。
class VoxelDownsample final : public sz3d::Operator<VoxelDownsample> {
public:
  static void define(sz3d::Spec<VoxelDownsample>& s) {
    s.type("VoxelDownsample").display("体素降采样 (C++)").category("C++ 算子")
     .description("按立方体体素合并点云，降低点数").version("1.0.0");
    s.input_point_cloud("PointCloud");
    s.output_point_cloud("PointCloud");
    s.param_double("LeafSize", &VoxelDownsample::leaf_size_).display("体素尺寸")
     .default_value(5.0).range(0.001, 10000).step(0.5).unit("mm").group("基本")
     .description("体素立方体边长");
    s.param_enum("Method", &VoxelDownsample::method_, {"Centroid", "First"})
     .display("方法").default_value("Centroid").group("基本").description("体素内代表点的取法");
    s.param_bool("KeepColor", &VoxelDownsample::keep_color_).display("保留颜色")
     .default_value(true).group("高级");
  }

  void execute(sz3d::ExecContext& ctx) override;

private:
  double leaf_size_ = 0;
  int method_ = 0;
  bool keep_color_ = false;  // 初值由 Spec 默认值覆盖
};
```

```cpp
// VoxelDownsample.cpp
#include "VoxelDownsample.hpp"

void VoxelDownsample::execute(sz3d::ExecContext& ctx) {
  const auto& in = ctx.point_cloud("PointCloud");     // 缺失时 SDK 抛 SZ3D_E_MISSING_INPUT
  auto& out = ctx.output_point_cloud("PointCloud");   // 已 clear，保留容量
  for (std::size_t i = 0; i < in.size(); ++i) {
    if (i % 65536 == 0) ctx.throw_if_cancelled();     // 协作式取消
    // ... 算法 ...
  }
}

SZ3D_REGISTER_OPERATOR(VoxelDownsample)               // .cpp 末尾，每个算子一行
```

```cpp
// Plugin.cpp（全库唯一）
#include <sz3d/sdk.hpp>
SZ3D_DEFINE_PLUGIN("sz3d.native.algorithms", "Sz3D C++ 示例算子库", "1.0.0")
```

画布上的 TypeId 是 `"{pluginId}:{typeName}"`，例如 `sz3d.native.algorithms:VoxelDownsample`。它会写进 `.sz3d` 工程文件，所以**发布后不要再改 pluginId 和 typeName**。

### 2.2 往示例库里加一个新算子

1. 在 `src/Sz3D.Native.Algorithms/src/` 新建 `MyOperator.hpp` 和 `MyOperator.cpp`（写法同上，`.cpp` 末尾加 `SZ3D_REGISTER_OPERATOR(MyOperator)`）。
2. 把 `.cpp` 加进 `src/Sz3D.Native.Algorithms/CMakeLists.txt` 的源文件列表：

   ```cmake
   sz3d_add_operator_library(Sz3D.Native.Algorithms
     SOURCES src/Plugin.cpp src/VoxelDownsample.cpp src/PassThroughFilter.cpp
             src/ImageThreshold.cpp src/XyzFileReader.cpp
             src/MyOperator.cpp)
   ```

3. `dotnet build Sz3D.sln`。VS 生成器的 ZERO_CHECK 会因 CMakeLists 改动自动重新配置，不需要手动删构建目录。
4. 启动应用，新算子出现在算子列表的对应分类里（`category(...)` 决定分类）。

注意：算子 `.cpp` 必须直接编进 DLL。`sz3d_add_operator_library()` 只接受源文件列表，不要先打成静态库再链接，否则注册对象可能被链接器裁掉，算子会“消失”。

### 2.3 新建一个独立的 DLL

如果想要一个独立的 DLL（例如 `Sz3D.Native.MyLib.dll`）：

1. 在 `src/Sz3D.Native.Algorithms/CMakeLists.txt` 里再加一行 `sz3d_add_operator_library(Sz3D.Native.MyLib SOURCES ...)`。新库要有自己的 `Plugin.cpp`（`SZ3D_DEFINE_PLUGIN`），pluginId 不能与已有库重复。
2. 文件名必须匹配 `Sz3D.Native.*.dll`，桥接只加载这个模式的文件。
3. `build/Sz3D.Native.targets` 的 `Sz3DIncludeNativeBinaries` 会按通配符自动复制所有 `Sz3D.Native.*.dll`（Debug 下连同 `.pdb`）到 `plugins\native\`，只排除测试库 `Sz3D.Native.TestOperators`。新 DLL 不需要再改 targets 文件。

---

## 3. 参数自描述与 WPF 编辑控件

### 3.1 C++ 侧 API

`Spec<D>` 上的参数方法都返回 `ParamBuilder`，可以链式设置元数据：

| 方法 | 成员类型 | kind |
|---|---|---|
| `param_int(name, &D::m)` | `int64_t` | `int` |
| `param_double(name, &D::m)` | `double` | `double` |
| `param_bool(name, &D::m)` | `bool` | `bool` |
| `param_string(name, &D::m)` | `std::string` | `string` |
| `param_enum(name, &D::m, {"A", "B"})` | `int`（存选项索引） | `enum` |
| `param_file_path(name, &D::m)` | `std::string` | `filePath` |

元数据方法：`display`（面板标签）、`description`（悬停提示）、`group`（分组标题）、`unit`（显示在标签后，如“体素尺寸 (mm)”）、`default_value`、`range(min, max)`、`step`、`file_filter`（只对 filePath 有效，WPF 过滤器语法，如 `"点云文本 (*.xyz;*.txt)|*.xyz;*.txt|所有文件 (*.*)|*.*"`）。

SDK 负责解析、校验、赋值：

- 名称必须匹配 `[A-Za-z_][A-Za-z0-9_]{0,63}`，节点内唯一。它就是 `.sz3d` 里 `Parameters` 的键。
- 数值解析与系统区域无关（`std::from_chars`），拒绝 NaN/Inf 和尾随字符。
- enum 不区分 ASCII 大小写匹配选项，成员存索引。
- 构建期检查（名称重复、默认值越界、enum 默认值不在选项内、min > max）失败时，`sz3d_describe` 返回 NULL，宿主记 error 并跳过整个 DLL。第一次运行就能发现问题。
- 参数之间的约束（如 Min ≤ Max）描述符表达不了，在 `execute` 里检查并 `throw sz3d::Error(SZ3D_E_INVALID_PARAM_VALUE, "Min 不能大于 Max")`。

### 3.2 kind 与 WPF 编辑控件的对应

C++ 参数和 C# 参数走同一套 `ParameterDescriptor` → `ParameterViewModel.EditorKind` → 编辑模板：

| kind | 条件 | WPF 编辑控件（`EditorKind`） |
|---|---|---|
| `string` | — | 文本框（`Text`） |
| `int` / `double` | 同时设置了 min 和 max | 文本框 + 滑条（`NumericRange`）；滑条值按 step 量化并限制在范围内 |
| `int` / `double` | 没有完整范围 | 文本框（`Text`） |
| `bool` | — | 复选框（`Bool`） |
| `enum` | — | 下拉框（`Enum`） |
| `filePath` | — | 文本框 + “…”浏览按钮（`FilePath`），打开文件对话框使用 `file_filter` |

非法输入（例如在“体素尺寸”里输入 `0`）会保留原值，日志面板记一条 warning：

```
参数「VoxelDownsample.LeafSize」输入值「0」无法设置为 Double，已保留原值：超出范围 [0.001, 10000]
```

C# 侧先按描述符预校验（`ParameterValueCodec`），立即给出反馈；执行前再把变化过的值通过 `sz3d_set_param` 推送给原生实例（首次执行推送全部参数，之后只推送改动项）。参数值在 ABI 上一律是 UTF-8 字符串，和 `.sz3d` 的 `NodeDto.Parameters`（名称 → 字符串）同构，工程文件格式没有变化。

### 3.3 C# 算子如何得到同样的编辑器

C# 算子继续用 `[NodeParameter]`。无参用法的行为不变；需要更好的编辑器时，加上可选的命名属性：

```csharp
[NodeType(Category = "点云处理 3D", Name = "我的滤波")]
public sealed class MyFilterNode : NodeBase
{
    [NodeParameter(DisplayName = "半径", Unit = "mm", Minimum = 0.1, Maximum = 100, Step = 0.1,
                   Group = "基本", Description = "邻域搜索半径")]
    public double Radius { get; set; } = 5;          // → NumericRange（文本框 + 滑条）

    [NodeParameter(DisplayName = "模型文件", IsFilePath = true, FileFilter = "ONNX 模型 (*.onnx)|*.onnx")]
    public string ModelPath { get; set; } = "";      // → FilePath（带“…”按钮）

    [NodeParameter] public bool Enabled { get; set; } = true;   // → Bool（复选框）
    [NodeParameter] public MyMode Mode { get; set; }            // 枚举 → Enum（下拉框）
}
```

| 属性 | 作用 |
|---|---|
| `DisplayName` | 面板标签，缺省为属性名 |
| `Description` | 悬停提示 |
| `Group` | 分组标题 |
| `Unit` | 标签后的单位 |
| `Minimum` / `Maximum` / `Step` | `double`，缺省 `double.NaN` 表示未设置；min 和 max 都设置时数值参数显示滑条，并在设值时做范围检查 |
| `IsFilePath` | `string` 参数显示为文件路径编辑器 |
| `FileFilter` | 浏览对话框的过滤器，仅 `IsFilePath = true` 时有效 |

---

## 4. 端口与数据类型

| 描述符端口类型 | C# 端口类型 | C++ 读取 | C++ 写出 | 输入（C# → C++） | 输出（C++ → C#） |
|---|---|---|---|---|---|
| `PointCloud` | `PointCloud` | `ctx.point_cloud(port)` → `PointCloudView` | `ctx.output_point_cloud(port)` → `PointCloudBuffer` | 零拷贝：固定托管数组直接传指针 | 拷贝一次，构造新的不可变 `PointCloud` |
| `Image` | `byte[]`（编码的 PNG/JPG/BMP） | `ctx.image(port)` → `ImageView` | `ctx.output_image(port).resize(w, h, fmt)` | 解码为 `Mat`，传像素指针 | 编码为 PNG `byte[]` |
| `Double` / `Int` / `Bool` / `String` | `double` / `int` / `bool` / `string` | `number` / `integer` / `boolean` / `text` | `ctx.set_output(port, value)` | 直接赋值 | 直接读取；Int 超出 `int` 范围时报错 |

- 点云是 SOA 布局：`x()`/`y()`/`z()` 返回 `std::span<const float>`；颜色 `r/g/b`、法向 `nx/ny/nz` 是可选组，用 `has_color()`/`has_normals()` 判断。宿主保证每组三个数组要么都有、要么都没有。
- 图像只支持 8 位 1/3/4 通道（`GRAY8` / `BGR8` / `BGRA8`），其他格式在执行时报“C++ 算子仅支持 8 位 1/3/4 通道图像（实际：…）”。
- 输入端口默认必需；`input_xxx(name, true)` 声明为可选，用 `ctx.has_input(port)` 判断是否有数据。
- 执行开始时所有输出都标记为“无”，只有写过的端口才会输出；没写的输出在 C# 侧是 `null`。

---

## 5. ABI 与内存所有权

原则是**谁分配谁释放，任何内存都不跨边界释放**，所以 DLL 和宿主各用自己的 CRT 不会出问题。DLL 静态链接 CRT（`/MT`），不需要额外安装 VC++ 运行库，只支持 x64。

| 对象 | 分配方 | 有效期 | 释放方 |
|---|---|---|---|
| `sz3d_describe()` 返回的 JSON | DLL | DLL 生命周期 | DLL |
| `sz3d_last_error()` 返回的字符串 | DLL（`thread_local`） | 同一线程下一次调用其他 `sz3d_*` 为止 | DLL |
| `sz3d_operator*` 实例 | `sz3d_create` | 到 `sz3d_destroy` | 宿主调用 `sz3d_destroy`，恰好一次 |
| 入参字符串、输入数组和点云/图像缓冲 | 宿主 | 仅在本次调用期间 | 宿主；**DLL 不得在返回后持有指针** |
| `sz3d_get_output` 返回的数据 | DLL（实例内复用的缓冲） | 到该实例下一次 `execute` 或 `destroy` | DLL；宿主立即拷贝 |

对算子作者来说，这意味着：不要把 `PointCloudView`/`ImageView` 存进成员变量留到下次执行；输出写进 `ctx.output_xxx(...)` 返回的缓冲即可，SDK 管理它们的生命周期。

---

## 6. 错误与取消

### 6.1 错误

在 `execute` 里直接抛异常即可，SDK 生成的导出会把异常转换成错误码加错误信息，**C++ 异常不会跨越 ABI 边界**：

| C++ 抛出 | 状态 | 日志中的消息 |
|---|---|---|
| `sz3d::Error(code, "msg")` | `code`（如 `SZ3D_E_INVALID_PARAM_VALUE`，也可以是自定义码） | `[SZ3D_E_INVALID_PARAM_VALUE] msg`；自定义码显示为 `[SZ3D_STATUS_1000] msg` |
| `sz3d::Cancelled`（`throw_if_cancelled()`） | `SZ3D_E_CANCELLED` | C# 侧转为 `OperationCanceledException` |
| `std::bad_alloc` | `SZ3D_E_OUT_OF_MEMORY` | `[SZ3D_E_OUT_OF_MEMORY] 内存不足` |
| 其他 `std::exception` | `SZ3D_E_EXECUTION_FAILED` | `[SZ3D_E_EXECUTION_FAILED] {what()}` |
| 非 `std::exception`（如 `throw 42;`） | `SZ3D_E_INTERNAL` | `[SZ3D_E_INTERNAL] 未知 C++ 异常` |

执行失败时节点状态变为 Error，日志面板记一条 error，例如 `直通滤波 (C++) 执行失败: [SZ3D_E_INVALID_PARAM_VALUE] Min 不能大于 Max`，与 C# 节点失败时的行为一致。

### 6.2 线程与取消

- 原生调用在线程池线程上执行（`Task.Run`），UI 在计算期间不会卡住；运行期间再次点击“运行”或新建/打开工程会提示“正在运行，请等待本次运行结束”。
- 同一个算子实例的调用由宿主串行化；不同实例可能在不同线程上并发执行。**算子不要使用可变的全局或 static 状态。**
- 长循环里定期调用 `ctx.throw_if_cancelled()`（或查询 `ctx.cancelled()`），示例算子每 65536 个点检查一次。

---

## 7. DLL 位置与命名

- 命名约定：`Sz3D.Native.*.dll`。同目录里的其他 DLL（例如以后的第三方依赖）不会被探测加载。
- CMake 产物：`artifacts\native\bin\<Debug|Release>\`。
- 构建后复制到 WPF 输出目录的 `plugins\native\`（Debug 时连同 `.pdb`），例如 `src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\plugins\native\Sz3D.Native.Algorithms.dll`。`dotnet publish` 同样会带上。
- 启动时只扫描 `plugins\native\` 顶层。每个 DLL 加载成功时日志面板有一条 info，例如“C++ 算子库 sz3d.native.algorithms 1.0.0 已加载，算子数量=4（Sz3D.Native.Algorithms.dll）”；加载失败、ABI 不符或描述符无效时记 error 并跳过该文件，不影响启动和其他算子。
- `Sz3D.Native.TestOperators.dll` 只复制到 `tests\Sz3D.Plugins.Native.Tests\bin\...\native-testops\`，不会进入应用。

---

## 8. 构建

### 8.1 命令

```powershell
cd d:\kiro\Sz3D
dotnet build Sz3D.sln                      # 自动 CMake 配置 + 构建 C++，复制 DLL
dotnet test Sz3D.sln --no-build            # 含原生集成测试
& "C:\Program Files\CMake\bin\ctest.exe" -C Debug --test-dir artifacts\native\build --no-tests=error --output-on-failure   # SDK 自测
```

构建前先关闭正在运行的应用，否则 `plugins\native\` 里的 DLL 被锁住，复制会失败（MSB3027）。

### 8.2 开关（都可以用 `/p:` 覆盖）

| 属性 | 默认值 | 说明 |
|---|---|---|
| `Sz3DSkipNativeBuild` | `false` | `true` 时不调用 CMake；`artifacts\native\bin\<Config>\` 里已有的 DLL 照样复制 |
| `Sz3DNativeBuildErrorsAsWarnings` | `false` | `true` 时 C++ 编译失败只报警告（退出码 0） |
| `Sz3DCMakeExe` | `%ProgramFiles%\CMake\bin\cmake.exe`，不存在时用 PATH 上的 `cmake` | CMake 路径 |
| `Sz3DCMakeGenerator` | 空（CMake 自动选择本机 VS，本机为 Visual Studio 18 2026） | 例如 `Ninja`；VS 生成器自动加 `-A x64` |
| `Sz3DNativeConfig` | `Debug` 配置时为 `Debug`，否则 `Release` | C++ 构建配置 |
| `Sz3DNativeSourceDir` | `src\Sz3D.Native.Algorithms\` | CMake 源目录 |
| `Sz3DNativeBuildDir` | `artifacts\native\build\` | CMake 构建目录 |
| `Sz3DNativeBinRoot` | `artifacts\native\bin\` | 产物根目录 |

### 8.3 诊断代码

| 代码 | 级别 | 含义 |
|---|---|---|
| `SZ3D001` | 警告 | 找不到 CMake，已跳过 C++ 构建；应用可以运行，但没有 C++ 算子 |
| `SZ3D002` | 警告 | CMake 配置失败（多半是没装 MSVC C++ 工具集），已跳过；残留缓存会被清理，下次构建重试 |
| `SZ3D003` | 错误（`Sz3DNativeBuildErrorsAsWarnings=true` 时为警告） | C++ 编译失败。原始 MSVC 错误（如 `error C2065`）会同时出现，在 VS 里可以点击定位 |

### 8.4 TreatWarningsAsErrors

- `dotnet build Sz3D.sln /p:TreatWarningsAsErrors=true`（构建指南里的静态分析命令）只影响 C# 编译器警告，**不会**提升 `SZ3D001`/`SZ3D002`/`SZ3D003`。本机实测：CMake 不存在时仍是退出码 0、`1 个警告`、`0 个错误`。
- MSBuild 级的 `dotnet build Sz3D.sln -warnaserror` 会把所有 MSBuild 警告（包括 `SZ3D001`/`SZ3D002`）提升为错误，这是该开关的预期语义。使用它时，请装好 CMake 和 MSVC C++ 工具集，或者加 `/p:Sz3DSkipNativeBuild=true`。

### 8.5 只开发 C++

也可以在 Visual Studio 里“打开文件夹”`src\Sz3D.Native.Algorithms`，用 `CMakePresets.json` 的 `x64-debug` / `x64-release` 单独构建和运行 CTest。预设使用与 `dotnet build` 相同的构建目录 `artifacts\native\build` 和产物目录 `artifacts\native\bin\<Config>\`。产物不会自动进入应用的 `plugins\native\`，之后跑一次 `dotnet build Sz3D.sln`（可加 `/p:Sz3DSkipNativeBuild=true`）完成复制。

---

## 9. 调试

1. 在 Visual Studio 中把 `Sz3D.Presentation.WPF` 设为启动项目。
2. 项目属性 → 调试 → 勾选“启用本机代码调试”（等价于 `launchSettings.json` 中 `"nativeDebugging": true`）。
3. 用 Debug 配置构建。Debug 版的 DLL 和 PDB 都在 `plugins\native\`，在 `.cpp` 里下的断点可以直接命中。
4. 也可以先启动 `src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\Sz3D.Presentation.WPF.exe`，再用“附加到进程”，代码类型选“本机”和“托管”。

不经过 UI 调试算子时，可以参考 `tests\Sz3D.Plugins.Native.Tests\Integration\AlgorithmsLibraryTests.cs`：它用 `NativeOperatorProvider` 加载真实 DLL、设参、执行并检查输出。

---

## 10. 已知限制

- **硬崩溃无法防护**：访问冲突、栈溢出这类错误不是 C++ 异常，会让整个 WPF 进程退出。请用 `std::span`、边界检查和测试降低风险。进程外隔离执行留作后续。
- **不支持热重载**：DLL 加载后在进程生命周期内不卸载，修改 C++ 后需要重启应用；“重新扫描插件”对 C++ 算子无效。
- **只支持 x64、8 位图像**：没有 16 位或深度图输入，C++ 侧也没有 OpenCV/PCL 依赖。
- **既有问题，本次不修**：`TcpCameraNode` 在非模拟模式下于 `ConfigureAwait(false)` 之后在线程池线程调用 `ctx.SetOutput`，而执行上下文的存储只应在 UI 线程访问。运行期间的重入防护保证这段时间不会有第二次运行并发访问存储。C++ 节点不受影响：它的 `SetOutput` 总是回到调用方（UI）线程执行。
