# XenoAtom.Interop.moltenvk [![Build Status](https://github.com/XenoAtom/XenoAtom.Interop/actions/workflows/ci_build_moltenvk.yml/badge.svg)](https://github.com/XenoAtom/XenoAtom.Interop/actions/workflows/ci_build_moltenvk.yml) [![NuGet](https://img.shields.io/nuget/v/XenoAtom.Interop.moltenvk.svg)](https://www.nuget.org/packages/XenoAtom.Interop.moltenvk/)

This package supplies the native libraries of MoltenVK 1.4.2 for macOS on Apple silicon and Intel.

## ♻️ XenoAtom.Interop

This package is part of the [XenoAtom.Interop](https://github.com/XenoAtom/XenoAtom.Interop) project.

MoltenVK implements Vulkan on top of Metal on macOS. For more information, see [moltenvk](https://github.com/KhronosGroup/MoltenVK) website.
## 💻 Usage

Add `XenoAtom.Interop.moltenvk` to an application to ship `libMoltenVK.dylib` without requiring a Vulkan SDK. The package has no managed API or dependencies.
[XenoAtom.Interop.vulkan](https://www.nuget.org/packages/XenoAtom.Interop.vulkan) 1.4.3 or later finds it automatically. An application or SDK Vulkan loader takes precedence.

Publish for `osx-arm64` or `osx-x64` to include only the library for that architecture.

## Updating MoltenVK

In `src/codegen/XenoAtom.Interop.CodeGen/Program.LibDescriptors.cs`, update the MoltenVK version, release URLs and SHA-256 of the official `MoltenVK-macos.tar`. Update the version in the package description in the project file.
Run these commands from the repository root on macOS.

```sh
dotnet run --project src/codegen/XenoAtom.Interop.CodeGen -- moltenvk
dotnet test src/moltenvk/XenoAtom.Interop.moltenvk.slnx
```

The generator verifies the archive, copies its Apache-2.0 license, downloads the notices of the libraries in it, splits the universal library with `lipo -thin`, checks each signature with `codesign -v` and records the hashes in `native-files.txt`.
Commit the regenerated files with the version change.


## 🪪 License

The MoltenVK binaries use the [Apache-2.0 license](https://www.apache.org/licenses/LICENSE-2.0). The packaging uses the [BSD-2-Clause license](https://opensource.org/licenses/BSD-2-Clause). Both licenses are included in the package, with the notices of the libraries in MoltenVK in `THIRD-PARTY-NOTICES.txt`: an application has to ship them too.

## 🤗 Author

Alexandre Mutel aka [xoofx](https://xoofx.github.io).
