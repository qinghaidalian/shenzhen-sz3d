# RVS 安装包打包 — 验证报告

迭代说明：首次迭代（`.agents/tasks/rvs-installer/review.json` 不存在），从头执行全部步骤。

环境：Windows / PowerShell，.NET SDK 10.0.402，目标平台 win-x64。

---

## 验证标准逐条回答

### 1. 两个项目是否成功以自包含 win-x64 Release 方式发布，publish 目录路径

**是，两个项目均成功自包含发布。**

- 先构建解决方案确认可编译：
  ```powershell
  dotnet build Sz3D.sln -c Release
  ```
  结果：`已成功生成。 0 个警告 0 个错误`。未修改任何业务逻辑代码。

- WPF 主程序发布：
  ```powershell
  dotnet publish src\Sz3D.Presentation.WPF\Sz3D.Presentation.WPF.csproj -c Release -r win-x64 --self-contained true -o d:\kiro\Sz3D\publish\app
  ```
  输出目录：`d:\kiro\Sz3D\publish\app`（557 个文件）。
  产物：`Sz3D.Presentation.WPF.exe`（224,256 字节）存在。

- gRPC 后端发布：
  ```powershell
  dotnet publish src\Sz3D.Backend.AiService\Sz3D.Backend.AiService.csproj -c Release -r win-x64 --self-contained true -o d:\kiro\Sz3D\publish\aiservice
  ```
  输出目录：`d:\kiro\Sz3D\publish\aiservice`（351 个文件）。
  产物：`Sz3D.Backend.AiService.exe`（162,816 字节）存在。

**自包含证据**：`publish\app` 目录下存在 .NET 运行时原生文件：
`coreclr.dll`、`hostpolicy.dll`、`hostfxr.dll`、`clrjit.dll`，以及 WPF 的 `PresentationCore.dll`。
配合数百个 `System.*.dll` / `Microsoft.*.dll`，证明是自包含发布，目标机器无需预装 .NET 运行时。
按要求采用多文件发布（未启用单文件），以避免 HelixToolkit.SharpDX / OnnxRuntime 原生依赖在单文件模式下的问题。

### 2. aicondfig.json 是否出现在后端发布产物中

**是。** `Test-Path d:\kiro\Sz3D\publish\aiservice\aicondfig.json` 返回 `True`。
该文件在源项目中标记为 `CopyToOutputDirectory="PreserveNewest"`，随发布进入输出目录，并已被打包进安装程序。

### 3. Inno Setup 是否成功安装，用的哪个 ISCC.exe 路径

**成功安装。** 通过 winget 安装：
```powershell
winget install --id JRSoftware.InnoSetup -e --accept-source-agreements --accept-package-agreements
```
安装版本：Inno Setup 6.7.3，提示 `インストールが完了しました`（安装完成）。

注意：winget 将 Inno Setup 安装到了用户目录而非 `C:\Program Files`，实际 ISCC.exe 路径为：
```
C:\Users\aisha\AppData\Local\Programs\Inno Setup 6\ISCC.exe
```
编译命令：
```powershell
& "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" "d:\kiro\Sz3D\installer\RVS.iss"
```
结果：`Successful compile (78.063 sec).`

### 4. 向导语言最终用的是简体中文还是英文

**英文（Default.isl）。**

原因：Inno Setup 6.7.3 的干净安装 **不自带** 简体中文语言文件。其 `Languages` 目录下只有 Arabic、Japanese、Korean、Russian 等官方语言文件，`ChineseSimplified.isl`（社区维护的非官方文件）并不包含在内；顶层仅有 `Default.isl`（英文）。

按任务要求"若默认安装里没有中文 isl，则退回英文 Default.isl 并在报告里说明，不要让脚本因为缺语言文件而编译失败"，`RVS.iss` 的 `[Languages]` 段使用 `compiler:Default.isl`，脚本正常编译。

如需简体中文向导界面，可从 Inno Setup 官方 issrc 仓库的 Unofficial 语言包获取 `ChineseSimplified.isl`，放入 Inno Setup 的 `Languages` 目录，再将 `[Languages]` 段改为引用该文件即可。脚本中已有相应注释说明。

补充：许可协议屏显示的 `LICENSE.txt` 本身是简体中文内容，向导框架文案为英文。

### 5. 最终安装包的绝对路径及文件大小

```powershell
Get-Item d:\kiro\Sz3D\installer\Output\RVS-Setup-1.0.0.exe
```
- 路径：`D:\kiro\Sz3D\installer\Output\RVS-Setup-1.0.0.exe`
- 大小：**120,872,683 字节（约 115.3 MB）**

符合"自包含两个 .NET 应用，预期至少 100MB 量级"的预期。

### 6. .gitignore 是否已更新

**是。** 已在 `d:\kiro\Sz3D\.gitignore` 追加：
```
# 打包产物（发布目录与安装程序输出，源文件 installer/RVS.iss 和 installer/LICENSE.txt 保留进版本控制）
publish/
installer/Output/
```
`installer/RVS.iss`、`installer/LICENSE.txt`、`installer/AppIcon.ico` 未被忽略，可进版本控制。

---

## 交付物清单

| 文件 | 说明 |
|---|---|
| `installer/RVS.iss` | Inno Setup 脚本（核心交付物） |
| `installer/LICENSE.txt` | 简体中文占位 EULA |
| `installer/AppIcon.ico` | 从 WPF 项目复制，用作 SetupIconFile 与快捷方式图标 |
| `installer/Output/RVS-Setup-1.0.0.exe` | 编译生成的安装包（已被 .gitignore 忽略） |
| `publish/app/`、`publish/aiservice/` | 自包含发布产物（已被 .gitignore 忽略） |

## RVS.iss 关键配置确认

- AppName=`Robot Vision Suite`，AppPublisher=`Sz3D`，AppVersion=`1.0.0`，OutputBaseFilename=`RVS-Setup-1.0.0`。
- DefaultDirName=`{autopf}\RVS`（即 `C:\Program Files\RVS`）。
- LicenseFile=`LICENSE.txt`（显示许可协议屏）。
- `[Files]`：`publish\app\*` → `{app}`；`publish\aiservice\*` → `{app}\AiService`（均 recursesubdirs）。
- `[Dirs]`：创建 `{app}\plugins`、`{app}\autosave`、`{app}\logs`、`{app}\config` 四个空运行目录。
- `[Icons]`：开始菜单 `Robot Vision Suite` 快捷方式 + 卸载快捷方式；桌面图标为 `[Tasks]` 可选项（desktopicon）。
- 卸载：Inno Setup 默认生成卸载程序。
- 架构：`ArchitecturesAllowed=x64compatible`、`ArchitecturesInstallIn64BitMode=x64compatible`（仅 64 位安装）。
- SetupIconFile 与快捷方式 IconFilename 均使用 `AppIcon.ico`。

## 未打包内容确认

安装包只包含两个 exe 的 publish 产物 + 后端 `aicondfig.json` + 安装时创建的空运行目录 + AppIcon.ico。
未打包：`.agents/`、`.kiro/`、`.vs/`、`docs/`、`.git/`、源码、`obj/`、测试项目、`deploy/Install-RvsPrereqs.ps1`（自包含后无需安装运行时脚本）。

## 结论

全部 6 条验证标准均通过。唯一偏离点：向导界面语言退回英文（Default.isl），因为 Inno Setup 6.7.3 默认安装不含简体中文语言文件——这是任务中已预见并明确允许的回退方案。
