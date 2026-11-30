# Camport4 `_TYInitLib` P/Invoke 映射修复

本次实现只把 Percipio 初始化 P/Invoke 的 native 入口映射到 `_TYInitLib`，并新增一个通过反射检查 DllImport 元数据的回归测试。托管调用仍然使用 `TYApi.TYInitLib()`，公开方法名、可见性、返回类型和参数保持不变。提交消息记录了 Percipio 插件 Release 构建、WPF Release 构建和相关测试的结果。提交范围没有触及相机 IP、网络配置或点云显示架构。

Watch for: **confirmed** 提交验证是主机侧构建和无硬件元数据测试，没有证明真实相机已经在 RVS 窗口中连接、采集并显示点云；交付前仍需用户手动点击运行，用相机 `169.254.5.85` 完成硬件验收。

**Verdict**: APPROVED

## High-level view

初始化入口修复位于 `TYApi` 的单个 P/Invoke 声明中。C# 侧继续暴露 `TYInitLib`，但运行时明确查找 Camport4 DLL 导出的 `_TYInitLib`，因此修复了原错误入口名而没有扩大托管 API 变化面。

回归测试检查实际编译出的 `DllImportAttribute`，验证入口名和 DLL 名称，不调用 native 函数，也不要求 `tycam.dll`、相机或网络存在。它覆盖的是本次根因，即入口映射容易被改回错误名称的风险。

提交内容仅包含 `TYApi.cs` 和 `TYApiTests.cs`。当前工作树中已有的其他未跟踪任务、审查和项目文档没有进入该提交；本次审查也没有修改它们。提交消息中的验证记录覆盖了插件构建、WPF Release 构建和 Percipio 测试，但不替代真实硬件点击运行。

<details>
<summary>Issues (0)</summary>

</details>

<details>
<summary>Details</summary>

### `TYApi.TYInitLib` 绑定 Camport4 实际导出入口

`src/Sz3D.Plugins.Percipio/Native/TYApi.cs:64` 将声明改为 `[DllImport(DllName, EntryPoint = "_TYInitLib", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]`。这使 CLR 的 native 查找目标明确为 `_TYInitLib`，不再根据托管方法名尝试查找不存在的 `TYInitLib` 入口。

`src/Sz3D.Plugins.Percipio/Native/TYApi.cs:65` 仍是 `public static extern TY_STATUS TYInitLib()`；`PercipioSDK.Initialize()` 仍在 `src/Sz3D.Plugins.Percipio/PercipioSDK.cs:23` 调用同一个托管方法。由此，公开托管 API 和调用方没有变化，变化仅限于 native 入口映射。调用约定也保持为原来的 `StdCall`。

该映射与任务提供的 Camport4 SDK 证据一致：头文件中的 `TYInitLib()` 是版本检查包装函数，而 DLL 的 C 导出为 `_TYInitLib`。

### 回归测试不依赖相机硬件

新增 `tests/Sz3D.Plugins.Percipio.Tests/TYApiTests.cs:9-19`。测试通过反射取得公开静态 `TYApi.TYInitLib` 方法，读取 `DllImportAttribute`，断言 `EntryPoint == "_TYInitLib"` 且 `Value == "tycam.dll"`。它没有调用 `TYInitLib`，所以不会加载 DLL、连接 `169.254.5.85` 或触发任何相机操作；该测试满足无硬件入口映射回归的要求。

### 提交消息中的验证记录与硬件验收边界

实现者提交消息记录了以下结果，本次按要求没有重新运行构建或测试：

- `dotnet build src\Sz3D.Plugins.Percipio\Sz3D.Plugins.Percipio.csproj -c Release -p:PercipioSdkPath=C:\Users\aisha\OneDrive\デスクトップ\3D视觉开发项目\图漾相机\camport4-main`：通过。
- `dotnet build src\Sz3D.Presentation.WPF\Sz3D.Presentation.WPF.csproj -c Release --no-restore`：通过。
- `dotnet test tests\Sz3D.Plugins.Percipio.Tests\Sz3D.Plugins.Percipio.Tests.csproj -c Release --no-restore`：17 个通过，0 个失败，1 个既有 SDK 路径警告。

这些记录证明了声明可以编译以及回归测试通过；**confirmed** 提交没有提供真实相机已经完成连接、采集或点云显示的证据。用户仍需在相机和网络就绪时启动生成的 WPF Release 程序，保留 `169.254.5.85`，点击运行并检查连接、首帧和点云显示；这项手动验证不能由本测试替代。

### 提交范围与未提交工作树

`git diff HEAD^ HEAD --name-only` 显示该实现提交只包含：

- `src/Sz3D.Plugins.Percipio/Native/TYApi.cs`：为初始化声明增加 `_TYInitLib` 的 EntryPoint。
- `tests/Sz3D.Plugins.Percipio.Tests/TYApiTests.cs`：增加入口映射元数据回归测试。

提交差异没有相机 IP 字符串、网络配置、接口选择逻辑、组件/触发配置、点云转换逻辑或 HelixToolkit/3D 视图代码。检查时 `git diff` 没有跟踪文件的未提交差异；`git status --short --untracked-files=all` 显示若干既有未跟踪的任务和审查文档，它们不属于该提交，也未被本次审查改写。审查输出目录及其中两个报告文件是本次按要求新增的文件。

</details>

<details>
<summary>File map</summary>

- `src/Sz3D.Plugins.Percipio/Native/TYApi.cs`：保留 `TYInitLib` 托管 API，并将 native 入口明确设为 `_TYInitLib`。
- `tests/Sz3D.Plugins.Percipio.Tests/TYApiTests.cs`：验证入口映射元数据，不加载 SDK 或相机。

完整差异：`git diff HEAD^ HEAD`。

</details>
