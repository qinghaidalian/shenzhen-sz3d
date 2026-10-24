# 验证记录：2D 相机连接算子

本轮为**第一轮实现**（任务目录下无 `review.json`），按 `design.md`（方案 A + 方案 Y）与 `plan.md` 从零实现。

## 1. 依赖与版本

- 新增 NuGet（固定精确稳定正式版，非预览），加到 `src/Sz3D.Plugins.Cameras/Sz3D.Plugins.Cameras.csproj`：
  - `OpenCvSharp4` = **4.10.0.20241108**
  - `OpenCvSharp4.runtime.win` = **4.10.0.20241108**
- `dotnet list src\Sz3D.Plugins.Cameras package` 确认两包「已请求」与「已解决」均为 `4.10.0.20241108`（无浮动标记）。

## 2. 原生 DLL 落点（避免运行时 DllNotFound）

默认情况下类库工程不会把 NuGet 原生资产复制到自身 `bin`（只会流向最终可执行工程）。为让插件在独立 `AssemblyLoadContext` 从 `./plugins/` 隔离加载时也能解析原生库，在插件 csproj 加了 `<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>`。

`Get-ChildItem -Recurse -Filter OpenCvSharpExtern.dll` 确认 `OpenCvSharpExtern.dll` 已就位于：

- 插件输出：`src\Sz3D.Plugins.Cameras\bin\Debug\net10.0-windows\runtimes\win-x64\native\OpenCvSharpExtern.dll`（另含 `win-x86`，及托管 `OpenCvSharp.dll`）
- WPF 主程序输出：`src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\runtimes\win-x64\native\OpenCvSharpExtern.dll`（另含 `win-x86`）

## 3. 构建

- 构建前先结束占用输出 DLL 的运行中进程：`Stop-Process -Name Sz3D.Presentation.WPF` 与 `Sz3D.Backend.AiService`（后者曾锁 `Sz3D.Backend.AiService.dll` 触发 MSB3027/MSB3021，属进程占用、非代码问题）。
- `dotnet build src\Sz3D.Presentation.WPF\Sz3D.Presentation.WPF.csproj -c Debug` → **0 error**。
- `dotnet build Sz3D.sln -c Debug` → **已成功生成，0 error / 0 警告**。

## 4. 测试

- 新增测试工程 `tests\Sz3D.Plugins.Cameras.Tests`（节点纯逻辑单测）与 `tests\Sz3D.Presentation.WPF.Tests`（`LiveCaptureService` 单测，注入同步封送 + 假采集循环 + 可控时钟），均已加入 `Sz3D.sln`。
- `Camera2DConnectNodeTests`（6 用例，全通过）：`Validate()` 边界（-1 失败、0/正数成功）；`ExecuteAsync` 在有效索引+非空 Sink 时调用 `StartCapture(0)` 恰一次且立即完成（不阻塞）；索引为负走 `LogError` 不调 `StartCapture`；Sink 为 null 走 `LogWarning` 不抛。
- `LiveCaptureServiceTests`（6 用例，全通过）：开会话置 `IsCapturing`；重复 `StartCapture` 取消旧会话并异步衔接、始终单路不叠加；`StopAll` 非阻塞复位且回送「已停止」；循环自然结束经 `OnLoopEnded` 统一复位；`StopAll` 可重入；`PushFrame` 在固定时钟下第二帧被限频丢弃。
- 回归：`dotnet test Sz3D.sln --no-build --filter "Category!=Integration"` →
  - `Sz3D.Core.Infrastructure.Tests`：28 通过
  - `Sz3D.Plugins.Cameras.Tests`：6 通过
  - `Sz3D.Presentation.WPF.Tests`：6 通过
  - `Sz3D.Core.Operators.Tests`：无测试（预先即如此）
  - 合计 **40 通过，0 失败**。

## 5. 启动冒烟

- 后台运行 `src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\Sz3D.Presentation.WPF.exe`，等 3s 进程仍存活（pid 正常），`logs\crash_*.log` 近 5 分钟无新增，确认无启动异常。随后 `Stop-Process` 结束。

## 6. 实时采集真机验证

- 本机检测到摄像头：`Get-PnpDevice -Class Camera,Image -Status OK` 列出「Integrated Camera」「Integrated IR Camera」均 OK。
- 写了临时探针 xUnit 用例 `new VideoCapture(0)` → `IsOpened()==true` → 循环 `Read` 到非空 `Mat`（Width/Height > 0）→ `Cv2.ImEncode(".jpg")` 产出非空 JPEG 缓冲，**全部通过**。这实测确认：原生 `OpenCvSharpExtern` 正常加载、真实抓帧与 JPEG 编码链路可用。验证后已删除该临时文件 `TempCameraProbe.cs`，并重建测试工程复测恢复 6 用例。
- **已经运行验证的**：原生库加载、`VideoCapture(0)` 打开真机、抓到非空帧、JPEG 编码；应用启动无崩溃；全部单测与采集生命周期/限频/收尾逻辑。
- **仅代码审查、未在 GUI 内端到端自动验证的**：拖拽「2D 相机连接」到画布 → 点「运行」→ 2D 视图出现实时画面 → 状态栏「实时采集中」→ 点「停止」/关闭应用释放设备 → 重复运行不叠加。GUI 无法自动截图，这条需用户在有摄像头的机器手动冒烟（见 `plan.md` 第 13 步逐条现象）。代码层面已复核：
  - **采集循环可取消**：`LocalCameraCaptureLoop.RunAsync` 以 `while (!cancellationToken.IsCancellationRequested)` 为主循环，`Task.Delay(intervalMs, cancellationToken)` 响应取消。
  - **停止/关闭 Dispose 设备**：`LocalCameraCaptureLoop` 用 `using var capture = new VideoCapture(index)` / `using var mat`，取消或致命返回后由 `using` 的 finally 释放原生句柄。`StopCommand` → `LiveCaptureService.StopAll()`；`MainWindow.Closing` → `MainViewModel.ReleaseLiveResources()` → `StopAll()`；`NewProject`/`LoadProject` 开头亦 `StopAll()`。
  - **重复运行不叠加**：`LiveCaptureService.StartCapture` 在锁内判活动会话，先 `Cancel` 旧 `_cts` 再以 `ContinueWith` 异步衔接启动新会话（等旧循环结束），保证同一时刻单路、绝不两次 `VideoCapture.Open` 抢设备。
  - **每帧 Freeze 后经 Dispatcher 更新**：帧在后台以 `byte[]`(JPEG) 产出 → `PushFrame` 调 `ImageHelper.BytesToBitmap`（内部 `Freeze()`，失败返回 null 则丢弃并记 warning）→ 经 `_marshal`（默认 `Application.Current.Dispatcher.InvokeAsync`）回 UI 线程调 `NodeEditorViewModel.PushLiveFrame` 更新 `ImageOutput` 并 `OnPropertyChanged(HasImageOutput)`。
  - **限频/丢帧**：采集侧 `targetFps=15` 源头限速；UI 侧 `PushFrame` 以最小间隔 50ms 丢弃积压帧（首帧必过）。
  - **打不开时优雅结束不崩**：`IsOpened()==false` → `log("error", ...)` 直接 `return`，节点早已返回；`OnLoopEnded` 复位状态，2D 视图保持「无图像输出」；不抛异常、不空吞（每个 catch 均 `log`）。
  - **MVVM**：ViewModel 不引用 `System.Windows.Controls`；OpenCvSharp 仅在插件层 `LocalCameraCaptureLoop` 使用，`LiveCaptureService` 不直接 `using OpenCvSharp`。

## 7. 停止/释放设备的具体实现位置

- 设备真正释放：`src\Sz3D.Plugins.Cameras\Local2D\LocalCameraCaptureLoop.cs` 的 `using var capture` finally。
- 停止入口：`src\Sz3D.Presentation.WPF\Services\LiveCaptureService.cs` `StopAll()`（非阻塞 Cancel + 清登记）；统一收尾 `OnLoopEnded()`。
- UI 装配：`MainViewModel` 构造创建 `LiveCaptureService` 并 `Editor.AttachLiveFrameSink(...)`；`StopCommand`、`ReleaseLiveResources`、`NewProject`/`LoadProject` 调 `StopAll`。
- 关闭释放：`src\Sz3D.Presentation.WPF\MainWindow.xaml.cs` 的 `Closing += (_, _) => { SaveLayout(); _viewModel.ReleaseLiveResources(); };`。

## 8. 清理

- 已删除临时探针 `TempCameraProbe.cs`；已结束启动冒烟的 WPF 进程。无其他临时文件遗留。
