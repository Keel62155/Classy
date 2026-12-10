# Classy: third-party notices

Classy is a launcher for the VIctory runtime (victory.exe, GPL-3.0-or-later: see LICENSE and CREDITS.md,
which credit the projects it builds on) with VIctoryTrainer (see VIctoryTrainer\LICENSE, NOTICE.md and
licenses\, which also hold the licences of Dear ImGui, MinHook, Zydis and Zycore). The launcher itself
(Classy.exe) contains or is ported from the following, each under the MIT License, whose text is at the end
of this file.

| Component | Use in Classy | Copyright |
| --- | --- | --- |
| Liquid Glass UI | the glass shaders (cross-compiled), springs, controls, action button, page lean and sweep are ported from it | Copyright (c) 2026 Bilal Abdullah GÃ¼rÅŸen |
| Distortion Waves 0.1.0 (libraries.dev/waves) | the Play buttons' ring: its timeline, particles and shaders (Glass\WaveModel.cs, shaders\wave) | Copyright (c) 2026 Jakub Antalik |
| Vortice.Windows (Vortice.Direct3D11, DXGI, D3DCompiler, Direct3D9, DirectX, Mathematics) | Direct3D 11 access | Copyright (c) Amer Koleci and Contributors |
| SharpGen.Runtime, SharpGen.Runtime.COM | COM interop under Vortice | (c) 2010-2017 Alexandre Mutel, 2017-2023 Jeremy Koritzinsky, 2023-2024 Amer Koleci |
| .NET runtime, WPF, System.Management | the self-contained runtime inside Classy.exe | Copyright (c) .NET Foundation and Contributors (licenses\dotnet\LICENSE.txt, ThirdPartyNotices.txt) |

## MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the
following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial
portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT
LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO
EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER
IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE
USE OR OTHER DEALINGS IN THE SOFTWARE.

## TrueKeys and input prompt artwork

- TrueKeys 0.2.1, FiveNine and contributors, MIT:
  `third_party/truekeys/LICENSE` / release `TrueKeys-LICENSE.txt`.
- Kenney Input Prompts, CC0:
  `third_party/truekeys/assets/kenney/License.txt` / release `Kenney-Input-LICENSE.txt`.
- Adaptations: explicit Classy startup/data directory, physical-pad arbitration
  and dual-device stick artwork IDs. See third_party/truekeys/CLASSY-ADAPTER.md.
