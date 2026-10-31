# Verification — 图像处理 2D 算子实装

## Environment note
`Sz3D.Presentation.WPF.exe` (PID 39336) was running throughout and locked its own `bin\Debug` output.
I did not stop it. So `dotnet build Sz3D.sln` reports MSB3027/MSB3021 copy errors and MSB3026/MSB3061
retry/delete warnings, and they all come from that one project's file copy step, not from compilation.
To prove the projects compile, I built the WPF projects into a temp `OutDir` (deleted afterwards).

## Commands run
| # | Command | Result |
|---|---|---|
| 0 | `dotnet build Sz3D.sln` (baseline, before changes) | 0 warnings, 0 errors |
| 1 | `dotnet build Sz3D.sln --no-incremental` | 0 compiler errors. 1 compiler warning (`CS9113` in `Sz3D.Core.Infrastructure\Execution\StepExecutionController.cs`, already in the code, not touched). The rest are file-lock MSB30xx errors/warnings in `Sz3D.Presentation.WPF` caused by the running app (8 errors, 68 lock warnings) |
| 2 | `dotnet build src\Sz3D.Presentation.WPF\Sz3D.Presentation.WPF.csproj -p:OutDir=%TEMP%\sz3d_wpfcheck\` | **0 warnings, 0 errors** |
| 3 | `dotnet test tests\Sz3D.Plugins.Algorithms.Tests --no-build --filter "FullyQualifiedName~ImageProcessing\|FullyQualifiedName~AlgorithmPluginTests"` | **58 passed, 0 failed** |
| 4 | `dotnet test Sz3D.sln --no-build` | Core.Infrastructure.Tests 28/28. Plugins.Cameras.Tests 22/22. Plugins.Algorithms.Tests 67/68 (see below). Core.Operators.Tests has no tests |
| 5 | `dotnet build tests\Sz3D.Presentation.WPF.Tests -p:OutDir=%TEMP%\sz3d_wpftests\` + `dotnet test <that dll>` | 0 warnings, 0 errors; **19/19 passed** |

The one failing test, `PlyPointCloudReaderIntegrationTests.ParsesRealAssetFile_WhenPresent`, has nothing to do with this change.
It reads the untracked `assets\text-pointcloud.ply`, and that file's Z range [-0.778, 0.778] falls outside the
test's hard-coded bound of ±0.1. That test and that code were not touched here.

Other checks:
- `OpenCvSharp.dll` and `runtimes\win-x64\native\OpenCvSharpExtern.dll` are present in `src\Sz3D.Plugins.Algorithms\bin\Debug\net10.0-windows\`.
- `Select-String TODO` in `src\Sz3D.Plugins.Algorithms\Image2D\*.cs` returns 0 matches.

## Files changed
- `src\Sz3D.Plugins.Algorithms\Sz3D.Plugins.Algorithms.csproj`: added OpenCvSharp4 + OpenCvSharp4.runtime.win 4.10.0.20241108 and `CopyLocalLockFileAssemblies`.
- `src\Sz3D.Plugins.Algorithms\Image2D\CvImageCodec.cs` (new): ImDecode(AnyColor) / PNG ImEncode / ToGray / OddKernel.
- `src\Sz3D.Plugins.Algorithms\Image2D\Image2DNodeRunner.cs` (new): shared decode → process → encode flow, with error log and passthrough on bad input or failure.
- `src\Sz3D.Plugins.Algorithms\Image2D\ImageProcessingNodes.cs`: implemented GaussianBlur, CannyEdge, Threshold, MeanBlur, MedianBlur, Sharpen, HistogramEqualize, Dilate, Erode, AffineTransform and FindContours. FindContours gained a new `Count` (int) output port. GrayscaleNode is unchanged.
- `src\Sz3D.Plugins.Algorithms\AlgorithmPlugin.cs`: registered the 10 remaining 2D nodes. Existing TypeIds are unchanged.
- `tests\Sz3D.Plugins.Algorithms.Tests\Image2D\ImageProcessingNodesTests.cs` (new)
- `tests\Sz3D.Plugins.Algorithms.Tests\AlgorithmPluginTests.cs` (new)

## Deviations
- The tests use a hand-written `FakeContext` instead of Moq. The plan chose this to match the repo: there is no Moq dependency anywhere, and existing tests use hand-written fakes.
- No commit (as instructed).
