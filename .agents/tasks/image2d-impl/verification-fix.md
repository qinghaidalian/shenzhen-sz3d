# Verification — image2d fix (Mat 泄漏 + FindContours 极性)

Iteration: 1 (no review-fix.json present; implemented from scratch).

## Commands & results

1. `dotnet build d:\kiro\Sz3D\Sz3D.sln`
   - Exit 1. Only errors: MSB3027 / MSB3021 (16 lines) — copying Sz3D.Core.Infrastructure / Plugins.Algorithms / Plugins.Cameras / Plugins.Robots DLLs into `src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\` failed because `Sz3D.Presentation.WPF (PID 39336)` is running and locks them.
   - Re-ran `dotnet build d:\kiro\Sz3D\Sz3D.sln --no-restore -v q` and filtered for any `error` that is not MSB3027/MSB3021: **none**. All projects compiled (CS errors = 0); the failures are copy-lock only. The `-p:OutDir=%TEMP%\sz3d_check\` fallback was not needed because the compile result is already established and the test project builds into its own bin (no temp folder created).
2. `dotnet test d:\kiro\Sz3D\tests\Sz3D.Plugins.Algorithms.Tests --filter "FullyQualifiedName~ImageProcessing|FullyQualifiedName~AlgorithmPluginTests" --blame-hang-timeout 60s`
   - (A first run without `--blame-hang-timeout` was interrupted by the terminal before reporting; re-run completed normally.)
   - **Passed: 60, Failed: 0, Skipped: 0** (Total 60, 117 ms).

## bool [NodeParameter] support finding

Supported — `bool` was used as-is (`FindContoursNode.Invert`).
- Property panel: `src\Sz3D.Presentation.WPF\ViewModels\ParameterViewModel.cs` exposes `IsBool` (`PropertyType == typeof(bool)`) and `BoolValue` (get/set on the node property); `src\Sz3D.Presentation.WPF\MainWindow.xaml` (~line 503) renders a `CheckBox IsChecked="{Binding BoolValue}"` that is visible only when `IsBool`.
- Parameter discovery: `src\Sz3D.Presentation.WPF\ViewModels\NodeEditorViewModel.cs` (~line 288) reflects all `[NodeParameter]` properties into `ParameterViewModel`s.
- .sz3d serialization: `NodeEditorViewModel.cs` (~line 432) saves `Parameters = vm.Parameters.ToDictionary(p => p.Name, p => p.SerializedValue)` (`bool.ToString()` → "True"/"False"); load (~line 502) sets `SerializedValue`, which goes through `Convert.ChangeType(value, typeof(bool), InvariantCulture)` → round-trips. DTO: `src\Sz3D.Core.Infrastructure\Models\ProjectDtos.cs` (`Dictionary<string, string> Parameters`).
- No UI change needed; existing projects without the `Invert` key keep the default `false` (current behaviour).

## Design change

- `Image2DNodeRunner.Run(ctx, nodeName, outputPort, Action<Mat src, Mat dst>, ct)`: the runner allocates the result with `using var result = new Mat()` and passes it to the lambda, so it is disposed on success, OpenCV exception, or cancellation.
- New overload `Image2DNodeRunner.Run(ctx, nodeName, Action<Mat src> process, Action<byte[]?> fallback, ct)` holds the shared skeleton (ct check + GetInput outside try; `using` decoded source; bad input → LogError + fallback; non-OCE exception → LogError + fallback; OCE propagates). The single-output overload is built on it; `FindContoursNode` uses it directly with its 3-port fallback (`Image`/`Contours` = input, `Count` = 0).
- `CvImageCodec.ToGray(Mat source, Mat destination)` now writes into a caller-owned Mat (CopyTo for 1-channel, CvtColor otherwise) instead of returning a freshly allocated one, removing the leak inside ToGray if CvtColor threw.

## Per-node Mat disposal

| Node | Mat | How disposed |
|---|---|---|
| all runner nodes | decoded `source` | `using var source` in runner core |
| all single-output nodes | result `dst` | `using var result = new Mat()` in runner, allocated before the lambda runs |
| GaussianBlur | — (dst only) | runner |
| CannyEdge | `gray` | `using var gray = new Mat()` before `ToGray` |
| Threshold | `gray` | `using var gray = new Mat()` before `ToGray` |
| MeanBlur | — | runner |
| MedianBlur | — | runner |
| Sharpen | `kernel` (Mat.FromArray) | `using var kernel` before Filter2D |
| HistogramEqualize | `ycrcb`, `merged`, `planes[]` from `Cv2.Split` | `using var ycrcb` / `using var merged`; planes disposed in `finally` loop |
| Dilate | structuring `kernel` | `using var kernel` |
| Erode | structuring `kernel` | `using var kernel` |
| AffineTransform | rotation `matrix` | `using var matrix`; Scale<=0 early-return path allocates no Mat |
| FindContours | `source` | runner core `using` |
| FindContours | `gray`, `binary`, `overlay`, `mask` | each `using var ... = new Mat(...)` allocated before the Cv2 call that fills it; contours are managed `Point[][]` |
| Grayscale | (untouched, uses ImageCodec not OpenCV) | n/a |

## Tests added (ImageProcessingNodesTests.cs)

- `FindContours_Invert_DetectsDarkObjectOnBrightBackground`: 128×128 white image with a 50×30 black rect. `Invert=true` → no errors, `Count == 1`, mask nonzero ≈ 1500 ± 20. `Invert=false` on the same image → mask nonzero not within that range.
- `OpenCvFailure_LogsErrorAndPassesThrough`: `MedianBlurNode { KernelSize = int.MaxValue }` makes OpenCV throw inside the lambda → exactly one logged error and output `Image` is the same input byte[] instance.
