# Nijirank Camera

The Unity plugin and its C ABI live in `Assets/Plugins/NijirankCamera/` and `camera.h`. Rebuild from the repository root on the target platform. Use an x64 Visual Studio installation with desktop C++ and a Windows SDK, a Linux C compiler targeting glibc 2.35, or Xcode on Apple Silicon.

```powershell
./Native/Camera/build-windows.ps1
```

```sh
cc -O2 -fPIC -fvisibility=hidden -shared -Wl,-soname,libnijirank_camera.so Native/Camera/linux.c -ldl \
  -o Assets/Plugins/NijirankCamera/Linux/x86_64/libnijirank_camera.so

xcrun clang -arch arm64 -mmacosx-version-min=15.0 -O2 -fvisibility=hidden -fblocks -fno-objc-arc \
  -dynamiclib -install_name @rpath/libnijirank_camera.dylib Native/Camera/macos.m \
  -framework AVFoundation -framework Foundation -framework CoreMedia -framework CoreVideo \
  -o Assets/Plugins/NijirankCamera/OSX/ARM64/libnijirank_camera.dylib
```

The Linux plugin negotiates single-plane V4L2 streaming formats. It loads `libturbojpeg.so.0` at runtime for MJPEG. Other supported formats are YUYV, UYVY, NV12, RGB24 and BGR24. See [本机摄像头面捕](../../Docs/Camera.md) for user-facing setup.
