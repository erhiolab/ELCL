# 发布流程

ELCL 和 ELCLC 随同一个 Git 标签打包，但项目版本号分别维护。先修改有更新的项目版本号、整理更新日志并提交，再构建和部署文档站。确认线上日志能打开后，推送标签触发 GitHub Actions。

## 1. 修改有更新的项目版本号

只修改本次有更新的项目文件中的 `<Version>`，版本号不带 `v`。两个项目的版本号不必相同。

- ELCL：`src/ErhioLab.Craft.Launcher/ErhioLab.Craft.Launcher.csproj`
- ELCLC：`src/ErhioLab.Craft.Launcher.Core/ErhioLab.Craft.Launcher.Core.csproj`

正式版使用三段数字，标签须匹配其中一个项目。测试版使用四段数字，标签可以匹配任一项目的四段版本，也可以在任一项目的三段基准版本后追加测试序号。例如，发布 `v0.0.2.2` 时，ELCL 可以是 `0.0.2.2`，未改动的 ELCLC 仍是 `0.0.2.1`。

GitHub Actions 根据推送的标签触发构建。启动器安装包按标签命名并记录该发布版本，供自更新识别；随安装包一起发布的 ELCLC DLL 保留核心库项目自己的版本。

## 2. 编写更新日志

从仓库根目录的 `临时更新日志.md` 整理本次发布的内容。对照上次发布标签，按 **ELCL** 和 **ELCLC** 分开写，破坏性变更和升级注意事项放在前面。

- **正式版**必须有独立页面，例如 `web/docs/changelog/v0.0.1.md`。同时更新 `web/docs/changelog/index.md` 的版本列表和 `web/docs/.vitepress/config.mts` 的更新日志侧栏。
- **测试版**也可以写独立页面，例如 `web/docs/changelog/v0.0.1.2.md`。没有独立页面时，自动生成的 GitHub Release 说明会链接到更新日志总览。

## 3. 提交所有更新，构建并部署文档

在仓库根目录检查并提交本次发布所需的代码、版本号和文档，确保没有把临时文件或本地配置一起提交。然后推送 `main`，让源码和官网使用同一份提交。

```powershell
git status --short
git add -A
git diff --cached --check
git diff --cached --stat
git commit -m 'chore(release): 准备发布'
git push origin main
```

从这次提交构建文档。首次构建或尚未安装依赖时，先在 `web/` 运行 `pnpm install`。

```powershell
Push-Location web
pnpm build
Pop-Location
```

将生成的 `web/artifacts/docs-site/` 部署到官网。部署完成后，先打开线上页面确认内容是本次发布的版本：正式版或有独立日志的测试版检查 `https://elcl.erhio.cn/changelog/标签号.html`，没有独立日志的测试版检查更新日志总览。Release 中的直达链接保留 `.html` 后缀。普通分支推送不会发布安装包。

## 4. 创建标签

在发布提交上创建注释标签，根据渠道任选一个命令。下列标签仅为示例，请换成实际要发布且尚未使用的标签。

```powershell
git tag -a v0.0.1 -m '发布 v0.0.1'
```

```powershell
git tag -a v0.0.1.2 -m '发布测试版 v0.0.1.2'
```

推送前可以用 `git show --no-patch 标签号` 确认标签指向的是刚才部署文档所用的提交。

## 5. 推送标签并确认发布

用 `git push origin <标签号>` 只推送本次发布的标签。例如：

```powershell
git push origin v0.0.1
```

测试版对应的命令是 `git push origin v0.0.1.2`。标签推送成功只代表触发发布流程，还需要到 GitHub Actions 等待 **Publish ELCL and ELCLC** 成功。

最后在 GitHub Releases 确认版本、官网更新日志链接和四个附件：两个 Windows x64 启动器 EXE、ELCLC 的 `ErhioLab.Craft.Launcher.Core.dll`，以及 `SHA256SUMS.txt`。测试版应标记为预发行版，不应替换最新正式版。
