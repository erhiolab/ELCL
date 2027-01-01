# 发布流程

ELCL 和 ELCLC 可以单独发布，也可以从同一个提交分别发布。版本号使用 **主版本.副版本.测试版本** 三段数字。第三段是版本号的一部分，不再使用第四段或预发行标签。

| 组件 | 标签示例 | GitHub 附件 | Latest |
| --- | --- | --- | --- |
| ELCL 启动器 | `ELCL-v0.0.3` | Windows x64 的两个单文件 EXE 和校验清单 | 是 |
| ELCLC 核心库 | `ELCLC-v0.0.3` | `ErhioLab.Craft.Launcher.Core.dll` 和校验清单 | 否 |

## 1. 修改版本号

只修改要发布的项目，在对应文件的 `<Version>` 中填写三段数字，例如 `0.0.3`。标签大小写和版本号必须与对应组件一致。

- ELCL 使用 `src/ErhioLab.Craft.Launcher/ErhioLab.Craft.Launcher.csproj`。
- ELCLC 使用 `src/ErhioLab.Craft.Launcher.Core/ErhioLab.Craft.Launcher.Core.csproj`。

## 2. 编写更新日志

对照该组件上次发布的标签和仓库根目录的 `临时更新日志.md`，整理本次变化，优先说明升级注意事项。首次拆分时，以原来的联合发布标签为基准。

- 启动器写入 `web/docs/changelog/elcl/v0.0.3.md`。
- 核心库写入 `web/docs/changelog/elclc/v0.0.3.md`。

同步组件目录下的 `index.md`、更新日志首页和 `web/docs/.vitepress/config.mts` 侧栏。归档临时日志。标签与项目版本不符或缺少对应页面时，构建会停止。

## 3. 提交变更，构建并部署官网

检查代码、版本号、日志和工作流都已提交。推送主分支，从准备打标签的提交构建网站。首次构建时先在 `web/` 运行 `pnpm install`。

```powershell
git status --short
git push origin main
Push-Location web
pnpm build
Pop-Location
```

将 `web/artifacts/docs-site/` 部署到官网。发布前确认对应的 [ELCL 日志](https://elcl.erhio.cn/changelog/elcl/v0.0.3.html)或 [ELCLC 日志](https://elcl.erhio.cn/changelog/elclc/v0.0.3.html)可以直接打开。GitHub 发布说明使用带 `.html` 的地址。

可在仓库根目录运行对应命令预演打包。两个输出目录分别是 `artifacts/publish/ELCL/` 和 `artifacts/publish/ELCLC/`。

```powershell
./tools/publish-elcl.ps1 -ReleaseTag ELCLC-v0.0.3
./tools/publish-elcl.ps1 -ReleaseTag ELCL-v0.0.3
```

## 4. 创建标签

在包含新工作流、且与官网构建一致的提交上操作。只发布一个组件时，只执行对应命令。以下示例中的版本号需要替换为本次版本。

```powershell
git tag -a ELCLC-v0.0.3 -m "ELCLC v0.0.3"
git tag -a ELCL-v0.0.3 -m "ELCL v0.0.3"
```

## 5. 推送并验证

分别推送本次创建的标签。普通分支推送不会发布。

```powershell
git push origin ELCLC-v0.0.3
git push origin ELCL-v0.0.3
```

在 GitHub Actions 查看 **Publish ELCL or ELCLC**。完成后检查对应 Release 的附件、更新日志链接和 `SHA256SUMS.txt`，确认 Latest 指向启动器。

### v0.0.4 的一次性兼容发布

只推送 `ELCL-v0.0.4`。工作流先发布启动器并标为 Latest，再从同一提交创建 `v0.0.4` 标签和对应 Release，附上完全相同的两个 EXE 和校验清单。请保留这两份发布，旧启动器按实际标签查找更新，修改发布标题无效。如果仅兼容发布失败，在 Actions 中重跑失败的任务。

之后继续使用 `ELCL-v` 加三段版本号，无需额外标签。
