<p align="center">
    <img src="web/docs/public/logo.svg" alt="ELCL 标志" width="96" height="96" />
</p>

<h1 align="center">ErhioLab Craft Launcher</h1>

<p align="center"><strong>把每一次出发，留在自己的世界里。</strong></p>
<p align="center">ELCL 是面向 Windows 的开源 Minecraft 启动器，支持 Java 版与 Windows 基岩版。仓库同时维护可独立使用的 .NET 核心库 ELCLC。</p>

<p align="center">
    <a href="https://github.com/erhiolab/ELCL/releases"><img src="https://img.shields.io/github/v/release/erhiolab/ELCL?style=flat-square&amp;label=Release" alt="GitHub Release" /></a>
    <img src="https://img.shields.io/badge/Windows-x64-0078D4?style=flat-square" alt="Windows x64" />
    <img src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square" alt=".NET 10" />
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-GPLv3-80CEFF?style=flat-square" alt="GPLv3" /></a>
    <a href="https://hub.xerj.org/contributors/erhiolab"><img src="https://hub.xerj.org/contributors/erhiolab/badge.svg" alt="XERJ Corpus Hub 贡献者" /></a>
</p>

<p align="center">
    <a href="https://github.com/erhiolab/ELCL/releases"><strong>下载 ELCL</strong></a> ·
    <a href="https://elcl.erhio.cn/">官网与文档</a> ·
    <a href="web/docs/launcher/index.md">仓库内使用指南</a> ·
    <a href="web/docs/changelog/index.md">更新日志</a> ·
    <a href="https://github.com/erhiolab/ELCL/issues">反馈与建议</a>
</p>

![ELCL 启动页：左侧是离线账户和游戏版本，右侧显示山野夜景壁纸](web/docs/public/showcase/launch.webp)

## 让每个版本过自己的日子

养老包、联机包、原版快照，各有各的世界、Mods 和设置；支持库和资源不用再存一份。ELCL 把下载、启动和日常维护放在同一个窗口里，老世界想继续玩，新版本想试一把，不必先整理一堆文件夹。

<table>
    <tr>
        <td width="50%" valign="top"><a href="web/docs/launcher/mods.md"><img src="web/docs/public/showcase/community.webp" alt="Mods 下载页：来源、游戏版本、类型与排序筛选" /></a><br /><strong>从社区找素材</strong><br />浏览 CurseForge 和 Modrinth 上的 Mods、整合包、数据包、资源包与光影包，按项目类型和适用版本筛选。</td>
        <td width="50%" valign="top"><a href="web/docs/launcher/version-settings.md"><img src="web/docs/public/showcase/worlds.webp" alt="世界区块编辑：查看示例地形并在地图上定位区块" /></a><br /><strong>给老世界做个备份</strong><br />导入、备份或还原世界。在平面地图上查看主世界、下界与末地，也能在备份后移除选中的区块。</td>
    </tr>
    <tr>
        <td width="50%" valign="top"><a href="web/docs/launcher/version-settings.md"><img src="web/docs/public/showcase/version.webp" alt="版本设置概览：版本信息、常用目录与维护操作" /></a><br /><strong>把版本收拾成自己的样子</strong><br />原地更换加载器，独立设置 Java、窗口、内存与启动参数；管理服务器、资源与历史日志，也可以打包导出。</td>
        <td width="50%" valign="top"><a href="web/docs/launcher/backgrounds.md"><img src="web/docs/public/showcase/backgrounds.webp" alt="背景管理：本地、Wallpaper 和联网背景选择及透明度设置" /></a><br /><strong>给启动器留一扇窗</strong><br />使用本地图片和视频、Wallpaper Engine 素材，或联网固定图和随机图片 API（支持 WebP）。</td>
    </tr>
</table>

<sub>以上为 ELCL 实际界面，展示内容使用示例数据。部分功能可能尚未包含在已发布版本中，请以对应版本的更新日志为准。</sub>

### 还有这些常用功能

- **[安装游戏与加载器](web/docs/launcher/download.md)**：原版、Forge、NeoForge、Fabric、Quilt、LiteLoader、OptiFine；支持并行下载、来源回退与重复文件复用。也能[下载和验证 Java](web/docs/launcher/java-downloads.md)。
- **[账户、皮肤与披风](web/docs/launcher/accounts.md)**：Microsoft 或离线账户，双击切换；Microsoft 账户可预览三维皮肤、上传皮肤和切换披风。
- **[整合包来回搬](web/docs/launcher/modpacks.md)**：拖入 ZIP 或 MRPACK 导入支持的格式，[导出时](web/docs/launcher/modpack-export.md)可按类别或文件树选择内容。
- **[启动任务与崩溃报告](web/docs/launcher/tasks.md)**：可以同时运行多个实例，分别查看实时日志或结束进程。游戏异常退出时，本地匹配已知错误并提供报告导出。
- **[按自己的习惯使用](web/docs/launcher/settings.md)**：配置主题、透明度、功能隐藏和启动器更新，也能查看硬件占用、清理缓存或做一次内存优化。

## 下载后怎么开始

从 [最新 ELCL 发布](https://github.com/erhiolab/ELCL/releases/latest) 选择 Windows x64 产物。核心库 DLL 在标签以 `ELCLC-v` 开头的[独立发布](https://github.com/erhiolab/ELCL/releases)中提供。

| 文件名后缀 | 选哪个 |
| --- | --- |
| `win-x64-self-contained.exe` | 自带启动器所需的 .NET 运行时。第一次使用可直接选这个。 |
| `win-x64-framework-dependent.exe` | 适合已安装 .NET 10 Windows Desktop Runtime 的电脑。 |
| `ErhioLab.Craft.Launcher.Core.dll` | 给 .NET 项目使用，是核心库，不能作为启动器打开。 |

添加账户 → 安装或选择已有游戏版本 → 点击启动。Minecraft 所需的 Java 与启动器的 .NET 运行时是两回事；如果没有合适的 Java，可在 ELCL 的 **下载 → Java** 安装。已有游戏可[添加游戏文件夹](web/docs/launcher/versions.md)，不用重新下载。

找不到某个入口？查看[使用指南](web/docs/launcher/index.md)。遇到安装或启动问题？先看[日志位置与故障排查](web/docs/launcher/files.md)。使用数据收集可单独拒绝，见[隐私说明](web/docs/launcher/privacy.md)。

## 给开发者：ELCLC

**ErhioLab Craft Launcher Core** 面向 `net10.0`，不依赖 WPF。它提供 Minecraft 清单与本地版本、Java、账户认证、下载与安装、社区资源、整合包、世界与区块以及启动参数等能力。由调用方提供网络客户端、路径和所需凭据，自行决定 UI 与应用配置。可使用源码项目引用，也可以引用构建后的 DLL。

[快速开始](web/docs/core/quick-start.md) · [核心库文档](web/docs/core/README.md) · [公开 API 索引](web/docs/core/api.md) · [接入约定](web/docs/core/architecture.md)

### 构建与本地预览

构建启动器使用 **Windows 与 .NET 10 SDK**。也可在 Rider 打开解决方案，使用共享的 **Run ELCL** 配置。

```powershell
dotnet build .\ErhioLab.Craft.Launcher.slnx
dotnet run --project .\src\ErhioLab.Craft.Launcher\ErhioLab.Craft.Launcher.csproj
# 只构建 ELCLC
dotnet build .\ErhioLab.Craft.Launcher.Core.slnx -c Release
```

官网源文件在 `web/docs/`。使用 **Node.js 20 或更新版本**和 pnpm：

```powershell
cd web
pnpm install
pnpm dev     # 本地预览：http://127.0.0.1:3000/
pnpm build   # 生成 web/artifacts/docs-site/
```

### 发布与维护

- **发布**：运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\publish-elcl.ps1`（或 Rider 的 **Publish ELCL**），启动器写入 `artifacts/publish/ELCL/`，指定 `-ReleaseTag ELCLC-v0.0.3` 可单独打包对应版本的核心库。官网部署、版本号、标签和本地预演见[发布流程](web/docs/changelog/release-process.md)。
- **清理**：`./tools/clean-artifacts.ps1` 先预览，确认后才加 `-Apply` 永久删除。脚本仅处理识别出的临时构建、验证和发布暂存产物，保留常规构建目录、启动器数据及 MC 百科索引。
- **参与贡献**：阅读 [AGENTS.md](AGENTS.md)，修改功能时一并更新文档。[界面语言文件](src/ErhioLab.Craft.Launcher/Languages/)目前提供简体中文；新增翻译沿用现有资源键、占位符和文件筛选规则。

## 鸣谢与许可

感谢 [PCL](https://github.com/Meloong-Git/PCL)、[Prism Launcher](https://github.com/PrismLauncher/PrismLauncher)、[HMCL](https://github.com/HMCL-dev/HMCL) 和 [MCA Selector](https://github.com/Querz/mcaselector) 为设计与实现提供参考，也感谢 BMCLAPI、MC 百科和 Minecraft Wiki 提供镜像或资料。

本项目采用 [GNU GPL v3](LICENSE)。第三方代码、图标和资源遵循各自许可，详见[关于与许可](web/docs/launcher/about.md)、[图标来源](src/ErhioLab.Craft.Launcher/Assets/Credits/README.md)和[启动补丁说明](src/ErhioLab.Craft.Launcher/Assets/Launch/README.md)。ELCL 并非 Minecraft 或 Mojang 的官方项目。

## Star 历史

<a href="https://star-history.com/#erhiolab/ELCL&amp;Date">
    <picture>
        <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/svg?repos=erhiolab/ELCL&amp;type=Date&amp;theme=dark" />
        <img src="https://api.star-history.com/svg?repos=erhiolab/ELCL&amp;type=Date" alt="ELCL 的 GitHub Star 历史" width="100%" />
    </picture>
</a>
