# Platform compatibility

This page lists which operating systems, CPU architectures, and accelerators SharpAI supports for
local inference. It applies to the `SharpAI` NuGet library, `SharpAI.Server`, and the `sharpai serve`
tool. They all share one native backend selector (`NativeBackendInitializer`) and use the native
binaries in the LLamaSharp backend packages that SharpAI references (`LLamaSharp.Backend.Cpu` and
`LLamaSharp.Backend.Cuda12`).

SharpAI has three backends: `cpu`, `cuda`, and `metal`. The managed code targets `net8.0` and
`net10.0`. The `net10.0` build uses LLamaSharp 1.1.2, whose llama.cpp includes newer architectures
such as Qwen4 (`qwen4exp`). The `net8.0` build stays on LLamaSharp 0.30.0, because LLamaSharp 1.x
depends on .NET 11 libraries that break .NET 8 at run time, so it can't load those architectures.
The Docker image and the `sharpai` tool on a machine with .NET 10 use the `net10.0` build. The
macOS, CUDA, and driver requirements below are for the `net10.0` build. The `net8.0` build supports
macOS 14 or later and any driver that supports CUDA 12. For installation steps, see the [deployment guide](DEPLOYMENT_GUIDE.md).

Legend: ✅ supported · ❌ not supported · ➖ not applicable to the platform

## Native (bare-metal) matrix

| OS | Architecture | CPU | NVIDIA CUDA | Apple Metal | AMD ROCm | Automatic selection |
|---|---|---|---|---|---|---|
| Windows | x64 | ✅ AVX512 / AVX2 / AVX / no-AVX builds | ✅ CUDA 12 | ➖ | ❌ | CUDA when `nvidia-smi` or `nvcuda.dll` is found, otherwise CPU |
| Windows | ARM64 | ✅ | ❌ | ➖ | ❌ | CPU |
| Windows | x86 (32-bit) | ❌ | ❌ | ➖ | ❌ | Fails with `PlatformNotSupportedException` |
| Linux (glibc) | x64 | ✅ AVX512 / AVX2 / AVX / no-AVX builds | ✅ CUDA 12 | ➖ | ❌ | CUDA when an NVIDIA driver, `NVIDIA_VISIBLE_DEVICES`, `nvidia-smi`, or `libcuda.so.1` is found, otherwise CPU |
| Linux (glibc) | ARM64 | ✅ | ❌ (no Jetson or Grace builds) | ➖ | ❌ | CPU |
| Linux (musl, e.g. Alpine) | x64 | ✅ AVX512 / AVX2 / AVX / no-AVX builds | ❌ | ➖ | ❌ | CPU |
| Linux (musl) | ARM64 | ❌ | ❌ | ➖ | ❌ | Fails with `PlatformNotSupportedException` |
| Linux | x86 / ARM (32-bit) | ❌ | ❌ | ➖ | ❌ | Fails with `PlatformNotSupportedException` |
| macOS 15+ (14+ on .NET 8) | ARM64 (Apple Silicon) | ✅ | ➖ | ✅ | ➖ | Metal when `libggml-metal.dylib` is present, otherwise CPU |
| macOS 15+ (14+ on .NET 8) | x64 (Intel) | ✅ | ➖ | ❌ | ❌ | CPU |
| macOS 15+ (14+ on .NET 8) | x64 process on Apple Silicon (Rosetta 2) | ✅ dedicated `rosetta2` build | ➖ | ❌ | ➖ | CPU. Use an ARM64 .NET runtime to get Metal. |

## Docker matrix

The `jchristn77/sharpai` image is published for `linux/amd64` and `linux/arm64/v8`. It uses Ubuntu
24.04 (glibc) and the .NET 10 runtime.

| Host | CPU | NVIDIA CUDA | Apple Metal |
|---|---|---|---|
| Linux x64 with NVIDIA Container Toolkit | ✅ | ✅ The image installs the CUDA 12.9 runtime and cuBLAS on amd64. The host driver must support CUDA 12.9 (R575 or newer). See `docker/compose-cuda.yaml`. | ➖ |
| Windows x64 (Docker Desktop with WSL 2) | ✅ | ✅ Through WSL 2 GPU passthrough with a current NVIDIA driver | ➖ |
| Linux ARM64 | ✅ | ❌ The arm64 image has no CUDA | ➖ |
| macOS Apple Silicon | ✅ The arm64 image runs on CPU | ➖ | ❌ The container runs Linux and can't reach Metal. Run SharpAI natively instead. |
| macOS Intel | ✅ | ➖ | ➖ |

## Accelerator requirements

| Accelerator | Requirements |
|---|---|
| NVIDIA CUDA | An NVIDIA GPU, a driver that supports CUDA 12.9 (R575 or newer), and the CUDA 12 runtime and cuBLAS libraries (12.9 recommended) on bare-metal hosts. The LLamaSharp 1.1.2 CUDA 12 build has native code only for compute capability 8.6 (RTX 30-series and A-series workstation GPUs). Other GPUs from Maxwell onward JIT-compile PTX on first load, which can take minutes. The driver caches the result in `CUDA_CACHE_PATH`; set `CUDA_CACHE_MAXSIZE` to a few GB. In Docker, the NVIDIA Container Toolkit, plus `--gpus all` or the CUDA compose file. Only CUDA 12 builds ship. |
| Apple Metal | An Apple Silicon Mac running natively on macOS 15 or later, with an ARM64 .NET runtime. |
| CPU | A 64-bit x64 or ARM64 processor. On x64, SharpAI picks the fastest instruction-set build the CPU supports. Set `SHARPAI_CPU_VARIANT` (`avx512`, `avx2`, `avx`, `noavx`) to override this. |

## Not supported

- **AMD GPUs (ROCm/HIP)**, **Intel GPUs (SYCL)**, **Vulkan**, and **OpenCL** have no backend packages,
  so SharpAI can't select them.
- **CUDA 11 or 13 only:** only CUDA 12 binaries ship. Your driver must support the CUDA 12 runtime.
- **CUDA on ARM64** on any OS, including NVIDIA Jetson and Grace Hopper.
- **Metal on Intel Macs** and **Metal inside Docker**.
- **32-bit processes** (x86 or ARM) on any OS.
- **macOS 14 on .NET 10, and macOS 13 or earlier:** the LLamaSharp 1.1.2 native libraries need macOS 15, and 0.30.0 needs macOS 14.
- **Newer architectures on .NET 8**, such as Qwen4 (`qwen4exp`). Run on .NET 10.
- **musl-based Linux on ARM64.**
- **Android and iOS.**

## Backend selection and overrides

1. `SHARPAI_FORCE_BACKEND` (environment variable) or `Runtime.ForceBackend` (settings) can be
   `cpu`, `cuda`, `metal`, or `auto`. Any other value is ignored with a warning.
2. When no backend is forced, SharpAI chooses one using the rules in the tables above.
3. If an automatically chosen GPU backend fails to load, SharpAI falls back to CPU. To make a forced
   or detected backend fail at startup instead, set `SHARPAI_REQUIRE_BACKEND=true`.
4. An explicit library path (`CpuBackendPath`, `GpuBackendPath`, `MetalBackendPath`, or
   `NativeLibraryLoader.Configure`) skips platform resolution. You can use it to load a custom
   llama.cpp build on a platform the packaged binaries don't cover.

On an unsupported OS or architecture, startup fails with a `PlatformNotSupportedException` that
names the detected platform and lists the supported runtimes. It doesn't fail with a missing-file
error.
