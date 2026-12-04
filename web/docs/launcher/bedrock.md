# 下载与启动基岩版

ELCL 可以下载安装 Windows 基岩版。它与 Java 版分开列出，游戏文件和授权由 Windows、Microsoft Store 和 Xbox 服务管理。

## 安装 UWP 或 GDK

1. 打开 **下载 → Bedrock MC**。
2. 选择 **GDK（较新版本）** 或 **UWP（旧版本）**。GDK 需要通过 Microsoft Store 安装或更新 **Gaming Services**。
3. 可以直接从 **最新版本** 选择，也可以展开 **正式版** 或 **预览版**。在顶部输入完整或部分版本号，会展开符合条件的分类。选中版本后，点击页面底部中央的 **开始下载**，再确认安装。建议先退出正在运行的基岩版，并备份重要世界。
4. 在[任务管理](tasks.md)查看进度。安装期间，Windows 负责验证和注册游戏包；若在 Windows 已开始部署后取消，已经完成的安装不会回滚。

列表只显示与当前设备架构匹配的发布。GDK 提供目录中的正式版和预览版，UWP 使用旧版正式版目录。版本目录参考 Bedrock Launcher，游戏包来自 Xbox CDN 或 Microsoft Store 交付服务；有些旧链接不再可用。下载与部署不会授予 Minecraft 授权，也不使用 ELCL 中的 Java 版账户。

同一频道由 Windows 管理，不能像 Java 版一样并列保存多个版本。安装较新包可能更新现有安装；为避免意外丢失世界，ELCL 不会卸载现有版本或强制降级。正式版和预览版各自独立。

## 刷新下载列表

ELCL 启动后会在后台检查 GDK 和 UWP 列表。打开 **下载 → Bedrock MC** 时，有缓存就先显示；查到更新后，列表会自动更新。断网或来源的版本更旧时，保留上次可用的列表。离线能查看缓存，但下载安装包仍需要联网。

需要手动更新时，将鼠标移到下载侧栏的 **Bedrock MC** 上，点击右侧的刷新图标。这会刷新当前选中的 GDK 或 UWP 列表，不影响已安装的游戏。后台检查和手动刷新发现新版本时，按[游戏更新提示](settings.md#游戏更新提示)分别提醒正式版或预览版。

## 启动已安装版本

1. 打开 **启动 → 选择版本**，在左侧 **游戏文件夹** 顶部点击 **Bedrock MC**。列表包含当前 Windows 用户已安装的游戏，包括从 Microsoft Store 或 Xbox 应用安装的版本。安装后没看到条目时，点击侧栏中 **Bedrock MC** 右侧的刷新图标。
2. 点击 **Bedrock MC** 就会把启动目标切到基岩版，并选中上次使用的正式版或预览版。如果没有可恢复的选择，会选中列表中第一个可启动的版本。点击列表中的版本可改选并返回启动页，也可以直接按 **Esc** 返回。
3. 确认启动按钮显示基岩版，再点击按钮启动。想改玩 Java 版时，回到版本选择，点击相应的 Java 游戏文件夹即可恢复该文件夹的版本选择。

列表显示 Windows 应用包版本号，它与下载列表里的游戏版本号可能不同。ELCL 会在本机分别记住 Java 版和基岩版的选择，重启后继续使用最后选定的启动目标。Windows 更新同一频道后，无须重新选择。如果没有可启动的基岩版，启动按钮不可用，不会改为启动 Java 版。

Java、内存、Mods、版本隔离和 ELCL 的 Java 启动参数不适用于基岩版；世界也不在 `.minecraft/versions/` 中。

## 安装或启动失败

- GDK 提示缺少 Gaming Services：先在 Microsoft Store 中确认 Gaming Services 已安装并更新。
- 安装任务报错：先看任务详情与 ELCL 日志。若是同频道已经安装较新版本，保留现有安装，在 **Bedrock MC** 中选择它，再回到启动页启动。
- Windows 已安装但无法从 ELCL 启动：刷新列表，再尝试从 Windows 开始菜单启动。登录和游戏授权提示在游戏、Microsoft Store 或 Xbox 应用中处理。

流程参考 [Bedrock Launcher](https://github.com/BedrockLauncher/BedrockLauncher/tree/lite) 的 Store 交付和 GDK 部署代码。来源与许可可在[关于与许可](about.md)查看。
