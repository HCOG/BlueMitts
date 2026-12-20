# 重新生成动画

只有修改画稿或动画时才需要这些工具。普通构建直接读取 `src/Assets`。

## 环境

使用 Windows、Blender 5.2、Python 3.14、Pillow 和 NumPy 制作。下列命令都在仓库根目录执行，预览图默认使用 Windows 的微软雅黑字体。可以通过 `--font` 传入其他支持中文的字体路径。

```powershell
py -3.14 -m venv .venv
.\.venv\Scripts\python.exe -m pip install Pillow numpy
$blender = 'C:\Program Files\Blender Foundation\Blender 5.2\blender.exe'
```

## 长腿奶蛙

`naiwa.py` 在独立 Blender 后台进程中重置空场景、生成角色和道具网格，并按时间采样动作。请使用下方后台命令，避免在打开了工作文件的 Blender 窗口里执行。优先使用 OptiX，必要时可加 `--cpu`。

```powershell
& $blender -b --factory-startup --python-exit-code 1 -P art/naiwa.py -- --all
.\.venv\Scripts\python.exe art/pack_naiwa.py
```

每行动作渲染出两张 4 × 4 透明帧图，保存在 `build/renders`。打包脚本检查每帧边界和重复帧，更新 `src/Assets/naiwa.png`、`naiwa.json`、`naiwa.ico`，并在 `build` 写入可导入的 ZIP 和 GIF 预览。

只检查运行命令的翻滚姿势时，可以单独渲染第 5 行。动作和帧的索引都从 0 开始。

```powershell
& $blender -b --factory-startup --python-exit-code 1 -P art/naiwa.py -- --rows 4 --test 0,8,16,24,31 --samples 8
```

## 猫狗

以下脚本使用 Pillow 绘制英短蓝白和奶油小狗，每个动作 24 帧。

```powershell
.\.venv\Scripts\python.exe art/draw_cat.py
dotnet run --project tests/BlueMitts.Checks.csproj -c Release
```

修改内置素材后需要重新构建程序。单独的 ZIP 可直接导入新版 BlueMitts。
