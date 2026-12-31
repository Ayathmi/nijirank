# Nijirank browser video encoder

[encoder.c](encoder.c) links libvpx 1.15.2 statically and exports `nr_vp9_create`, `nr_vp9_encode` and `nr_vp9_destroy` using the C calling convention. A single worker owns each encoder instance. The VP9 profile 0 stream carries color. [BrowserEncoder.cs](../../Assets/Nijirank/Scripts/Runtime/Features/Tracking/BrowserEncoder.cs) puts the alpha channel into the same packet as a lossless mask or a single opacity byte. The encoder runs on the CPU. Browser decoding depends on the browser and graphics driver.

## Included plug-ins

Unity loads the checked-in libraries under [Assets/Plugins/NijirankVpx](../../Assets/Plugins/NijirankVpx). Keep the matching `.meta` files when replacing binaries.

| Build argument | Plug-in | Scope |
| --- | --- | --- |
| `linux` | `Linux/x86_64/libnijirank_vpx.so` | Linux x86-64 Editor and Player, glibc 2.35 target |
| `macos` | `OSX/ARM64/libnijirank_vpx.dylib` | Apple Silicon Editor and Player, macOS 12.0 target |
| `windows` | `Windows/x86_64/nijirank_vpx.dll` | Windows x64 Editor only. The Windows Player uses Game Capture. |

## Sources and notices

- The [WebM Project source](https://github.com/webmproject/libvpx/tree/v1.15.2) is distributed as headers and static archives by [JuliaBinaryWrappers LibVPX-v1.15.2+0](https://github.com/JuliaBinaryWrappers/LibVPX_jll.jl/releases/tag/LibVPX-v1.15.2%2B0). [build.py](build.py) checks each archive against SHA-256 values pinned from the corresponding [Artifacts.toml](https://github.com/JuliaBinaryWrappers/LibVPX_jll.jl/blob/LibVPX-v1.15.2%2B0/Artifacts.toml) before extraction.
- The [libvpx license](../../Assets/StreamingAssets/LibVPX/LICENSE.txt) matches the notice in all three archives. [PATENTS.txt](../../Assets/StreamingAssets/LibVPX/PATENTS.txt) comes from the upstream [patent grant](https://github.com/webmproject/libvpx/blob/v1.15.2/PATENTS).
- The Windows Editor DLL links Zig's MinGW winpthreads. [WINPTHREADS.txt](../../Assets/StreamingAssets/LibVPX/WINPTHREADS.txt) includes the [MinGW-w64 notice](https://github.com/mingw-w64/mingw-w64/blob/v12.0.0/mingw-w64-libraries/winpthreads/COPYING) and the implementation credits.

## Rebuild from Windows

Use Python 3.12 or newer and the Zig 0.14.1 distribution with its adjacent `lib` directory. The macOS link also requires LLVM LLD 22 with the Darwin driver. Unity 6000.7.0f1 with WebGL Build Support includes it under `Editor/Data/PlaybackEngines/WebGLSupport/BuildTools/Emscripten/llvm/lld.exe`.

Run from the repository root with both tools on PATH or supply the executable paths via `--zig` and `--lld`. Choose an output directory outside Assets for inspection. Using `--output Assets/Plugins/NijirankVpx` replaces the corresponding plug-in directly. Close any Unity instance that has loaded that native library first.

```powershell
python Native/BrowserCodec/build.py linux --output ../browser-codec-build
python Native/BrowserCodec/build.py macos --output ../browser-codec-build
python Native/BrowserCodec/build.py windows --output ../browser-codec-build
```

For offline builds, add `--archive` followed by a local path to the matching release archive. The same digest check applies. Inspect the export table for the three symbols above. On macOS, verify the install name `@rpath/libnijirank_vpx.dylib` and include the plug-in when signing the application.
