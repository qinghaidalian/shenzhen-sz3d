# Implementation Plan — 图像处理 2D 算子实装（OpenCvSharp）

Repo: `d:\kiro\Sz3D` (no worktree, work in place, do NOT commit). Solution file: `Sz3D.sln`.
Build: `dotnet build Sz3D.sln`. Tests: `dotnet test tests\Sz3D.Plugins.Algorithms.Tests`.

## Findings (grounded in code read)

1. Image port payload = encoded image FILE bytes (PNG/JPEG/BMP), not raw pixels.
   - `ImageCodec` doc comment says so; `GrayscaleNode` outputs `ImageCodec.EncodePng(...)`.
   - Producers: `Camera2DConnectNode.GenerateFrame` → `Cv2.ImEncode(".png", mat)`; `LocalCameraCaptureLoop` → `.jpg`; `Percipio3DCameraNode` → 24-bit BMP.
   - Consumer: `NodeEditorViewModel` (line ~624) takes the first `byte[]` in the store and calls `ImageHelper.BytesToBitmap` (WPF decoder) → any standard encoded format works.
   - Decision: new nodes use OpenCvSharp `Cv2.ImDecode(bytes, ImreadModes.AnyColor)` and `Cv2.ImEncode(".png", mat)`. Rationale: algorithms are OpenCV anyway; converting BitmapSource⇄Mat would add copy code and stride/format bugs. `AnyColor` (without `AnyDepth`) always yields 8-bit depth (so MedianBlur ksize>5, EqualizeHist, Canny all valid) and preserves 1-ch gray vs 3-ch BGR (alpha dropped). Output is always PNG (lossless), same as `GrayscaleNode`.
   - `ImageCodec.cs` and `GrayscaleNode` are already implemented (no TODO) → leave them untouched.
2. Error convention (from `GrayscaleNode`): `var input = ctx.GetInput<byte[]>("Image");` is called OUTSIDE try (engine's `NodeExecutionContext.GetInput` throws `InvalidOperationException` on a missing input; `ExecutionEngine` wraps it as `GraphExecutionException` — that's the intended "unwired input" behavior, keep it). Then inside `try`: decode; if decode yields null/empty → `ctx.LogError("<节点名>：输入图像为空或无法解码，已原样输出。")` and `ctx.SetOutput(<port>, input)`; `catch (Exception ex)` → `ctx.LogError($"<节点名>失败: {ex.Message}")` and pass input through. Never swallow silently. Add `cancellationToken.ThrowIfCancellationRequested()` at the start (do not catch `OperationCanceledException` — put the check before the try, or rethrow it).
3. Stubs to implement (all in `ImageProcessingNodes.cs`): GaussianBlurNode, CannyEdgeNode (both `// TODO:` stubs), ThresholdNode, MeanBlurNode, MedianBlurNode, SharpenNode, HistogramEqualizeNode, DilateNode, ErodeNode, AffineTransformNode, FindContoursNode. GrayscaleNode already done.
4. Toolbox discovery: `NodeLibrary.ScanPlugins` reflects over all `Sz3D.Plugins.*.dll` for `[NodeType]` `NodeBase` subclasses → all 2D nodes are already visible in the toolbox. `AlgorithmPlugin.NodeTypes` is only consumed by `PluginLoader` (Core) and currently lists only GaussianBlur/CannyEdge for 2D. Decision: add the remaining 10 2D nodes to `NodeTypes` for consistency (additive; existing TypeIds unchanged).
5. `Sz3D.Plugins.Algorithms.csproj` has NO OpenCvSharp refs → must add `OpenCvSharp4` + `OpenCvSharp4.runtime.win` `4.10.0.20241108` (same pin as Cameras, avoids version conflict in the WPF app which references both) and `<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>`. Keep `UseWPF` (GrayscaleNode/ImageCodec need it).
6. Tests: project `tests\Sz3D.Plugins.Algorithms.Tests` (xUnit 2.9.2, no Moq anywhere in repo). Existing convention is a hand-written `private sealed class FakeContext : INodeExecutionContext` (see `tests\Sz3D.Plugins.Algorithms.Tests\IO\PlyPointCloudReaderIntegrationTests.cs`, `tests\Sz3D.Plugins.Cameras.Tests\Local2D\Camera2DConnectNodeTests.cs`). Decision: follow that convention (no new Moq dependency); FakeContext holds an `Inputs` dictionary, records `Outputs` and `Errors`/`Warnings`. OpenCvSharp flows transitively from the project reference, so tests can build Mats and `ImEncode` fixtures. Mirrored test path: `tests\Sz3D.Plugins.Algorithms.Tests\Image2D\ImageProcessingNodesTests.cs`.

## Per-node spec (parameters/ports unchanged unless noted)

All "sanitize" rules: never throw on bad params; clamp and continue.
- Shared: `Odd(k, min)` = `max(k, min)`, then `+1` if even.

| Node | Params (unchanged) | Ports | Algorithm |
|---|---|---|---|
| GaussianBlurNode | KernelSize=5 | in Image → out Image | k=Odd(KernelSize,1); `Cv2.GaussianBlur(src,dst,new Size(k,k),0)` |
| CannyEdgeNode | Threshold1=100, Threshold2=200 | in Image → out **Edges** | ToGray; `Cv2.Canny(gray,dst,Threshold1,Threshold2)`; 1-ch PNG. Fallback port is `Edges` |
| ThresholdNode | Threshold=128, MaxValue=255 | Image → Image | ToGray; `Cv2.Threshold(gray,dst,Threshold,MaxValue,ThresholdTypes.Binary)` |
| MeanBlurNode | KernelSize=3 | Image → Image | k=max(KernelSize,1); `Cv2.Blur(src,dst,new Size(k,k))` |
| MedianBlurNode | KernelSize=3 | Image → Image | k=Odd(KernelSize,3); `Cv2.MedianBlur(src,dst,k)` |
| SharpenNode | Strength=1.0 | Image → Image | s=max(Strength,0); kernel 3×3 CV_32F `[[0,-s,0],[-s,1+4s,-s],[0,-s,0]]`; `Cv2.Filter2D(src,dst,-1,kernel)` (saturating) |
| HistogramEqualizeNode | — | Image → Image | 1-ch: `Cv2.EqualizeHist`; 3-ch: BGR→YCrCb, `Cv2.Split`, equalize channel 0, `Cv2.Merge`, YCrCb→BGR |
| DilateNode | KernelSize=3, Iterations=1 | Image → Image | k=max(KernelSize,1), it=max(Iterations,1); `Cv2.GetStructuringElement(MorphShapes.Rect,new Size(k,k))`; `Cv2.Dilate(src,dst,kernel,null,it)` |
| ErodeNode | KernelSize=3, Iterations=1 | Image → Image | same as Dilate with `Cv2.Erode` |
| AffineTransformNode | Scale=1.0, RotationDegrees=0.0 | Image → Image | if Scale<=0 → LogError + passthrough; center=(cols/2f, rows/2f); `Cv2.GetRotationMatrix2D(center,RotationDegrees,Scale)`; `Cv2.WarpAffine(src,dst,m,src.Size(),InterpolationFlags.Linear,BorderTypes.Constant,Scalar.All(0))`; output size = input size |
| FindContoursNode | MinArea=100 | out Image (byte[]), Contours (byte[]), **+ Count (int, new additive port)** | ToGray; `Cv2.Threshold(gray,bin,0,255,Binary\|Otsu)` (robust for non-binary input; no-op-equivalent for 0/255 input); `Cv2.FindContours(bin,out var contours,out _,RetrievalModes.External,ContourApproximationModes.ApproxSimple)`; keep `Cv2.ContourArea(c) >= MinArea`; Image = input converted to BGR (Gray2BGR if 1-ch) with kept contours drawn green (0,255,0) thickness 2; Contours = 8UC1 black mask with kept contours filled 255 (thickness -1) PNG; Count = kept count; `ctx.LogInfo($"轮廓检测：找到 {n} 个轮廓")`. On failure: Image/Contours = input, Count = 0 |

Decision on FindContours ports: keep `Contours` as `byte[]` (a mask image, consistent with the image-bytes convention so it can be visualized/chained, and existing saved connections stay valid); add `Count` (int) because a count was the missing scalar output. It's additive and the 2D view picks the first `byte[]` (Image), so display is unaffected.

Dispose all Mats (`using var`) — native memory.

# Implementation Plan

- [ ] 1. Add OpenCvSharp to the Algorithms plugin project.
      Add `<PackageReference Include="OpenCvSharp4" Version="4.10.0.20241108" />` and `<PackageReference Include="OpenCvSharp4.runtime.win" Version="4.10.0.20241108" />` to the existing package ItemGroup, and `<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>` to the PropertyGroup with a short Chinese comment mirroring the one in `Sz3D.Plugins.Cameras.csproj` (plugin isolated ALC loading needs native DLLs beside the plugin).
      Files: `src\Sz3D.Plugins.Algorithms\Sz3D.Plugins.Algorithms.csproj`
      Verify: `dotnet build src\Sz3D.Plugins.Algorithms` succeeds; `OpenCvSharp.dll` and `runtimes\win-x64\native\OpenCvSharpExtern.dll` appear under `src\Sz3D.Plugins.Algorithms\bin\Debug\net10.0-windows\`.

- [ ] 2. Create the OpenCV codec helper and the shared node runner (one class per file, `internal static`, XML doc comments in Chinese like `ImageCodec`).
      - `CvImageCodec`: `Mat? Decode(byte[]? bytes)` (null/empty → null; `Cv2.ImDecode(bytes, ImreadModes.AnyColor)`; if result `Empty()` dispose and return null); `byte[] EncodePng(Mat image)` (`ArgumentNullException.ThrowIfNull`; `Cv2.ImEncode(".png", image, out var buf)`; throw `InvalidOperationException` if it returns false); `Mat ToGray(Mat src)` (1-ch → `Clone()`, 3-ch → `BGR2GRAY`, 4-ch → `BGRA2GRAY`); `int OddKernel(int size, int min)`.
      - `Image2DNodeRunner.Run(INodeExecutionContext context, string nodeName, string outputPort, Func<Mat, Mat> process, CancellationToken cancellationToken)`: implements the convention in Finding 2 exactly (GetInput outside try, ThrowIfCancellationRequested, decode-null → LogError + passthrough, exception → LogError + passthrough, success → SetOutput(EncodePng(result)), disposes source and result). FindContours does its own multi-port handling with the same pattern.
      Files: `src\Sz3D.Plugins.Algorithms\Image2D\CvImageCodec.cs`, `src\Sz3D.Plugins.Algorithms\Image2D\Image2DNodeRunner.cs`
      Verify: `dotnet build src\Sz3D.Plugins.Algorithms` — 0 errors, no new warnings.

- [ ] 3. Implement the 11 stub nodes per the table above, replacing every `// TODO` / `// TODO(图像处理 2D)` in the file. Single-output nodes call `Image2DNodeRunner.Run(ctx, "<中文名>", "<port>", src => ..., ct)` returning `Task.CompletedTask`. Keep class names, `[NodeType]` attributes, `[NodeParameter]` names/defaults and existing port names/types unchanged; only FindContours gains `new("Count", typeof(int), PortDirection.Output)`. Add `using OpenCvSharp;`. Add `/// <summary>` docs to GaussianBlurNode/CannyEdgeNode (currently missing). Update the section banner comment ("当前均为占位实现…") to say they are implemented with OpenCvSharp. Do not touch GrayscaleNode or ImageCodec. Keep everything in the existing file (do not split per class — out of scope).
      Files: `src\Sz3D.Plugins.Algorithms\Image2D\ImageProcessingNodes.cs`
      Verify: `dotnet build Sz3D.sln` — 0 errors; `Select-String -Path src\Sz3D.Plugins.Algorithms\Image2D\ImageProcessingNodes.cs -Pattern TODO` returns nothing (sanity only; tests in step 5 are the real verification).

- [ ] 4. Register the remaining 2D nodes in `AlgorithmPlugin.NodeTypes`, inserted right after the CannyEdge entry, using the existing pattern and leaving existing entries/TypeIds untouched:
      `Grayscale/灰度转换/"彩色图像转单通道灰度"`, `Threshold/二值化/"按阈值二值化"`, `MeanBlur/均值滤波/"方框核均值滤波"`, `MedianBlur/中值滤波/"中值滤波去椒盐噪声"`, `Sharpen/图像锐化/"锐化核增强边缘"`, `HistogramEqualize/直方图均衡化/"直方图均衡化增强对比度"`, `Dilate/形态学膨胀/"形态学膨胀"`, `Erode/形态学腐蚀/"形态学腐蚀"`, `AffineTransform/仿射变换/"缩放与旋转"`, `FindContours/轮廓检测/"查找并绘制轮廓"` — each `new("sz3d.plugin.algorithms:<Name>","图像处理 2D","<显示名>","<描述>","1.0.0",false,() => new Image2D.<Name>Node())`.
      Files: `src\Sz3D.Plugins.Algorithms\AlgorithmPlugin.cs`
      Verify: `dotnet build Sz3D.sln` — 0 errors.

- [ ] 5. Add unit tests mirroring the source path. Hand-written `FakeContext : INodeExecutionContext` (Inputs dict; `GetInput<T>` returns `(T)Inputs[port]!`, throws `InvalidOperationException` if missing, like the engine; records `Outputs`, `Errors`, `Infos`; `LiveFrameSink`/`LivePointCloudSink` null). Fixtures built with OpenCvSharp Mats + `Cv2.ImEncode(".png")`; assertions decode outputs with `Cv2.ImDecode(..., ImreadModes.Unchanged)`. Cases:
      - Each of the 11 nodes: valid 64×64 BGR input → output is decodable PNG (starts with PNG signature), same width/height, no errors logged (Theory over node factories + output port name).
      - Threshold: gradient input → output 1-ch and every pixel ∈ {0, MaxValue}.
      - Canny: black image with white square → 1-ch, contains nonzero edge pixels; output port is `Edges`.
      - MedianBlur: gray 0 image with one 255 salt pixel → pixel removed; KernelSize=4 and 0 do not throw (sanitized).
      - GaussianBlur with even KernelSize=4 → no error.
      - Dilate increases / Erode decreases `Cv2.CountNonZero` of a white square on black.
      - HistogramEqualize: low-contrast gray (values 100–140) → output min/max range wider (`Cv2.MinMaxLoc`); 3-ch input keeps 3 channels.
      - Sharpen: Strength=0 → output equals input pixels.
      - AffineTransform: Scale=1, Rotation=0 → identical pixels; Rotation=90 keeps size; Scale=0 → LogError and passthrough (same bytes reference).
      - FindContours: two 20×20 squares + one 3×3 dot, MinArea=100 → `Count`==2, `Contours` mask nonzero count ≈ 2×400 (within tolerance), `Image` is 3-ch.
      - Invalid bytes (`[1,2,3]`) and empty array → LogError, output equals input (passthrough), no throw, for a representative node set (Threshold, FindContours with Count=0).
      - Cancelled token → `OperationCanceledException`.
      - `AlgorithmPlugin.NodeTypes`: TypeIds unique, all 12 "图像处理 2D" entries present, original GaussianBlur/CannyEdge TypeIds unchanged, each factory returns the expected type.
      Files: `tests\Sz3D.Plugins.Algorithms.Tests\Image2D\ImageProcessingNodesTests.cs`, `tests\Sz3D.Plugins.Algorithms.Tests\AlgorithmPluginTests.cs`
      Verify: `dotnet build Sz3D.sln` then `dotnet test tests\Sz3D.Plugins.Algorithms.Tests --no-build` — all tests pass (new and existing PLY tests). Then `dotnet test Sz3D.sln --no-build` to confirm no regressions elsewhere (e.g. `Sz3D.Presentation.WPF.Tests` toolbox scans).

## Gaps / assumptions
- Alpha channel is dropped on decode (`AnyColor`); acceptable since no existing producer emits alpha. 16-bit PNG inputs are converted to 8-bit.
- `Count` port on FindContours is a small additive UI change (new output pin); chosen because the user asked for full implementation and a count is the natural scalar output.
- No Moq: the repo's tests consistently use hand-written fakes; adding Moq would be an unneeded dependency.
