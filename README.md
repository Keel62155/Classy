# Classy

**Liquid Glass. Native performance. Complete control.**

Classy is an experimental native Windows launcher and compatibility runtime for Grand Theft Auto VI, bringing advanced graphics settings, performance customization and integrated trainer support together in a refined Liquid Glass-inspired interface.

Built with C#, WPF, Direct3D 11 and Rust, Classy delivers a native desktop experience without Electron, WebView2 or an embedded browser.

## Liquid Glass

Classy's interface uses a custom GPU-accelerated glass rendering layer, bringing authentic optical effects and fluid interactions to a native Windows application.

- Real-time refraction, blur, chromatic dispersion and illuminated glass edges.
- Spring-based animations, sliding navigation and interactive glass controls.
- Animated dropdowns, switches, sliders and buttons.
- Play button effects featuring merging droplets, loading animations, page distortion, animated checkmarks and a full-window green sweep with particles.
- Live configuration summaries, changed-setting indicators and individual group resets.
- Event-driven glass rendering designed to stop unnecessary rendering when idle.

## Features

| Graphics | Performance | System & Tools |
| --- | --- | --- |
| Automatic and manual presets | Frame-rate limits | Hardware information |
| Console profiles | Performance overlays | System checks |
| Output and internal resolution | Shader warming and pipeline caching | Diagnostic reports |
| NVIDIA DLSS and AMD FSR options | Texture and memory configuration | Settings persistence |
| Frame generation options | Advanced environment overrides | VIctoryTrainer 2.1.5 |
| Display mode selection | Runtime performance tuning | ScriptHook VI compatibility |

Feature availability depends on your hardware, drivers, game version and runtime configuration.

## Getting Started

1. Download `Classy-1.0.0-win-x64.zip` from the repository's Releases page.
2. Extract the entire archive into a dedicated folder.
3. Open `Classy.exe`.
4. Select your compatible game files and configure your settings.
5. Press **Play**.

The packaged launcher is self-contained and does not require a separate .NET installation. Other runtime prerequisites may apply.

A legitimate, compatible copy of the game is required. Proprietary game files are not included.

## Building from Source

Clone or download this repository, then run `BUILD.cmd` from its root on Windows with the required development toolchains installed.

The build script is designed to compile the launcher, runtime and trainer, run the launcher self-test and generate a release archive in `dist/`.

### Project Structure

| Directory | Description |
| --- | --- |
| `launcher/` | Native C# / WPF launcher and glass renderer |
| `crates/` | Rust runtime components |
| `trainer/` | VIctoryTrainer source |
| `third_party/` | Bundled third-party dependencies |
| `Cargo.toml` | Rust workspace |
| `BUILD.cmd` | Build and package the project |

## Compatibility & Development Status

Classy targets Windows x64 PCs with compatible graphics hardware. NVIDIA and AMD graphics options are available where supported by the underlying runtime.

Classy is experimental. Performance, compatibility, stability and graphical accuracy may vary. Back up your saves and settings before changing builds.

The 1.0.0 release has undergone standalone and simulated-launch testing; a real gameplay launch has not yet been verified.

## Credits

Classy is made possible by its upstream developers and open-source contributors.

- [Liquid Glass UI](https://liquidglass.onemorethink.dev/docs) — glass shaders, components and animation design.
- Jakub Antalik — Distortion Waves effect.
- Khronos Group — glslang and SPIRV-Cross shader translation tools.
- Vortice and .NET contributors — native Windows development infrastructure.
- VIctoryTrainer, ScriptHook VI and Z-ROX contributors — trainer and modding functionality.

See `CREDITS.md` and `THIRD-PARTY-NOTICES.md` for full upstream attribution.

## License

The runtime is licensed under the GNU General Public License v3.0. Third-party components retain their respective licenses. See `LICENSE` and the accompanying license and notice files for details.

Classy is an independent project and is not affiliated with Rockstar Games, Take-Two Interactive, Microsoft or Apple.

---

**Classy — Elegance meets performance.**
