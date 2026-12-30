# Nuonota Pet · 努昂诺塔桌宠

A little moon spirit for Windows. She follows your cursor, leans into a drag and settles just above the taskbar. Runs offline on Windows x64 with a transparent background.

[中文使用说明](使用说明.txt) · [Build from source](#build-from-source) · [Model and motion notes](docs/model-and-motion.md)

![Classic 0.6 on the left and soft-lit 0.7.1 on the right, showing the new gold feather edges, luminous crescent and translucent ribbons](docs/images/rendering.png)

**Same model, two renderers.** On the left is the classic WPF version. On the right, Direct3D 11 shades the face, feathers, crescent and ribbons separately. Look for the thin gold edges on the long feathers and the stars moving around the moon. All three appearances, including the original 73-frame sprite sheet, are still available under **切换外观**.

## How she moves

Right-click to try a side glance, a full spin or a rest. In the spin, the head leads the turn and the feathers follow. The crescent comes into view behind her as she turns away.

![Three looping 0.7.1 previews, from left to right, showing a glance over the shoulder, a full turn and the ears drooping into a resting pose](docs/images/gestures.webp)

## What changed in 0.7.1

The two sides of the animation use the same simulated drag with the camera held still. **0.7 is on the left, 0.7.1 on the right.** Watch the ribbons when the movement reverses. The gold line in the last shot marks the top of the taskbar.

![Side-by-side replay of the quieter idle, ribbon response during a drag and the smaller gap above the taskbar](docs/images/motion.webp)

- **Idle.** The change in wingspan over one idle cycle is about 63% smaller. The two ribbon tips sway more gently.
- **Drag.** Each ribbon follows a continuous curve. On a quick reversal the tip carries on briefly, then catches up without a sharp kink.
- **Docking.** The pet can move past the transparent margin of its window. At size 220, that puts it about 61 Windows logical pixels closer to the taskbar. The glow stops at the edge.

## Controls

| Input or menu item | What happens |
| --- | --- |
| Left click / drag | Bow / move the pet |
| Mouse wheel | Resize from 140 to 640 logical pixels |
| 贴近屏幕底边 | Dock above the taskbar without moving sideways |
| 回到屏幕左下角 | Return to the lower-left corner |
| 轻缓待机 / 偶尔做小动作 | Reduce the idle movement / toggle occasional gestures |
| 柔光强度 → 浅色背景描边 | Add a subtle outline for a bright desktop |
| 省电模式 · 30 FPS | Switch between 60 and 30 updates per second |
| Tray icon | Find the pet, restore mouse input, pause or quit |

Position, size and appearance preferences are saved in `data/settings.json`. Drag the pet away from the edge to undock.

## Build from source

Use Windows x64, PowerShell 7, the [.NET 10 SDK](src/global.json) (10.0.401 or a compatible later feature band), Visual Studio C++ x64 build tools and a Windows SDK with `fxc.exe`. The first build also needs `python.exe` with NumPy to import the bundled COLLADA model.

From the repository root, run these commands in PowerShell.

```powershell
.\src\build.ps1
.\app\NuonotaPet.exe
```

The build imports the rig, compiles the HLSL shaders and native renderer, publishes the WPF app, then checks the assets, poses and window behaviour. The app includes its own .NET runtime. Keep `Nuonota.Render.dll` beside the executable and `assets/` next to the `app/` folder.

To create a portable folder in a ZIP file, run `python.exe .\src\package.py` after building. To export the first comparison image, run `.\app\NuonotaPet.exe --studio compare still` and open `data/comparison.png`.

## Model and credits

The [Luonnotar archive](https://models.spriters-resource.com/pc_computer/genshinimpact/asset/512863/) contains a rig with 47 bones and no animation clips. The idle poses were choreographed from gameplay observations. The drag response, turn and menu gestures are implemented in [SpiritMotion.cs](src/SpiritMotion.cs) and [SpiritPose.cs](src/SpiritPose.cs). The glow and material shading are implemented in [Moon.hlsl](src/native/Moon.hlsl).

The application code and scripts use the [MIT license](LICENSE). The character, model and textures belong to their original owners and are outside the code license. Reference recordings are excluded from the repository.
