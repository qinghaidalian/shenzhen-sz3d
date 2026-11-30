# PercipioCameraNode optional Trigger and live point-cloud capture

`PercipioCameraNode` now interprets an unconnected `Trigger` as a request for a background capture session, while connected `false` skips capture and connected `true` performs one frame. The session is linked to `NodeEditorViewModel` cancellation, publishes calibrated point clouds through the WPF live-point-cloud service, and keeps the existing node ports and parameters. The added tests cover the unconnected path, both connected trigger values, retry after a failed frame, and publisher begin/publish/end behavior. **Watch for:** **confirmed** a partial native setup failure leaves the node in a state that prevents reconnecting, **confirmed** exceptions from the background capture path can fault the task without reaching the node log, and **likely** the new tests can race with the capture task clearing its internal handle.

**Verdict**: NEEDS_CHANGES

## High-level view

The trigger decision reaches the intended runtime behavior. Missing input starts one reusable continuous session and calls `Connect()` before frame acquisition; connected `false` avoids connection and connected `true` stops a live session before taking one frame. The WPF Stop, new-project, load-project, and window-release paths now cancel the graph-owned token, so the prior uncancelable-session gap is addressed.

The live point-cloud route is wired from the execution context to `LivePointCloudService`, with calibration lookup during connection and a publisher-backed test that exercises stream start, mapped output, and stream end. The public node surface remains unchanged, and the plugin deployment/discovery additions support loading this node from the plugins directory.

The **confirmed** failure-handling gaps are in the new asynchronous path. A connection that opens a device but fails during component setup is treated as established, and unexpected exceptions in the background loop are not logged or recovered. The commit records report successful Release builds and tests, but they are unit/in-process checks rather than a camera/IP integration result.

<details>
<summary>Issues (5)</summary>

1. **Partial connection blocks reconnect** — **confirmed** a failure after device opening leaves `_device` non-null and `_connectionEstablished` true, so later continuous retries skip `Connect()` and repeatedly fetch from a device that never completed setup; reset and dispose the partial session before retrying.
2. **Background acquisition exceptions disappear** — **confirmed** only cancellation is caught around the continuous loop, so an exception from connection, frame conversion, native mapping, or publisher callbacks faults the background task without a node log or recovery; catch and record recoverable failures and define the session cleanup/retry behavior.
3. **Capture-task tests have an asynchronous handoff race** — **likely** tests read `ContinuousCaptureTask` immediately after `ExecuteAsync` returns even though the worker can already have canceled and cleared that field; synchronize on a completion signal or retain the task reference before allowing cancellation.
4. **Connected-transition behavior is untested** — **confirmed** the tests cover connected `false` and `true` only on a fresh node, not after an unconnected session is active; add a test that verifies the transition stops the old session and preserves one-shot gating.
5. **Native point-cloud mapping is unverified** — **confirmed** the point-cloud test replaces `TYMapDepthImageToPoint3d` with an override and the recorded validation has no camera run; add an SDK-backed integration test or explicitly record hardware validation as still pending.

</details>

<details>
<summary>Details</summary>

### Optional Trigger gating and session ownership

`TryReadTrigger` maps the execution context's missing-input exceptions to the optional-port case. The unconnected branch starts `RunContinuousCaptureAsync`, whose first frame goes through `CaptureFrameAsync`; that method calls `Connect()` before fetching. The connected branch first awaits `StopContinuousCaptureAsync`, then preserves the no-connect behavior for `false` and the one-frame behavior for `true`. The declared `Trigger`, `DepthImage`, `ColorImage`, and `IRImage` ports and all camera parameters are unchanged.

The application now passes a linked execution token to nodes and calls `StopExecution()` from the Stop, new, load, clear, and release paths. This connects a UI stop to the camera-owned loop, and the publisher-backed test verifies that the live stream is ended when cancellation occurs. The tests also verify the connected values independently and prove that an unconnected execution invokes the connection seam and performs multiple fetches.

### Partial setup failure and reconnect state

The **confirmed** connection state is set too early. After `OpenDevice` succeeds, `Connect()` assigns `_device` and `_connectionEstablished` before component discovery, component enablement, calibration lookup, and `StartCapture()` complete. Any failure in component discovery, enablement, or capture startup returns an error while retaining that state; calibration lookup records a warning and continues. On the next loop iteration, `CaptureFrameAsync` tests `if (_device == null && !_connectionEstablished)`, which is false for the retained partial device, so it never calls `Connect()` again. `PercipioDevice.FetchFrame()` then reports that the device is not capturing and the loop retries the same invalid session.

The node should only mark the session established after all required setup succeeds. On every setup failure it should stop/dispose the partial device and interface, clear the connection/calibration fields, and let the next retry perform a fresh connection. This is especially relevant to the continuous path because the loop's retry comment promises reconnection for connection-setup failures, but the current state prevents it for failures after device opening.

### Exceptions outside Result-based SDK failures

The **confirmed** exception gap is that `RunContinuousCaptureAsync` catches only cancellation. `BeginExternalPointCloudStream()` is even outside that `try`, while `CaptureFrameAsync` can throw from the native SDK, OpenCV image creation, point-cloud conversion, or the publisher. Such a failure faults the task; `ExecuteAsync` has already returned because it only starts the session, so no graph-level catch records the exception. The `finally` block may end the publisher for failures inside the `try`, but the user receives no camera-node error and no retry follows.

The loop needs an exception boundary that logs the failure through `context.LogError` and distinguishes cancellation from recoverable capture/setup failures. If the intended policy is to keep the stream alive, the exception path must reset the device before retrying; otherwise it should leave a visible terminal error and a clean stopped state.

### Test coverage and validation evidence

The plugin tests exercise the trigger predicate and runtime seams without hardware. `TriggerNotConnected_ExecutesContinuousCaptureUntilCanceled` observes one connection and two fetches, `ConnectedTriggerFalse_DoesNotConnectOrCapture` verifies the disabled branch, and `ConnectedTriggerTrue_ConnectsAndCapturesOneFrame` verifies one-shot behavior. The point-cloud test uses a fake publisher and an injected mapper, so it checks publisher lifecycle and output routing but deliberately bypasses the real `TYMapDepthImageToPoint3d` call. **Confirmed:** this leaves the native mapping ABI and real camera depth data unverified. **Confirmed:** there is no test for a continuous session followed by a connected `false` or `true` execution, which is the transition that exercises the stop-before-triggered-capture rule.

The latest implementation commit records a Release plugin build passing with two existing warnings, eight plugin tests passing, a Release WPF build passing, and 85 WPF tests passing. Earlier commits record six and three plugin tests respectively, with the corresponding Release verification. No build or test command was rerun for this review, as requested; the records provide build/test evidence but not a live camera/IP acquisition result.

The **likely** test race can lose its observation handle. The tests cancel from inside the fetch or publish callback, then read `node.ContinuousCaptureTask`; the worker's `finally` can set that property to `null` before the assertion reads it. A completion event or a task reference captured before cancellation would make these tests deterministic.

</details>

<details>
<summary>File Map</summary>

- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs` — optional-trigger gating, continuous capture, cancellation, calibration, point-cloud publishing, and retry loop.
- `src/Sz3D.Plugins.Percipio/PercipioDevice.cs` — deferred frame-buffer release and calibration retrieval.
- `src/Sz3D.Plugins.Percipio/PercipioFrame.cs` — depth-buffer access and frame-owned buffer release.
- `src/Sz3D.Core.Infrastructure/Contracts/ILivePointCloudPublisher.cs` — external live point-cloud publisher contract.
- `src/Sz3D.Presentation.WPF/Services/LivePointCloudService.cs` — external stream lifecycle and renderer forwarding.
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs` — graph cancellation and live sink propagation.
- `src/Sz3D.Presentation.WPF/ViewModels/MainViewModel.cs` — UI stop and project-lifecycle cancellation wiring.
- `tests/Sz3D.Plugins.Percipio.Tests/PercipioCameraNodeTests.cs` — trigger, continuous capture, retry, and point-cloud publisher tests.
- `tests/Sz3D.Presentation.WPF.Tests/ViewModels/MainViewModelRunGuardTests.cs` — graph cancellation test.
- `src/Sz3D.Plugins.Percipio/Sz3D.Plugins.Percipio.csproj` and `src/Sz3D.Presentation.WPF/Services/NodeLibrary.cs` — plugin deployment and discovery from the plugins directory.

Full committed change: `git diff db94dbf..HEAD`; workspace comparison: `git diff db94dbf`.

</details>
