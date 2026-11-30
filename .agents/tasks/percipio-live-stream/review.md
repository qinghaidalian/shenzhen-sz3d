# Percipio GM461-E1 live point-cloud session lifetime

The implementation moves continuous Percipio acquisition into a node-owned session that survives `ExecuteAsync` returning, while the graph still completes normally and the UI remains responsive. `IExecutionSessionController` gives the editor and application cleanup paths a non-blocking stop request; the camera task owns cancellation, publisher shutdown, and device disconnect. `LivePointCloudService` registers external sessions before scheduling capture, rejects superseded frames, and now rechecks the session when a queued UI callback runs. **Watch for:** **confirmed** the commit validation record reports no real GM461-E1/WPF hardware run, so the field behavior and actual 3D rendering still require manual validation; this is documented and is not a code defect.

**Verdict**: APPROVED

## High-level view

The graph boundary no longer controls the camera stream lifetime. The node's independent cancellation source keeps acquisition alive after the node reports completion, while explicit stop and disposal retain asynchronous device cleanup.

The existing point-cloud route remains in place: the camera publishes through the injected external publisher, `LivePointCloudService` marshals frames to the UI, and `MainWindow.UpdateLiveCloud` updates the existing geometry. Session IDs and execution-time validation prevent an old frame from repopulating the view after StopAll or a newer camera session.

Stop, New, Load, node deletion, and window closing all request node-owned session cancellation. The application cleanup paths also invalidate the UI publisher immediately, while node deletion relies on the node's asynchronous finalizer. The focused tests cover the post-`ExecuteAsync` lifetime, explicit termination, queued-frame suppression, and application cleanup routing without adding a public point-cloud port or blocking the UI thread.

<details>
<summary>Issues (0)</summary>

</details>

<details>
<summary>Details</summary>

### Detached camera session and cancellation ownership

`PercipioCameraNode` creates a session-specific `CancellationTokenSource` instead of linking the continuous loop to the graph execution token. `StartContinuousCaptureAsync` begins the external publisher before scheduling the worker with `CancellationToken.None`, so the publisher is active before `ExecuteAsync` returns. The graph token still prevents a canceled execution from starting a new session, while `RequestStop` cancels the node-owned token after startup.

The worker keeps retrying connection and frame acquisition, records non-cancellation failures, and releases each frame in a `finally` path. Its session cleanup ends the external publisher and disconnects the device. `Dispose` cancels without synchronously awaiting the worker and schedules final disconnect after the task exits, which preserves the WPF thread's responsiveness while retaining native-resource cleanup.

The camera tests verify the required boundary directly: a trigger-less `ExecuteAsync` returns with an incomplete continuous task, and a subsequent `RequestStop` lets that task finish. The mapped-cloud test also verifies one publisher begin/end pair and frame publication after an explicit stop. The tests use SDK seams rather than claiming real-camera behavior.

### External publisher handoff and existing 3D rendering

The camera remains a producer of the existing thread-neutral `PointCloud` type. `LivePointCloudService` marks an external session active before capture, assigns it a session ID, drops frames from an inactive or superseded session, and forwards accepted frames through the existing marshal callback. The renderer is still injected by `MainWindow`, so no new operator connection or public point-cloud port is required.

The queued callback now validates the same session under `_gate` immediately before invoking the renderer. This closes the ordering window in which a frame could pass the producer-side check, then run after `StopAll` had cleared the stream. `StopAll` also invalidates the active session immediately and emits the stopped state, while a later node `EndExternalPointCloudStream` becomes an idempotent no-op for that already-invalidated session.

`LivePointCloudServiceTests` cover normal external forwarding, late frames after StopAll, and a frame that was queued before StopAll. The application cleanup theory test exercises Stop, New, Load, and shutdown through an active fake publisher, verifies the end/disconnect actions, and drains queued callbacks to assert that no cloud reaches the renderer after cleanup.

### Cleanup topology and user-visible lifecycle

`NodeEditorViewModel.StopExecution` cancels graph execution and requests stop from every current node implementing `IExecutionSessionController`. `MainViewModel` uses that path for Stop, New, Load, resource release, and the window's Closing handler; node deletion also requests stop before disposing the removed instance. The camera's stop request does not wait for native capture to return, and Stop/New/Load/closing clear the UI stream state immediately, so these paths do not solve the symptom by blocking the UI.

The implementation retains the configured `DeviceIP` parameter and the existing GM461-E1 SDK/native ABI work. The lifecycle changes do not add a point-cloud port or alter the existing `MainWindow` geometry path. The validation record reports successful Release builds for the plugin, WPF project, and solution, deployed Percipio native DLLs, 12 Percipio tests, 94 WPF tests, and 469 solution tests. This review did not rerun those commands, as requested.

The validation record explicitly states that real GM461-E1 hardware and WPF interaction were not performed. That leaves manual confirmation of connection, sustained SDK frames, calibrated point-cloud visibility, and stop-time native release as an acceptance step, not an automated-review failure.

</details>

<details>
<summary>File map</summary>

- `src/Sz3D.Core.Infrastructure/Contracts/IExecutionSessionController.cs` — defines the non-blocking node-session stop contract.
- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs` — owns the detached continuous-capture task, cancellation, publisher lifetime, and device cleanup.
- `src/Sz3D.Presentation.WPF/Services/LivePointCloudService.cs` — manages external stream sessions and UI callback invalidation.
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs` — routes stop requests through graph and node lifecycle paths.
- `src/Sz3D.Presentation.WPF/ViewModels/MainViewModel.cs` and `MainWindow.xaml.cs` — stop streams on user cleanup and window closing.
- `tests/Sz3D.Plugins.Percipio.Tests/PercipioCameraNodeTests.cs` — proves capture survives `ExecuteAsync` and ends after explicit stop.
- `tests/Sz3D.Presentation.WPF.Tests/Services/LivePointCloudServiceTests.cs` — covers external session forwarding and queued-frame suppression.
- `tests/Sz3D.Presentation.WPF.Tests/ViewModels/MainViewModelRunGuardTests.cs` — covers application cleanup routing for Stop, New, Load, and shutdown.

Full implementation diff: `git diff feature-Dev..HEAD` from the repository root.

</details>
