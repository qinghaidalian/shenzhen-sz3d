# Binary + ASCII PLY parsing for LoadPointCloudNode

Adds `PlyPointCloudReader`, a standalone static parser that reads `format ascii 1.0` and `binary_little_endian 1.0` PLY files into the project's SOA `PointCloud` model, and wires `LoadPointCloudNode` to route `.ply` files (or files with a `ply` magic header) to it while keeping the existing `LoadXyz` text path intact. The header is consumed byte-by-byte so the payload offset lands exactly on the first vertex; the payload is then read field-by-field in declared property order, with unrecognized fields skipped by byte width to avoid misalignment. This fixes the original bug where a binary PLY was fed line-by-line into the text parser and produced zero points (blank view). The 5M-point binary asset motivating the change parses to `Count == 5,000,000` with RGB populated.

Watch for: nothing blocking. One **possible** behavioral note — an ASCII payload that is shorter than the declared `element vertex N` throws (good), but a payload with *more* lines than `N` is silently truncated at `N` (confirmed, and arguably the correct choice). No security surface is touched (local file read only).

**Verdict**: APPROVED

## High-level view

The parser splits cleanly into header parsing and payload parsing. Header parsing reads one byte at a time, tracking a running `consumed` counter so the payload start is byte-exact rather than guessed — this is what makes the 261-byte header of the real asset line up correctly. It rejects `binary_big_endian` with a clear Chinese `NotSupportedException` rather than silently misreading, and rejects missing `format`, missing `element vertex`, and missing `end_header` with `InvalidDataException`.

Payload parsing is driven entirely by the ordered property list, so alpha, intensity, or normal fields interleaved with coordinates and color are read or skipped by their declared byte width with no field drift. Binary reads rely on `BinaryReader` being little-endian on the host, which the plan correctly notes is always true on Windows x64/ARM64 — the only supported target. Preallocated `float[N]`/`byte[N]` arrays satisfy the 5M-point performance requirement with no per-point list growth.

Routing in `LoadPointCloudNode` is extension-first with a magic-byte fallback, and the exception handler logs via `ctx.LogError` then rethrows, so failures are recorded rather than swallowed. The output port and `LoadXyz` are unchanged. The render chain, normalization, LOD, `ILivePointCloudSink`, `LoadNode`, and the generator script are all untouched, confirmed against the commit's file stat.

Test coverage is strong: eight unit tests over in-memory streams cover binary+RGB, ASCII, extra-field alignment (alpha and normals+color), and the four bad-input throws; two Integration-trait tests parse the real 5M asset and assert through both the reader and the node, skipping (not failing) when the asset is absent.

<details>
<summary>Issues (1)</summary>

1. **ASCII over-length payload truncated silently** (possible) — a `.ply` ASCII body with more vertex lines than the declared `element vertex N` stops at `N` without warning. This matches the PLY spec (N is authoritative) so it is acceptable, but a `LogWarning` on trailing data would aid debugging. Non-blocking.

</details>

<details>
<summary>Details</summary>

## Byte-exact header parsing and payload offset

`ParseHeader` reads the stream one byte at a time, accumulating a `consumed` counter and splitting on `\n` (stripping an optional trailing `\r`). When it hits `end_header`, `consumed` is exactly the payload offset, and the stream position is left on the first payload byte. Both the binary and ASCII readers then wrap that same stream from its current position — `BinaryReader` and `StreamReader` respectively, both with `leaveOpen: true`. This is the mechanism that makes the real asset's 261-byte header align precisely; it was verified against the asset (75,000,261 bytes = 261 header + 5,000,000 × 15 payload).

The first-line `ply` check, `comment` skipping, and the `format`/`element`/`property`/`end_header` dispatch are all guarded. Non-vertex elements (e.g. `face`) flip `ignoreFollowingProperties` so their list properties are not folded into the vertex layout, and a `list` property on the vertex element throws `NotSupportedException` rather than corrupting the stride.

## Property-order-driven field reads without misalignment

The vertex loop iterates the ordered `Properties` list for every vertex, dispatching on `PlyRole`. Recognized roles (x/y/z, red/green/blue with r/g/b aliases, nx/ny/nz) are read by their declared `PlyType`; everything else is skipped by `ByteWidth` via `SkipBytes`, which seeks when the stream is seekable and otherwise reads-and-discards with a short-read guard. Type width mapping covers char/uchar(1), short/ushort(2), int/uint/float(4), double(8). The `BinaryLittleEndian_ExtraAlphaProperty_NoFieldMisalignment` and `BinaryLittleEndian_NormalsAndColors_ReadInDeclaredOrder` tests exercise exactly the interleaving that would expose a stride bug, and assert coordinates, normals, and color land correctly.

## SOA output and preallocation

Output is the exact project `PointCloud` (`float[] X/Y/Z` required, `byte[]? R/G/B` and `float[]? NX/NY/NZ` optional). Color and normal arrays are allocated only when the corresponding properties are declared, so a coordinate-only cloud returns `R == null` as required and asserted in `Ascii_SmallSample_ParsesCoordinates`. Arrays are sized `float[N]`/`byte[N]` up front from the declared vertex count — no `List.Add` growth on the hot path, meeting the 5M-point performance constraint.

## Routing and failure handling in LoadPointCloudNode

`ExecuteAsync` keeps the existing file-existence check, then routes through `IsPlyFile`: extension `.ply` (case-insensitive) first, falling back to sniffing the first three bytes for the `ply` magic. The sniff opens the file in its own `using` stream and catches only `IOException`, returning false on probe failure rather than masking it — not an empty catch. The load itself is wrapped so any parser exception is logged via `ctx.LogError` with the file name and message, then rethrown, satisfying the no-silent-swallow standard. The output port descriptor is byte-for-byte unchanged, and `LoadXyz` is preserved.

## Payload validation and bad-input rejection

The binary path validates `(stream.Length - payloadOffset) == bytesPerVertex * N` when the stream is seekable, throwing `InvalidDataException` with expected-vs-actual byte counts — covered by `BinaryPayloadByteCountMismatch_Throws`. The ASCII path throws if a line has fewer tokens than declared properties, and throws if fewer than `N` vertices are read. `binary_big_endian` throws `NotSupportedException` with the specified Chinese message; missing x/y/z, missing `format`, missing `element vertex`, and missing `end_header` all throw `InvalidDataException`. The `BigEndianFormat_Throws`, `MissingXyz_Throws`, and `MissingEndHeader_Throws` tests confirm three of these directly.

## Test project and verification evidence

A new `Sz3D.Plugins.Algorithms.Tests` xUnit project was created (none existed for this assembly) mirroring the Cameras.Tests csproj package versions, and registered in `Sz3D.sln`. The `FakeContext` in the integration test is a hand-written `INodeExecutionContext` double consistent with existing node tests. The verification note records the Algorithms and Tests projects building with 0 errors, 8/8 unit tests passing, and 2/2 integration tests passing against the real asset (`Count == 5,000,000`, RGB non-null). The note transparently explains that `dotnet build Sz3D.sln` hit MSB3021 file-lock errors because the WPF app was running and holding output DLLs — an environment lock, not a compile error — and that the touched projects build cleanly in isolation. The 75,000,261-byte asset was independently confirmed present, so the `Count == 5,000,000` assertion genuinely executed rather than skipping. Evidence is sufficient; no spot-check re-run was warranted.

## Guardrails

The commit's file stat shows only the parser, the node edit, the two test files, the new csproj, `Sz3D.sln`, and task docs. No match for the 3D render chain, normalization, LOD, `ILivePointCloudSink`, `LoadNode`, or `tools/Generate-TextPointCloud.ps1` — all confirmed untouched.

</details>

<details>
<summary>Files changed</summary>

- `src/Sz3D.Plugins.Algorithms/IO/PlyPointCloudReader.cs` — new static PLY parser (header + binary_little_endian + ASCII), 464 lines.
- `src/Sz3D.Plugins.Algorithms/IO/DataIONodes.cs` — `LoadPointCloudNode` routes `.ply`/magic to the parser, wraps load in log-and-rethrow; `LoadXyz` kept.
- `tests/Sz3D.Plugins.Algorithms.Tests/IO/PlyPointCloudReaderTests.cs` — 8 unit tests.
- `tests/Sz3D.Plugins.Algorithms.Tests/IO/PlyPointCloudReaderIntegrationTests.cs` — 2 Integration-trait tests over the real asset, skip-when-absent.
- `tests/Sz3D.Plugins.Algorithms.Tests/Sz3D.Plugins.Algorithms.Tests.csproj` — new test project.
- `Sz3D.sln` — registers the test project.
- `.agents/tasks/ply-load-render/{plan,verification,findings}.md` — task docs.

Full diff: `git show 454c6eb`.

</details>
