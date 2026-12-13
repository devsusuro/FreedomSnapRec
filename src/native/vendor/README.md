# JPEG encoder build inputs

The upstream source trees are vendored for reproducible offline builds.

- google/jpegli: c7d342c25d3587ac0110c915989ad94f414b6c8d (BSD-3-Clause)
- google/highway: 271a9a0ed9de1232d9117f1572c3fe28f8542ec1 (the complete upstream license is retained)
- google/skcms: 96d9171c94b937a1b5f0293de7309ac16311b722 (BSD-3-Clause; provisioned for upstream configuration)
- libjpeg-turbo: 3.2.1 (IJG, BSD-style and zlib terms; see its LICENSE.md)

Three public libjpeg headers from libjpeg-turbo/src are copied into jpegli/third_party/libjpeg-turbo, as required by Jpegli's libjpeg62-compatible build. Upstream source code is otherwise unchanged.

Run `../build-jpeg.ps1` with Visual Studio 2022 C++ tools and Windows SDK 10.0.22621.0. It builds a statically linked FreedomSnapRec.Imaging.dll; no global codec installation or separate VC runtime is required. The regular libjpeg-turbo path currently builds without NASM assembly SIMD. Jpegli retains Highway runtime SIMD dispatch.

build-jpeg.ps1 does not rebuild any capture or game-hook module. Third-party notices are installed under licenses in the application package.
