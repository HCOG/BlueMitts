# BlueMitts

BlueMitts 用 Cursor Hooks 把编辑器里的任务变成桌面动画。默认角色是长腿奶蛙，还可以切换到英短蓝白、奶油小狗，或导入自制资源包。

这个分支保留了原来的 Windows WPF 版，并增加了支持 macOS 和 Windows 的 Avalonia 试用版。两版共用事件映射、多任务逻辑、动画计时和资源包格式。

![奶蛙的十种工作状态](docs/preview.gif)

奶蛙在空闲时摸肚子，查资料时举放大镜，启动子代理时会带上一颗奶蛋。运行命令时，它把回车键当蹦床，翻个跟头再坐回来。

## 在 Mac 上构建 Avalonia 版

安装 [适用于 Mac 的 .NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和 Git。Apple 芯片选 Arm64，Intel 选 x64。在终端运行以下命令。

```bash
git clone --single-branch --branch codex/avalonia-desktop https://github.com/HCOG/BlueMitts.git
cd BlueMitts
./build-macos.sh
open build/macos/BlueMitts.app
```

首次构建需要联网下载 NuGet 包。脚本生成自包含的本机应用并使用本地临时签名，无需配置个人开发者证书。应用尚未经过 Apple 公证。请在本机从源码构建，并遵守工作设备的 IT 策略。

启动后看屏幕顶部菜单栏的宠物图标。无需先连接 Cursor 即可播放双宠演示、切换资源或预览十种动画。详见 [Mac 试用清单与问题排查](docs/macos.md)。

## 在 Windows 上构建原版

安装 **.NET 10 SDK（Windows x64）** 和 Git。在 PowerShell 里执行以下命令。仓库已包含渲染好的素材，直接构建即可。

```powershell
git clone --branch codex/avalonia-desktop https://github.com/HCOG/BlueMitts.git
Set-Location BlueMitts
dotnet build -c Release
dotnet publish src/BlueMitts.csproj -c Release --no-self-contained -o publish
.\publish\BlueMitts.exe --gallery
```

`--gallery` 会打开资源窗口，便于检查每个动作。双击托盘图标可以试播两个任务。启动程序不会自动写入 Cursor 配置。

### 在 Windows 上试用 Avalonia

根目录的解决方案仍只构建 WPF 版和原有测试。要试用 Avalonia，请先退出正在运行的原版，再在仓库根目录执行以下命令。

```powershell
dotnet run --project desktop/BlueMitts.Desktop.csproj -c Release -- --gallery
```

两版在 Windows 上共用单实例锁、本机通信通道和已保存的宠物选择。保留原版安装路径及其 Hooks 时，Avalonia 也能收到这些事件，无需重复连接。试用结束后退出 Avalonia，再打开原版即可。切换安装位置时，请先从原位置移除原有 Hooks。Avalonia 版使用托盘菜单里的「播放双宠演示」。

## 接入 Cursor

1. 确定程序的固定位置。托盘图标右键选择「Cursor 集成 → 连接 Cursor…」，核对路径后确认。
2. 在本地项目启动一轮 Cursor Agent 对话。每个活动对话对应一只桌宠。最后收工的那只会留在桌面待命。
3. 临时隐藏请点「暂停显示」。移动或卸载前请先从原位置「移除桌宠 Hooks…」，再退出程序。

在工作设备上请先确认允许使用自编译程序和用户级 Hooks。连接会注册九个事件到当前用户的 `~/.cursor/hooks.json`。该设置会影响这个用户的本地 Cursor 项目。程序通过同一用户的本机命名管道发送临时散列标识、状态和事件信息。程序不保存提示词、代码或工具输出，不需要 API Key。

## 验证及打包

```powershell
dotnet run --project tests/BlueMitts.Checks.csproj -c Release
dotnet run --project desktop/BlueMitts.Desktop.csproj -c Release -- --self-test
```

第一条在 Windows 上检查原版。第二条在有图形桌面的 Windows 或 Mac 上检查 Avalonia 版，短暂显示测试窗口，验证本机通信、资源包往返、双任务收尾及暂停恢复。测试只在临时目录写入 Hooks。

上面的普通发布依赖 .NET 10 桌面运行时，安装 Windows 版 SDK 的电脑可以直接运行。如果要给没有运行时的 Windows x64 同事分享，可使用下方命令，再把整个 `publish-x64` 文件夹压缩。首次自包含发布可能需要下载运行时包。

```powershell
dotnet publish src/BlueMitts.csproj -c Release -r win-x64 --self-contained true -o publish-x64
```

## 自制资源

资源包由 `manifest.json` 和 `sprites.png` 组成。在「宠物资源」里直接导出一个模板即可开始。每行动画最多 32 帧，最高 20 fps。早期的 12 帧和 16 帧资源包仍可导入。

- [使用说明](使用说明.md)
- [资源包格式规范](资源包格式规范.md)
- [橘猫示例包](ginger.zip)
- [用 Blender 和 Python 重新生成素材](art/README.md)

这是个人制作的非官方桌宠项目，与 Cursor 无隶属关系。奶蛙及奶蛋造型参考网络表情，仓库中的模型由脚本生成。
