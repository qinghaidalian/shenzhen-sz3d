# Runner-owned Mat lifetimes and FindContours `Invert` polarity

This pass fixes findings 1 and 2 from the previous review. `Image2DNodeRunner` now allocates the result Mat itself and passes it to each node as `(src, dst)`, so `dst` is disposed on success, on OpenCV failure and on cancellation. A second runner overload carries the shared skeleton (decode, bad-input fallback, non-OCE catch with passthrough) for multi-output nodes, and `FindContoursNode` uses it with its 3-port fallback. `CvImageCodec.ToGray` now writes into a Mat the caller owns, so every intermediate is a `using` local created before the Cv2 call that fills it. `FindContoursNode` gets a `bool Invert` parameter that switches Otsu to `BinaryInv`. Behaviour is otherwise unchanged: PNG output, logged passthrough, OCE propagates.

Watch for: nothing blocking. The new exception-path test only covers the single-output runner path (confirmed), and it gets OpenCV to throw with `KernelSize = int.MaxValue`, which depends on OpenCV's validation (likely brittle).

**Verdict**: APPROVED

## High-level view

Ownership is now consistent across all eleven OpenCV nodes. The runner owns `source` and `dst`. Each lambda owns only its own intermediates: gray conversions, the Sharpen kernel, YCrCb plus the Split planes plus the merge buffer, structuring elements, the rotation matrix, and the contour overlay and mask. All of these are `using` locals or sit in a `finally` block. I checked every node and found no remaining path where a native Mat is left to the finalizer. Contours and hierarchy come back as managed `Point[][]` / `HierarchyIndex[]`, so they need no disposal.

`Invert` picks `BinaryInv | Otsu` over `Binary | Otsu`. The class summary and the property doc describe the polarity in Chinese. The bool claim holds up. `ParameterViewModel.IsBool`/`BoolValue` drive a CheckBox in `MainWindow.xaml`. `.sz3d` stores `bool.ToString()` and loads it back through `Convert.ChangeType`. Older projects without the key keep `false`, which preserves current behaviour.

The new tests cover the requested cases: dark-on-white with `Invert` gives Count 1 and a mask within ±20 px of 1500, `Invert=false` gives a different result, and an OpenCV failure leads to one logged error plus the same input byte[] instance. The build has only copy-lock errors (MSB3027/3021, caused by the running WPF app) and zero CS errors. The 60 targeted tests pass. I did not re-run either.

<details>
<summary>Issues (3)</summary>

1. **Multi-output exception path untested** — the 3-port fallback for a decodable image whose processing throws in `FindContoursNode` has no test. Only the bad-decode path is covered. Add a case if a cheap failure trigger exists. Non-blocking.
2. **Failure trigger relies on OpenCV internals** — `MedianBlurNode { KernelSize = int.MaxValue }` passes today. If a future OpenCvSharp handles or clamps it differently, the test breaks or slows down. A fake/unsupported input that throws deterministically would be more stable. Non-blocking.
3. **Redundant `= false` initializer on `Invert`** — cosmetic, and it doesn't match the other bool defaults in the codebase. Optional.

</details>

<details>
<summary>Details</summary>

### Ownership split between runner and node lambdas

```
Run(ctx, name, port, (src, dst) => ..., ct)
  └─ Run(ctx, name, process: src => { using result; lambda(src, result); SetOutput(PNG) },
         fallback: input => SetOutput(port, input), ct)
       ├─ ct.ThrowIfCancellationRequested(); input = GetInput("Image")
       └─ try { using source = Decode(input); null → LogError + fallback; process(source) }
          catch (non-OCE) → LogError + fallback
```

`Decode` disposes the empty Mat that `ImDecode` returns for garbage bytes, so the bad-input path is leak-free too. In HistogramEqualize, a throw from `Split` itself allocates no planes. A throw from `EqualizeHist`, `Merge` or `CvtColor` disposes all three planes plus `merged` and `ycrcb`. AffineTransform's `Scale <= 0` guard runs before the runner, allocates nothing, and keeps the previous ct check and logged passthrough. FindContours allocates `gray`, `binary`, `overlay` and `mask` as `using` locals in that order. A throw after `SetOutput("Image", …)` but before `Count` is set gets overwritten by the fallback, so ports never mix partial results with passthrough.

### Invert test semantics

With `Invert=false` on a white background with a dark rectangle, Otsu marks the background as foreground. The external contour then covers the whole frame and the mask fills about 16384 px. `NotInRange(1500 ± 20)` therefore checks a real polarity difference, not just "something changed" (confirmed by reasoning; consistent with the recorded pass).

### Test gaps

The exception-path test runs only through the single-output overload. `FindContoursNode` has no test for "decoded fine, then OpenCV threw" with the 3-port fallback. The disposal behaviour itself can't be observed from tests. This is expected for native-handle lifetimes, and the code reading above is the evidence.

</details>

<details>
<summary>File map</summary>

- `src/Sz3D.Plugins.Algorithms/Image2D/Image2DNodeRunner.cs` — runner owns `dst`; new multi-output overload with a caller-supplied fallback.
- `src/Sz3D.Plugins.Algorithms/Image2D/CvImageCodec.cs` — `ToGray(source, destination)` writes into a caller-owned Mat.
- `src/Sz3D.Plugins.Algorithms/Image2D/ImageProcessingNodes.cs` — all OpenCV nodes moved to the `(src, dst)` lambda with `using` intermediates; `FindContoursNode.Invert` added.
- `tests/Sz3D.Plugins.Algorithms.Tests/Image2D/ImageProcessingNodesTests.cs` — Invert polarity test and OpenCV-failure passthrough test.

Full diff: `git -C d:\kiro\Sz3D diff` plus the untracked files under `src/Sz3D.Plugins.Algorithms/Image2D/` and `tests/Sz3D.Plugins.Algorithms.Tests/`.

</details>
