# 设计评审（第四轮）：C++ 算子 SDK 与统一参数面板（design.md v4）

评审对象：`.agents/tasks/cpp-operator-sdk/design.md` v4
评审方式：先逐条核对第三轮 8 条意见是否落实，再通读全文找新问题，涉及现有代码的说法回到仓库源码核实。

**结论：APPROVED**（HIGH 0 / MEDIUM 0 / NIT 3）

v4 落实了第三轮全部 8 条意见，没有引入新的 HIGH 或 MEDIUM 问题。下面 3 条 NIT 交给实现者顺手处理，不阻塞。

---

## 第三轮意见的落实情况

| # | 级别 | 状态 | 核对结果 |
|---|---|---|---|
| 1 | MEDIUM | **已解决** | D5 用 8 个导出的逐项表替换了原来那句“每个导出”。`sz3d_abi_version` / `sz3d_last_error` 是 `noexcept`，不清空、不用 try；`sz3d_describe` 失败返回 NULL；4 个返回状态码的导出走 catch 链；`sz3d_destroy` 是 `noexcept` 并用 `try/catch(...)`。另外把 `set_last_error` 定为 `noexcept`（内部吞掉 `bad_alloc`）。D2.2 的注释、D3 的有效期说明（“除 `sz3d_last_error`、`sz3d_abi_version` 以外”）、FR-1.5 三处一致。D15 的 CTest 加了用例：失败后连续读两次，中间夹一次 `abi_version` 再读第三次，结果都相同；成功调用后读到空串。 |
| 2 | MEDIUM | **已解决** | (a) D4.2 新增按组判定规则、错误文案和“只在整组有效时才 pin”，并写明这个不变量由宿主 marshaller 负责；D10.3 有对应的一行，并注明 `sz3d_execute` 不会被调用。(b) D10.3 新增“输出校验规则”块，覆盖图像（宽高、format、data、stride、乘积溢出，统一用 long 计算）、点云、字符串（有界扫描）、Bool、Int、类型一致性，并规定这些检查要在 `Mat.FromPixelData` / `ImEncode` / `PtrToStringUTF8` 之前完成；`{具体原因}` 的文案已固定。D15 加了只设 R、只设 NX（这两种情况 Execute 调用 0 次），以及 8 种非法输出的参数化用例。 |
| 3 | NIT | **已解决** | D6 的“**取消**”已拆成独立条目。 |
| 4 | NIT | **已解决** | D6 改为“除 `TcpCameraNode` 非模拟模式外都同步执行”，并引用 L64、L67（已核实，见下文）。 |
| 5 | NIT | **已解决** | D11 给出 `Lazy<(Operators, Diagnostics)>` 和 `Lazy<Groups>`，两者都用 `ExecutionAndPublication`，并说明 `BuildGroups` 不会造成 Lazy 递归；D15 加了 `Parallel.For` 并发首次访问的用例。 |
| 6 | NIT | **已解决** | D11 的测试隔离约束第 2、3 条规定：测试专用的 `NodeBase` 子类不加 `[NodeType]`；“反射算子优先”的用例改用真实插件程序集里的 `GaussianBlurNode`。WPF.Tests 通过 WPF 项目间接引用 `Sz3D.Plugins.Algorithms`，SDK 默认会传递项目引用，可以编译。 |
| 7 | NIT | **已解决** | D15 写明同时标 `[Property(MaxTest = 200)]` 和 `[Trait("Category", "Property")]`。 |
| 8 | NIT | **已解决** | D9.2 写死了 `ShowGroupHeader` 的声明（`internal set => Set(ref …)`）。 |

上一轮“未核实”的两项（`dotnet publish` 是否带上原生 DLL、`TreatWarningsAsErrors` 下的表现）已写进 D15 的手工验收，并给出固定的回退或文档化方案，处理得当。

---

## 新发现

### 1. [NIT] D6 / D10.2 关于“`UiContext` store 只能在 UI 线程访问”的论证，与 `TcpCameraNode` 的现有行为不符，但设计没有说明

**位置**：D6“执行线程”条目，D10.2 末段。

**问题**：设计要求原生节点的 `await` 不用 `ConfigureAwait(false)`，理由是“`UiContext` 的 store 是普通 `Dictionary`，只能在 UI 线程访问”。这条规则本身正确。但 `TcpCameraNode`（`SimMode = false`）在 `await …ConfigureAwait(false)` 之后，会在线程池线程上调用 `ctx.SetOutput("PointCloud", cloud)`（`TcpCameraNode.cs` L64–L70），这是现有代码里已经违反该规则的地方。D6 已经承认 TCP 相机是异步来源，但没有说它的 `SetOutput` 不在 UI 线程上执行。实现者读到这里，可能误以为“现有代码都遵守这条规则”，或者顺手去改 `TcpCameraNode`。按 R5 和 D17，`TcpCameraNode` 属于不触碰的现有 C# 算子源码。

**修复**：在 R5“修复已有问题”一条后面补一句：“`TcpCameraNode` 非模拟模式下在 `ConfigureAwait(false)` 之后于线程池调用 `ctx.SetOutput`，属于既有问题，本次不修；`_isRunning` 防护保证该期间不会有第二次运行并发访问 store。”

### 2. [NIT] D10.2 的 `catch { …; throw; }` 是裸 catch，需在代码中注明不记日志的理由

**位置**：D10.2 步骤 1–4 的代码块。

**问题**：编码规范要求“捕获异常时必须记录日志”。设计在正文里解释了不记日志的原因（日志由 `NodeEditorViewModel` 统一记录，并且会原样 `throw;`），因此行为没有问题。但如果代码里只有一个裸 `catch`，代码评审或分析器很容易把它当成违规。

**修复**：实现时写成 `catch (Exception) { /* 只清理同名输入残留；日志由 NodeEditorViewModel 的失败路径统一记录 */ foreach (…) …; throw; }`，把理由写进代码注释。

### 3. [NIT] D10.3 的输出校验没有覆盖“有颜色组时 count 为 0”与“count == 0 时 x/y/z 为 NULL”的拷贝路径

**位置**：D10.3“输出校验规则”的点云部分，以及 D4 表中输出列 `new ReadOnlySpan<float>(ptr, n).ToArray()`。

**问题**：规则只要求 `count > 0` 时 x/y/z 非 NULL。`count == 0` 时指针可能为 NULL，`new ReadOnlySpan<float>(null, 0)` 是合法的，结果是空数组，所以不会出错。但设计没有写明 `count == 0` 时颜色和法向组按“无”处理，还是按“空数组”处理。这会影响下游判断 `PointCloud.R is null`。

**修复**：在点云规则末尾加一句：“`count == 0` 时直接构造 `X/Y/Z` 为空数组、`R/G/B/NX/NY/NZ` 为 null 的 `PointCloud`，不读取任何指针。”

---

## 已核实的假设

- **`NodeLibrary.cs`**：L29 为 `_operators ??= ScanPlugins()`，L46 的 `Assembly.LoadFrom` 用了裸 catch，L51 扫描 `AppDomain.CurrentDomain.GetAssemblies()`，L55–56 依次是 `ReflectionTypeLoadException` 和裸 `catch { continue; }`，L65 的 TypeId 为 `$"{asm.GetName().Name}:{type.Name}"`。这些都与 D11 的描述一致。
- **`GaussianBlurNode`** 位于 `src/Sz3D.Plugins.Algorithms/Image2D/ImageProcessingNodes.cs`，带 `[NodeType(Category = "图像处理 2D", Name = "高斯滤波")]`，`KernelSize` 是 `[NodeParameter] int`。因此 TypeId 为 `Sz3D.Plugins.Algorithms:GaussianBlurNode`，与 D11 第 3 条和 D15 一致。
- **`TcpCameraNode.cs`** 的 L64、L67 是 `await …ConfigureAwait(false)`，L70 是 `ctx.SetOutput`，与 D6 修订后的说法一致（另见新发现 1）。
- **项目引用**：`Sz3D.Presentation.WPF.csproj` 引用了 Core.Infrastructure、Core.Operators、Plugins.Algorithms、Plugins.Cameras、Plugins.Robots；`Sz3D.Presentation.WPF.Tests.csproj` 只引用 WPF 项目，也没有设置 `DisableTransitiveProjectReferences`。所以测试里可以使用 `typeof(GaussianBlurNode)`。
- **D5 逐导出表**与 D2.2 的 8 个签名一一对应，返回类型匹配（`uint32_t` / `const char*` ×2 / `int32_t` ×4 / `void`）。
- **D3 / D2.2 / D5 / FR-1.5** 对 `sz3d_last_error` 只读语义的描述相互一致。
- 前几轮已核实的项（受保护文件的 SHA256、MainWindow 的 3 个 diff 块、属性面板 L514–L555、Dark.xaml 隐式样式、`ParameterViewModel` 构造函数、`PortId` 不区分方向、OpenCvSharp `Mat.FromPixelData` 签名、MSBuild 目标顺序、本机 CMake + VS 18 构建）在 v4 中没有变化，沿用原结论。

## 未核实 / 有误的假设

- **未核实**（设计已经给出实测步骤和固定回退）：`dotnet publish` 是否把 `plugins\native` 带进发布目录；`/p:TreatWarningsAsErrors=true` 是否会把 `SZ3D001` 提升为错误；FsCheck.Xunit 3.1.0 与 xunit 2.9.2 是否兼容；两级引用下 `plugins\native` 是否会被传递复制；DataTemplate 中 Slider 绑定的激活顺序。
- **有误（遗漏）**：D6 隐含“现有代码都在 UI 线程访问 store”，实际上 `TcpCameraNode` 并非如此（见新发现 1，NIT，不影响本设计的正确性）。
