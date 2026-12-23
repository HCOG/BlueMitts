# 在 Mac 上试用 BlueMitts

本分支使用 .NET 10 和 Avalonia。原有 WPF 项目只能在 Windows 上运行。请从仓库根目录执行脚本，在 Mac 上直接构建 `desktop/BlueMitts.Desktop.csproj`。不需要安装 Blender 或 Python。

## 首次构建

1. 安装 Git 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。在终端运行 `uname -m` 和 `dotnet --list-sdks`。Apple 芯片的原生终端应显示 `arm64`，Intel 应显示 `x86_64`。
2. 在准备长期存放项目的目录执行以下命令。

```bash
git clone --single-branch --branch codex/avalonia-desktop https://github.com/HCOG/BlueMitts.git
cd BlueMitts
./build-macos.sh
open build/macos/BlueMitts.app
```

构建脚本按终端架构选择 `osx-arm64` 或 `osx-x64`，下载对应的 .NET 运行时及依赖，用系统自带的 `codesign` 做本地临时签名并验证。无需付费开发者账号。脚本只在仓库内生成应用，不安装后台服务，不自动写入 Cursor 配置。建议每人自行构建。公司设备若禁止本地签名程序或自定义 Hooks，请联系 IT 确认允许的使用方式。

## 先试动画

- **菜单栏**　看屏幕顶部的宠物图标。应用不常驻 Dock。未连接时默认播放双宠演示。可从菜单重复播放，退出也在这个菜单里。
- **双宠收尾**　约 14 秒内两只桌宠先后完成任务。先完成的会淡出并释放编号，最后一只以 #1 留下待命。再播放一次，检查演示编号仍为 #1 和 #2。
- **资源**　打开「宠物资源…」，检查默认奶蛙、蓝白猫和小狗。每只应能同时预览十种动画。试试暂停预览和重播，再导入仓库中的 [ginger.zip](../ginger.zip)，确认本地资源可以切换、导出和移除。[资源包规范](../资源包格式规范.md) 在两端通用。
- **删除资源**　右键点击已导入的资源卡片，选「删除本地副本…」。删除未使用的资源不会切换当前宠物。只有删除正在使用的资源时才会切回长腿奶蛙。
- **暂停显示**　从菜单栏暂停，再恢复。这个开关保留 Hooks。暂停演示时会停止演示，可从菜单重播。
- **桌面环境**　在 Retina 和外接显示器上检查透明边缘、拖动、置顶和菜单栏图标。反馈问题时请附 macOS 版本、`uname -m` 输出和复现步骤。

## 可选的 Cursor 联调

1. 确定应用的固定位置，再从菜单栏选择「Cursor 集成 → 连接 Cursor…」。确认后会向当前用户的 `~/.cursor/hooks.json` 注册九个事件，作用于所有本地 Cursor 项目。已有配置会备份到同目录的 `hooks.json.bluemitts.bak`。
2. 在本地测试项目开启两轮并行的 Cursor Agent 对话，分别让它读一个文件、修改一个测试文件。检查宠物能否独立响应，再依次结束任务。运行命令和子代理等动作需要 Cursor 实际触发相应工具。审批状态以 Cursor 界面为准。
3. 退出程序会停止显示。若要停止 Cursor 调用、移动或删除应用，请先从原路径运行应用，点「Cursor 集成 → 移除桌宠 Hooks…」。只会移除该路径添加的规则。
4. 更新时先退出应用，在原目录执行 `git pull --ff-only` 和 `./build-macos.sh`，再重新打开。脚本在新版本验证通过后替换原路径的应用，并打印上次构建的备份位置。保持原路径即可复用 Hooks。

## 检查与排错

在 Mac 图形桌面的终端运行以下命令。自测会短暂打开窗口，使用独立的通信通道及临时 Hooks 文件。成功时最后一行显示 `BlueMitts desktop checks passed.`。

```bash
codesign --verify --deep --strict build/macos/BlueMitts.app
build/macos/BlueMitts.app/Contents/MacOS/BlueMitts.Desktop --self-test
```

- 通过 ZIP 下载源码时，如果脚本没有执行权限，运行 `bash build-macos.sh`。
- 若已连接且没有活跃任务，启动时可能只出现菜单栏图标。请从菜单选择「播放双宠演示」。
- 如果演示正常而实际事件没有反应，请检查 Cursor 的 Hooks 输出、项目策略和应用路径，再在新对话中测试。请勿提交真实对话、代码、凭据或完整 Hooks 配置。
- 如果启动后立即退出，可在终端直接运行 `build/macos/BlueMitts.app/Contents/MacOS/BlueMitts.Desktop --gallery` 查看报错。
