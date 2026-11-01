# C++ operator SDK with a unified C#/C++ parameter panel

The change adds a header-only C++ SDK (`src/Sz3D.Native.Sdk`, `sz3d/sdk.hpp`) and an example CMake operator library (`src/Sz3D.Native.Algorithms`, four operators plus a test-operators DLL). Together they are the dedicated `Sz3D.*` C++ project the user asked for. Operators describe their ports and parameters through a CRTP `Spec<D>` builder. The SDK serializes that description to JSON behind an 8-function C ABI. A new bridge plugin, `Sz3D.Plugins.Native`, loads `plugins\native\Sz3D.Native.*.dll`, parses the descriptor into a new Core-level `ParameterDescriptor`/`INodeParameterSource` model, and wraps each operator as a `NodeBase`. C# `[NodeParameter]` properties go through a reflection adapter into the same model, and one set of type-driven DataTemplates renders both, which covers the user's "WPF supports both kinds" request. `MainWindow.xaml` is untouched (plan decision 1). A code-behind binder swaps in the new template selector at runtime.

Watch for: panel visuals, the slider, the browse dialog, 3D/2D results, bad-DLL startup and accessibility still need manual UI checks. A second native DLL is not copied to `plugins\native\` unless someone edits `Sz3D.Native.targets` (confirmed, documented). Neither blocks.

**Verdict**: APPROVED

## High-level view

On the C++ side, an operator is one class with a static `define(Spec&)` that binds parameters to member fields with display name, range, step, unit, group and description. One `SZ3D_DEFINE_PLUGIN` line per DLL generates every export, with a `noexcept` catch chain that maps C++ exceptions to status codes.

On the WPF side, the parameter panel now depends only on `INodeParameterSource`. C# nodes get a `ReflectionParameterSource` whose conversion and failure messages match the old `ParameterViewModel` word for word, and regression tests pin that down. Native nodes cache values on the managed side and send them to the native instance at execution time: everything on the first run, only changed values after that. Editor choice follows the descriptor kind, so a C# property with `[NodeParameter(Minimum=…, Maximum=…)]` or `IsFilePath=true` gets the same slider or browse editor as a C++ parameter. Existing C# operators were left unchanged and keep text boxes. The one exception is enum properties (e.g. `Camera2DConnectNode.Pattern`), which now show as combo boxes.

Native instances are created lazily, executions are serialized per node, and `Dispose` (wired into `DeleteNode`/`Clear`) never blocks. A `SafeHandle` refcount delays `sz3d_destroy` until the in-flight call has finished. When CMake is missing or configuration fails, the build only warns (SZ3D001/002). A real C++ compile error fails the build with SZ3D003 unless `Sz3DNativeBuildErrorsAsWarnings=true` is set.

Verification re-run for this review: `dotnet build Sz3D.sln` passes with 0 errors (the only warning is the existing CS9113 in an untouched file). `dotnet test Sz3D.sln --no-build` passes everywhere (Native 184/184, Core.Infrastructure 84/84, WPF 84/84, Cameras 22/22) except the known `PlyPointCloudReaderIntegrationTests.ParsesRealAssetFile_WhenPresent` failure. That test reads the user's untracked `assets/text-pointcloud.ply` and its source is not in the diff. Protected files are intact: the AxisGizmo.cs and text-pointcloud.ply SHA256 values match D13, and `git diff -U0 MainWindow.xaml` is byte-identical to `mainwindow-baseline.diff` (`fc /b`: no differences).

<details>
<summary>Issues (5)</summary>

1. **Manual UI acceptance outstanding**: acceptance items 5–11 and 13 plus NFR-5 accessibility only have automated coverage at the VM/descriptor level. Run the checklist at the end of verification.md in the running app before shipping.
2. **Hard-coded native DLL copy list**: `Sz3DIncludeNativeBinaries` only copies `Sz3D.Native.Algorithms.dll/.pdb`, so a new operator DLL silently never reaches `plugins\native\`. Use a wildcard over `$(Sz3DNativeBinDir)Sz3D.Native.*.dll` that excludes the testops DLL, or at least warn.
3. **Template binder keyed on a binding-path string**: `ParameterPanelTemplateBinder` matches `ItemsSource` path `"Parameters"` exactly. If that binding in MainWindow.xaml is ever rewritten, the panel falls back to the old template with only a render-log warning. Add a code comment in MainWindow.xaml.cs pointing at this dependency, or a test that loads the real window's panel.
4. **Existing C# operators don't use the new metadata**: `LoadImageNode.FilePath` still shows as a plain text box, and no existing C# parameter has a slider. That follows the plan's rule against touching operator sources. Opting them in (`IsFilePath`, ranges) is a follow-up.
5. **Silent catch in `ParameterViewModel.Decimals`**: `catch (OverflowException) { return 0; }` neither logs nor rethrows, which breaks the letter of the coding-standards rule. Replace it with a range check before the `decimal` cast, or add a comment justifying it.

</details>

<details>
<summary>Details</summary>

### Parameter flow from C++ and C# into one panel

```
C++ Spec<D> ──describe()──► JSON ──NativeDescriptorParser──► ParameterDescriptor ─┐
C# [NodeParameter] ──ReflectionParameterSource──────────────► ParameterDescriptor ─┼─► ParameterViewModel ─► EditorKind ─► DataTemplate
                                                                                  │
NativeOperatorNode : INodeParameterSource ◄──── SetValue/GetValue (string) ───────┘
```

The descriptor JSON emits `default` after a parse→format round trip, so the C# side receives an already normalized default. The SDK's `apply_defaults` overwrites member initialisers on every new instance, which makes the `= 0` / `= false` initialisers in operator headers (e.g. `keep_color_ = false` in `VoxelDownsample.hpp`) misleading as documentation. `.sz3d` persistence still goes through the `SerializedValue` string channel, and `NativeNodeProjectRoundTripTests` covers the in-memory and file round trips. Opening a project with a native TypeId on a machine without the DLL should go through the existing "unknown node type" warning path, but no test covers that for native TypeIds (likely fine; not verified at runtime).

### Template swap without editing MainWindow.xaml

`ParameterPanelTemplateBinder.Apply` walks the logical tree under the properties anchorable to the first `ItemsControl` bound to `Parameters`, clears its inline `ItemTemplate`, and sets the selector. The swap survives AvalonDock layout restore because `LoadLayout` reattaches the same cached content objects. The dependency on the literal binding path is invisible from MainWindow.xaml. If the binding is changed to, say, `Editor.SelectedNode.Parameters`, the panel quietly goes back to the old TextBox/CheckBox template: every C++ parameter becomes a text box, the binder returns `false`, and the render log gets one warning line (likely, by construction). Unit tests cover the binder against a synthetic tree only.

### Native node lifecycle and concurrency

UI-thread `SetValue` takes only `_paramsGate`, never the execution `_gate`, so a slow native call doesn't block the property panel. The `_isRunning` guard in `MainViewModel` keeps New/Open (and therefore `Clear()`) from disposing nodes mid-run. `DeleteNode` has no such guard. A delete during a run is safe only because the running call holds `DangerousAddRef` on the handle, after which the node rejects further executions with `ObjectDisposedException`. Tests cover all three Dispose races with the fake library.

### Native DLL deployment

The copy step names `Sz3D.Native.Algorithms.dll` explicitly (confirmed, `Sz3D.Native.targets`). Developer guide §2.3 tells authors to add a second DLL with `sz3d_add_operator_library` and then hand-edit the targets file. Without that edit, CMake builds the DLL but it never reaches `plugins\native\` and never shows up in the operator list. Nothing reports the gap, because the provider only sees what is in the directory. Separately, verification shows that `/p:TreatWarningsAsErrors=true` does not promote SZ3D001 while `-warnaserror` does. The guide documents this, but it differs from what D15 expected.

### Test coverage

Coverage spans the SDK CTest self-test (de-DE locale parsing, enum case, last-error semantics), FsCheck codec properties, ABI layout, descriptor-parser negatives, fake-library node tests (push diff, retries, Dispose races, invalid outputs, count==0), and real-DLL integration. In this review's run the native integration tests executed instead of being skipped (184/184).

Not tested: rendering of the five editor templates inside the real MainWindow (only the selector and binder are unit tested), slider drag against a live `Slider`, the real `OpenFileDialog`, loading a `.sz3d` with native TypeIds when the DLL is missing, and Release-mode performance against the 50 ms NFR-1 target (only Debug numbers are recorded).

</details>

<details>
<summary>File map</summary>

- `src/Sz3D.Native.Sdk/**`: header-only SDK (`abi.h`, `operator.hpp`, `param_spec.hpp`, `plugin.hpp`, `registry.hpp`, `types.hpp`, JSON writer, locale-free parser), CMake helper `sz3d_add_operator_library`, CTest self-test.
- `src/Sz3D.Native.Algorithms/**`: example DLL (VoxelDownsample, PassThroughFilter, ImageThreshold, XyzFileReader), `Plugin.cpp`, test-ops DLL, CMake presets.
- `src/Sz3D.Plugins.Native/**`: bridge plugin (interop structs, `NativePluginLibrary`, descriptor DTOs and parser, marshalling, `NativeOperatorNode`, `NativeOperatorProvider`), MSBuild props/targets.
- `src/Sz3D.Core.Infrastructure/Contracts/*`: `ParameterKind`, `ParameterDescriptor`, `INodeParameterSource`, `IDynamicOperatorProvider`, `OperatorDiscoveryContext`, `OperatorDiagnostic`; `NodeParameterAttribute` gains optional metadata.
- `src/Sz3D.Core.Infrastructure/Parameters/*`: `ParameterValueCodec`, `ReflectionParameterSource`, `NodeParameterSources`.
- `src/Sz3D.Presentation.WPF/ViewModels/ParameterViewModel.cs`: rewritten on top of `INodeParameterSource` (EditorKind, slider, options, browse, group header).
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`: unified parameter source, group headers, dialog injection, Dispose on delete and clear.
- `src/Sz3D.Presentation.WPF/ViewModels/MainViewModel.cs`: run re-entrancy guard, catalog diagnostics in the log.
- `src/Sz3D.Presentation.WPF/Services/NodeLibrary.cs`, `OperatorCatalogBuilder.cs`: lazy thread-safe catalog with dynamic providers, diagnostics instead of bare catches.
- `src/Sz3D.Presentation.WPF/Services/(I)FileDialogService.cs`: `OpenFile(title, filter, initialPath)`.
- `src/Sz3D.Presentation.WPF/Views/Parameters/*`, `App.xaml`, `MainWindow.xaml.cs`: editor templates, selector, runtime template binder.
- `Sz3D.sln`, csproj files, `.gitignore`: new projects, references, `artifacts/` ignored.
- `docs/C++算子开发指南.md` (new), `docs/算子调用流程.md` (§7 appended).
- `tests/**`: new Native test project, Core parameter tests, WPF VM/selector/catalog/round-trip tests.

Full diff: `git diff` plus `git status --short -uall` in `d:\kiro\Sz3D` (excluding baseline items: MainWindow.xaml's 3 user hunks, `Views/AxisGizmo.cs`, `assets/text-pointcloud.ply`).

</details>
