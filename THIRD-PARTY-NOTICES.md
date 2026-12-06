# Third-party notices

Snow is licensed under the GNU General Public License v3.0 (see [LICENSE](LICENSE)). This file credits other
projects and lists the third-party components that ship inside Snow's programs (`snow`, `snow-app`), with
their licenses.

Snow isn't made by or affiliated with Electronic Arts. EA and its games and services are trademarks of Electronic Arts Inc.

## Credits

Thanks to these projects:

- [EAappEmulater](https://github.com/CrazyZhang666/EAappEmulater) (MIT License)
- [Maxima](https://github.com/ArmchairDevelopers/Maxima) by the Armchair Developers (GPL-3.0)

EAappEmulater's license:

```
MIT License

Copyright (c) [year] [fullname]

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

The copyright line is quoted as it appears in EAappEmulater's `LICENSE.txt`.

## Components shipped in Snow's programs

Snow's programs are self-contained .NET applications. Besides Snow's own code they contain:

| Component | License | Copyright |
|---|---|---|
| [.NET runtime and libraries](https://github.com/dotnet/runtime) (incl. Microsoft.Extensions.DependencyInjection, System.CodeDom, System.Management, System.Security.Cryptography.ProtectedData) | MIT | © .NET Foundation and Contributors, © Microsoft Corporation. .NET's own third-party notices: <https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT> |
| [Avalonia](https://github.com/AvaloniaUI/Avalonia) (Avalonia, Avalonia.Desktop, .Skia, .HarfBuzz, .Win32, .X11, .FreeDesktop, .FreeDesktop.AtSpi, .Themes.Fluent, .Fonts.Inter, .Remote.Protocol); `snow-app` only | MIT | Copyright 2013-2026 © The AvaloniaUI Project |
| [ANGLE](https://chromium.googlesource.com/angle/angle) (Avalonia.Angle.Windows.Natives); `snow-app` on Windows only | BSD-3-Clause (below) | Copyright 2018 The ANGLE Project Authors |
| [Inter](https://github.com/rsms/inter) typeface (Avalonia.Fonts.Inter); `snow-app` only | SIL Open Font License 1.1 | See <https://github.com/rsms/inter/blob/master/LICENSE.txt> |
| [SkiaSharp](https://github.com/mono/SkiaSharp) and its native Skia library (with the libraries Skia builds in); `snow-app` only | MIT (SkiaSharp), BSD-3-Clause (Skia), others | © Microsoft Corporation; Skia: see <https://skia.googlesource.com/skia/+/main/LICENSE>; the rest: SkiaSharp's third-party notices in its repository |
| [HarfBuzzSharp](https://github.com/mono/SkiaSharp) and its native HarfBuzz library; `snow-app` only | MIT (HarfBuzzSharp), MIT "Old MIT" (HarfBuzz) | © Microsoft Corporation; HarfBuzz: see <https://github.com/harfbuzz/harfbuzz/blob/main/COPYING> |
| [MicroCom.Runtime](https://github.com/kekekeks/MicroCom); `snow-app` only | MIT | Copyright 2021 © Nikita Tsukanov |
| [Tmds.DBus.Protocol](https://github.com/tmds/Tmds.DBus); `snow-app` on Linux only | MIT | Copyright Tom Deseyn |

### MIT License

Each MIT component above is under this license, with its own copyright line from the table:

```
MIT License

Copyright (c) <year> <copyright holders>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### ANGLE license

```
Copyright 2018 The ANGLE Project Authors.
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

    Redistributions of source code must retain the above copyright
    notice, this list of conditions and the following disclaimer.

    Redistributions in binary form must reproduce the above
    copyright notice, this list of conditions and the following
    disclaimer in the documentation and/or other materials provided
    with the distribution.

    Neither the name of TransGaming Inc., Google Inc., 3DLabs Inc.
    Ltd., nor the names of their contributors may be used to endorse
    or promote products derived from this software without specific
    prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS
FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE
COPYRIGHT OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT,
INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING,
BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT
LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN
ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE
POSSIBILITY OF SUCH DAMAGE.
```
