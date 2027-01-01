# GPU presentation experiment

The current release uses WriteableBitmap. This optional experiment measures how much work could be avoided by keeping HEVC 4:4:4 pictures on the graphics card. Its native DLL stays in the test output directory.

## Reproduce on Windows x64

Use an NVIDIA card as the default adapter with a CUDA driver, .NET 10 Desktop, the Windows SDK and the Visual Studio C++ build tools. Run these commands at the repository root in PowerShell. The script selects VS 2022 Community by default. For a different installation start in its x64 developer shell.

~~~powershell
dotnet build Tests -c Release
.\Tests\Gpu\build.cmd
dotnet run --project Tests -c Release --no-build -- --gpu
~~~

The experiment uses CUDA device 0 and the default Direct3D adapter. Each run creates its own CUDA context and synthetic frames. It does not need a remote computer, credentials or the CUDA toolkit.

## Method

Both paths start with the same GPU-resident YUV444 planes with 128 bytes of padding per row. The bitmap path downloads the planes, calls the production CPU color converter, publishes the frame and paints the WPF bitmap. The GPU path copies the planes into a CUDA-registered D3D11 buffer on the same GPU. An integer pixel shader writes an opaque BGRA texture shared with D3D9Ex. The probe waits for GPU completion and marks the WPF D3DImage dirty. Both paths run serially on the same thread for this comparison.

Each case checks every output pixel of two distinct frames against the CPU converter by reading the D3D9Ex surface back outside the timed section. A separate offscreen test attaches the surface to the desktop, resizes the view and checks edge contrast during and after blur, along with badge visibility and effect isolation.

## Measurements

GeForce RTX 3080, driver 616.92, Release x64. Eight warmup pairs, then 100 samples per path. Values in milliseconds from one run. CPU time sums work across process threads, so it may exceed elapsed time.

| Picture | Path | Median | 95th percentile | CPU per frame |
|---|---|---:|---:|---:|
| 1080p limited | Bitmap | 5.068 | 12.820 | 33.125 |
| 1080p limited | GPU | 0.361 | 5.259 | 2.188 |
| 4K full | Bitmap | 14.914 | 18.937 | 65.312 |
| 4K full | GPU | 0.589 | 15.530 | 1.719 |
| 4K limited | Bitmap | 13.949 | 14.643 | 115.469 |
| 4K limited | GPU | 0.532 | 5.645 | 1.719 |

These are synthetic frame preparation times. They exclude network, NVDEC decode, visible WPF composition, desktop composition and scanout. Timed frames reuse the same input. In three runs the full-range 4K GPU median ranged from 0.480 to 2.597 ms and its 95th percentile ranged from 5.259 to 15.530 ms. A 60 Hz refresh interval is 16.67 ms, leaving little room for other work on slower frames.

## Decision

Continue with an opt-in live experiment before switching the release renderer. Profile the long waits around CUDA mapping and D3D completion. Test a small pool of surfaces with explicit ownership between the decoder and WPF, dropping superseded video frames while keeping the most recent complete picture. Measure actual input-to-display latency and missed frames against the current build.

A production path also needs adapter matching, front-buffer loss and device recovery, seamless fallback to the bitmap renderer, and one-off readback for saved previews. Verify monitor changes, lock and unlock, fullscreen, disconnects, display renegotiation and single-file packaging.

The prototype follows [NVIDIA CUDA and Direct3D 11 interoperability](https://docs.nvidia.com/cuda/cuda-driver-api/group__CUDA__D3D11.html), [Microsoft shared texture guidance](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11device-opensharedresource) and [WPF Direct3D9 performance guidance](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/performance-considerations-for-direct3d9-and-wpf-interoperability).
