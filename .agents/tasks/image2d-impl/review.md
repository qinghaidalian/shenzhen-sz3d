# OpenCvSharp implementations for the 2D image processing nodes

The change replaces the passthrough TODO stubs in `ImageProcessingNodes.cs` with real OpenCvSharp algorithms: GaussianBlur, Canny, Threshold, MeanBlur, MedianBlur, Sharpen, HistogramEqualize, Dilate, Erode, AffineTransform and FindContours. The approach centres on two new internal helpers. `CvImageCodec` converts between encoded image bytes and 8-bit `Mat` (decode with `AnyColor`, always encode PNG). `Image2DNodeRunner` holds the shared decode → process → encode → log-and-passthrough flow, so each single-output node is just a lambda. FindContours gains an additive `Count` (int) port, and the 10 remaining 2D nodes are registered in `AlgorithmPlugin.NodeTypes` with no change to existing TypeIds. Verification evidence exists: a 0-error compile, 58/58 targeted tests passing, and one unrelated pre-existing PLY test failure.

Watch for: a `dst` Mat leaks to the finalizer when an OpenCV call throws inside a node lambda (confirmed, minor). FindContours assumes a bright foreground on a dark background (confirmed, behavioural caveat). The color/rotation tests check only shape, not effect (confirmed, coverage gap). None of these blocks the change.

**Verdict**: APPROVED

## High-level view

Every single-output node goes through `Image2DNodeRunner.Run`, which keeps the existing `GrayscaleNode` convention. The cancellation check and `GetInput` sit outside the try block, so an unwired input still surfaces as an engine error. Undecodable or empty input logs an error and passes the input through. Any non-cancellation exception does the same. No catch is empty. The output port format stays "encoded image file bytes", and PNG output keeps it compatible with `ImageHelper.BytesToBitmap` and with chaining into other nodes.

Each OpenCV call matches the plan. Threshold and Canny convert to gray first. MedianBlur and GaussianBlur force odd kernels ≥3 and ≥1 respectively. Sharpen uses the identity-plus-Laplacian kernel. Color equalization runs only on the Y channel of YCrCb. Dilate and Erode use a rect structuring element with clamped iterations. AffineTransform rotates about the centre at the input size and rejects Scale≤0. FindContours sets all three ports on both the success path and the fallback path. Mats are scoped with `using`, except result Mats inside lambdas on the exception path.

The csproj change mirrors `Sz3D.Plugins.Cameras.csproj`: the same OpenCvSharp4 4.10.0.20241108 pin and `CopyLocalLockFileAssemblies`. This avoids a version split now that the WPF app references both plugins.

Tests use the repo's hand-written `FakeContext` convention. They cover output format and size for all 12 nodes, the semantic effect for most nodes, parameter sanitization, passthrough on bad input, cancellation, and registry integrity. The weaker spots are color equalization, rotation, and the positive-strength paths of the blur and sharpen nodes, where only shape or "no error" is asserted.

<details>
<summary>Issues (5)</summary>

1. **Result Mat leak on OpenCV exception** — In each lambda, `var dst = new Mat()` is created before the Cv2 call. If that call throws, `dst` never reaches the runner's `using` and is freed only by the finalizer. Allocate inside a try, or dispose on failure. Non-blocking.
2. **FindContours foreground polarity** — Binary|Otsu treats bright pixels as foreground. A dark part on a bright background therefore gives one image-border contour. Document this in the node summary, or add an `Invert` parameter later. Non-blocking.
3. **Weak assertions for color/rotation/positive-strength paths** — `HistogramEqualize_Color` checks only the channel count, `Rotate90` checks only the size, and Gaussian/Mean/Sharpen with s>0 check only "no error". Add one effect assertion each, for example that rotate-90 of an asymmetric pattern changes pixels and that Sharpen s>0 raises edge contrast. Non-blocking.
4. **Unreachable BGRA branch in ToGray** — `Decode` uses `AnyColor`, which drops alpha, so the 4-channel branch of `CvImageCodec.ToGray` is never hit by node paths. Either keep it as a defensive branch with a note, or remove it. Cosmetic.
5. **FindContours fallback puts the color image on the mask port** — On failure, `Contours` receives the original (possibly 3-channel) input and not a mask. Consider emitting an empty 8UC1 mask when the input decodes, or document the behaviour. Non-blocking.

</details>

<details>
<summary>Details</summary>

### Shared runner and the error/passthrough contract

```
byte[] ─▶ Image2DNodeRunner.Run
           ├─ ct.ThrowIfCancellationRequested()   (outside try → propagates)
           ├─ ctx.GetInput("Image")               (outside try → unwired = engine error)
           └─ try
               ├─ CvImageCodec.Decode ── null ─▶ LogError + SetOutput(input)
               ├─ process(src) → result Mat
               └─ SetOutput(EncodePng(result))
              catch (not OCE) ─▶ LogError + SetOutput(input)
```

FindContours repeats this skeleton by hand because it has three outputs, and its `SetFallback` sets `Image`, `Contours` and `Count=0`. On failure, `Contours` therefore carries the original color image and not a mask. That matches the passthrough convention, but a downstream consumer that expects a single-channel mask gets a 3-channel image.

The leak in Issue 1 is concrete in every lambda, for example:

```csharp
var dst = new Mat();
Cv2.GaussianBlur(src, dst, new OpenCvSharp.Size(k, k), 0); // throws → dst orphaned
return dst;
```

`Mat` has a finalizer, so this is delayed release and not a permanent leak. It only matters for repeated failures on large frames in a looped graph. Pathological parameters, such as `KernelSize = int.MaxValue` overflowing in `OddKernel`, also end up on this exception path. They are logged and passed through, and they don't crash the run.

### FindContours output design

The node keeps `Contours` as `byte[]` and repurposes it as a filled mask, so saved connections to that port stay valid. The new `Count` port is additive. The polarity caveat in Issue 2 follows from `ThresholdTypes.Binary`, which marks above-threshold pixels as foreground. A typical "dark part on a light conveyor" frame yields one contour that hugs the image border, and the MinArea filter keeps it.

### Test coverage

Most assertions check what the algorithm actually did. Threshold must produce exactly {0, MaxValue}. MedianBlur must remove a salt pixel. Dilate and Erode must change the nonzero count. Sharpen s=0 and an identity affine must be pixel-exact. FindContours must filter by MinArea, both by count and by mask area.

Not tested: whether color equalization and rotate-90 change any pixels, whether Gaussian, Mean or Sharpen (s>0) change any pixels, the AffineTransform exception path, the FindContours exception path, 16-bit or alpha PNG inputs, and the dark-object-on-light-background case for FindContours.

</details>

<details>
<summary>File map</summary>

- `src/Sz3D.Plugins.Algorithms/Image2D/ImageProcessingNodes.cs`: 11 stubs implemented with OpenCvSharp; FindContours gains a `Count` port; doc comments added.
- `src/Sz3D.Plugins.Algorithms/Image2D/CvImageCodec.cs` (new): decode/encode PNG/ToGray/OddKernel.
- `src/Sz3D.Plugins.Algorithms/Image2D/Image2DNodeRunner.cs` (new): shared decode → process → encode with error passthrough.
- `src/Sz3D.Plugins.Algorithms/AlgorithmPlugin.cs`: registers the 10 additional 2D node types.
- `src/Sz3D.Plugins.Algorithms/Sz3D.Plugins.Algorithms.csproj`: OpenCvSharp4 + runtime.win 4.10.0.20241108, CopyLocalLockFileAssemblies.
- `tests/Sz3D.Plugins.Algorithms.Tests/Image2D/ImageProcessingNodesTests.cs` (new), `tests/Sz3D.Plugins.Algorithms.Tests/AlgorithmPluginTests.cs` (new).

Full diff: `git -C d:\kiro\Sz3D diff` plus the untracked files listed above.

</details>
