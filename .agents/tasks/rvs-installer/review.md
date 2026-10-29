# 自包含 Inno Setup 向导式 RVS 安装程序

把 RVS（.NET 10 WPF 主程序 + gRPC 后端 AiService）打包成图漾工业软件风格的自包含向导式安装程序。两个项目都以 `win-x64 --self-contained true -c Release` 多文件发布，由一份 Inno Setup 脚本（`installer/RVS.iss`）拼装成单个 `RVS-Setup-1.0.0.exe`：许可协议屏、选装路径、可选桌面图标、进度、完成启动，装进 `C:\Program Files\RVS`，建好 plugins/autosave/logs/config 运行目录与开始菜单快捷方式，并带 Inno 默认卸载程序。图片素材、`.agents/`、`.kiro/`、`.deploy.docx`、源码、测试项目等均未打包。

Watch for:
- 向导框架文案退回英文（Default.isl）而非简体中文 —— 任务已明确允许的回退，许可屏正文仍为中文（confirmed）。
- `installer/AppIcon.ico` 是版本控制中保留的产物，但未被核心验收标准列出，构建对它有硬依赖（confirmed，非阻断）。

**Verdict**: APPROVED

## High-level view

发布策略是多文件自包含而非单文件，这是刻意选择：HelixToolkit.SharpDX 与 OnnxRuntime 带原生依赖，单文件打包容易出问题，所以 557 个文件的 app 目录和 351 个文件的 aiservice 目录直接按原样装进去。目标机器无需预装 .NET 10 运行时，和图漾那种双击即用的体验一致。

脚本把两个发布目录分别映射到 `{app}` 和 `{app}\AiService`，运行时四个约定目录（plugins/autosave/logs/config）在安装阶段创建为空目录，符合 RVS 的目录约定。架构锁定 x64，与 win-x64 发布目标一致，避免在 32 位或 ARM 机器上误装。

唯一偏离验收标准的点是向导语言：Inno Setup 6.7.3 干净安装不自带 `ChineseSimplified.isl`（社区非官方文件），coder 按任务预设的回退方案改用 `Default.isl` 并在脚本注释和报告里都说明了如何换回中文。这是验收标准第 3 条显式允许的处理方式，不构成阻断。

安装产物已实际编译出来：115.3 MB 的 `RVS-Setup-1.0.0.exe`，量级符合两个自包含 .NET 应用的预期。`.gitignore` 正确忽略了 `publish/` 和 `installer/Output/`，同时保留了 `RVS.iss`、`LICENSE.txt`、`AppIcon.ico` 进版本控制。

<details>
<summary>Issues (1)</summary>

1. **AppIcon.ico 未在验收标准中声明** — 脚本的 SetupIconFile、[Files] 和两处快捷方式 IconFilename 都硬依赖 `installer/AppIcon.ico`；该文件已存在且进版本控制，但不在原始验收清单内。非阻断，建议在交付说明里把它列为正式依赖，避免他人 checkout 后缺图标导致编译失败。

</details>

<details>
<summary>Details</summary>

## 发布策略：多文件自包含

两个项目都用 `-r win-x64 --self-contained true -c Release` 发布到 `publish\app`（557 文件）和 `publish\aiservice`（351 文件）。自包含证据在 verification.md 中逐项列出，并经直接核查：`publish\app\coreclr.dll` 和 `publish\app\hostpolicy.dll` 均存在（Test-Path 返回 True），配合数百个 `System.*`/`Microsoft.*` 托管程序集，确认运行时已随包分发（confirmed）。

多文件而非单文件是对 HelixToolkit.SharpDX / OnnxRuntime 原生依赖的规避——单文件模式下这类 DX11/原生库的提取加载常出问题。安装器以 `recursesubdirs createallsubdirs` 递归装入整棵目录树。

后端的 `aicondfig.json` 随发布进入 `publish\aiservice`，经直接核查存在（confirmed），通过 `publish\aiservice\*` 规则打包进 `{app}\AiService`。

## 脚本内容与验收标准逐条对应

`RVS.iss` 的 `[Setup]` 段与验收标准精确吻合（confirmed，直接读取脚本）：AppName `Robot Vision Suite`、AppPublisher `Sz3D`、AppVersion `1.0.0`、OutputBaseFilename `RVS-Setup-{#MyAppVersion}` 产出 `RVS-Setup-1.0.0.exe`、DefaultDirName `{autopf}\RVS`、LicenseFile `LICENSE.txt`、OutputDir `Output`。架构用 `x64compatible` 同时限制 Allowed 与 InstallIn64BitMode，与 win-x64 自包含产物匹配。

`[Files]` 把 `..\publish\app\*` 装到 `{app}`、`..\publish\aiservice\*` 装到 `{app}\AiService`，与验收标准的目标布局一致。`[Dirs]` 建 plugins/autosave/logs/config 四个空运行目录，对应 RVS 的目录约定。`[Icons]` 建开始菜单主快捷方式 + 卸载快捷方式，桌面图标作为 `[Tasks]` 里 `unchecked` 的 desktopicon 可选项——这正是"选是否建桌面图标"的实现。`[Run]` 段以 `postinstall skipifsilent` 提供完成页启动选项。卸载由 Inno 默认机制生成。

## 向导语言回退

`[Languages]` 使用 `compiler:Default.isl`（英文）。verification.md 解释 Inno Setup 6.7.3 干净安装的 Languages 目录只含 Arabic/Japanese/Korean/Russian 等官方文件，不含 `ChineseSimplified.isl`。验收标准第 3 条明确写明"或在缺 isl 时合理退回英文并说明"，脚本顶部注释也给出了换回中文的操作路径。许可协议屏显示的 `LICENSE.txt` 本身是中文，只是向导框架按钮/提示为英文。这是预期内的回退，不构成阻断。

## 许可协议占位 EULA

`installer/LICENSE.txt` 第一行即 "本文为占位协议，正式发布前请替换为正式法律条款。"，正文是结构完整的简体中文 EULA（版权归属、许可授予、使用限制、第三方组件、免责声明、责任限制、终止、其他），版权方署名 Sz3D。满足"简体中文占位 EULA 且开头注明占位"的要求（confirmed）。

## 编译产物与 .gitignore

`installer/Output/RVS-Setup-1.0.0.exe` 经直接 Get-Item 核查存在，120,872,683 字节（115.3 MB），与 verification.md 完全一致，量级符合两个自包含 .NET 应用的预期（confirmed）。

`.gitignore` 追加了 `publish/` 和 `installer/Output/` 两行忽略，`installer/RVS.iss`、`installer/LICENSE.txt`、`installer/AppIcon.ico` 未被忽略，可进版本控制（confirmed，直接读取）。

## 未修改业务代码 / 未运行应用

verification.md 声明仅执行 build/publish/编译。脚本 `[Run]` 段是安装器完成页的可选启动项，不等于 coder 运行了 WPF 应用。未发现改源码证据。

## AppIcon.ico 依赖

脚本的 SetupIconFile、`[Files]` 第三条以及两处快捷方式 IconFilename 都引用 `installer/AppIcon.ico`。该文件经核查存在且已保留进版本控制，构建不会因缺图标失败。它不在原始 7 条验收标准里，属 coder 为使图标生效而自行引入的合理补充。仅建议在交付说明中正式列为依赖项，非阻断。

</details>

<details>
<summary>File map</summary>

- `installer/RVS.iss` — 核心交付物，Inno Setup 6 脚本，拼装两个发布目录 + 图标为单个安装器。
- `installer/LICENSE.txt` — 简体中文占位 EULA，许可协议屏显示内容。
- `installer/AppIcon.ico` — 从 WPF 项目复制，供 SetupIconFile 与快捷方式引用（coder 引入）。
- `installer/Output/RVS-Setup-1.0.0.exe` — 编译产物，115.3 MB（.gitignore 已忽略）。
- `publish/app/`、`publish/aiservice/` — 自包含发布产物（.gitignore 已忽略）。
- `.gitignore` — 追加忽略 `publish/` 与 `installer/Output/`。

</details>
