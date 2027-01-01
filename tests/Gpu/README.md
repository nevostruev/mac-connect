# GPU presentation experiment

High Performance uses GPU Native for every frame. This optional test exercises the same native library bundled in the Windows release.

## Reproduce on Windows x64

Use an NVIDIA card as the default adapter with a CUDA driver, .NET 10 Desktop, the Windows SDK and the Visual Studio C++ build tools. Run these commands at the repository root in PowerShell. The script selects VS 2022 Community by default. For a different installation start in its x64 developer shell.

~~~powershell
dotnet build tests -c Release
dotnet run --project tests -c Release --no-build -- --gpu
~~~

The experiment uses CUDA device 0 and the default Direct3D adapter. Each run creates its own CUDA context and synthetic frames. It does not need a remote computer, credentials or the CUDA toolkit.

## Method

The test generates synthetic YUV444 planes with 128 bytes of padding per row and uploads them to CUDA. The renderer copies these planes to a CUDA-registered D3D11 buffer. An integer pixel shader writes an opaque BGRA texture shared with D3D9Ex. The renderer alternates between two surfaces so the decoder can draw while WPF holds the previous image.

Each case renders two different frames offscreen and compares every output pixel with a scalar reference outside the timed section. The resize check measures edge contrast before and after blur and checks the resolution badge. The cross-thread test publishes frames from a CUDA worker to the actual WPF window at two stream sizes.

The timing includes GPU completion and marking the WPF D3DImage dirty. It excludes network, NVDEC decode, visible desktop composition and monitor scanout.

The renderer follows [NVIDIA CUDA and Direct3D 11 interoperability](https://docs.nvidia.com/cuda/cuda-driver-api/group__CUDA__D3D11.html), [Microsoft shared texture guidance](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11device-opensharedresource) and [WPF Direct3D9 performance guidance](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/performance-considerations-for-direct3d9-and-wpf-interoperability).
