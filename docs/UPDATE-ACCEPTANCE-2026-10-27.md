# 自动更新验收记录 — 2026-10-27

## 交付状态

- 本地源代码、`dist` 与发布包为 **1.2.0**，已生成匹配的 RSA 签名 `release/update-feed/1.2.0/update.xml`。
- Build ID：`20261027T045708Z-e0c3d148`。
- 主程序 SHA-256：`736ce4ec9dd1cca703dc7780245c5f76d1d6817ae8d5c4e3a017f32912ca9f2b`。
- ZIP SHA-256：`2a292e32540819e77a5a76920ee14a073618dbca0e196d7dcf0aff1538a11b7b`。
- 线上清单地址实际请求返回 **404**，尚不能宣称线上自动更新已启用。未向 GitHub 上传文件、创建 Release、提交或推送代码。

## 已完成

每日后台检查、自动下载、缓存恢复、手动检查、跳过版本、取消下载、自动检查/下载偏好、重启确认、辅助窗口和未保存预览保护。更新提示放在现有“更多”按钮上，保持工具栏宽度；更新窗口复用主题、按钮与勾选框样式，覆盖简繁英。

独立更新器从缓存执行，验证签名、ZIP 哈希、包内容、版本及目录边界，等待原进程退出，持有更新锁和单实例互斥锁，备份程序文件并执行可恢复事务。安装版同步卸载清单和版本；便携版无需安装。图片、未知文件及浏览数据保留。

发布签名密钥使用创建密钥的 Windows 用户账户通过 DPAPI 加密，只在本机存放；源码包含公钥，发布包不含私钥。具体备份约束见 `AUTO-UPDATE.md`。

## 已验证

- `Test-Updates.ps1`：**61 项通过**。包括错误签名、非预期地址、DTD、大小限制、版本比较、路径穿越、设备名、重复 ZIP 项、内部哈希、损坏下载、安装/便携更新、用户文件保留、废弃文件处理、写入失败回滚、真实子进程中断后的幂等恢复、设置持久化、每日节流、跳过版本、取消检查、缓存离线可用、独立更新器握手和重启。
  - 最终记录：`artifacts/updates/run-d10ea7c960eb4309a72a1188ce9c943c/results.txt`。
- `Test-UpdateRelease.ps1`：**真实 1.1.1 程序 → 最终签名 1.2.0 发布包通过**。旧程序正常退出，新进程自动启动并响应，全部新文件哈希匹配，未知文件和浏览记忆保留。使用隔离目录和配置，不修改用户正在使用的窗口。
  - 最终记录：`artifacts/update-release/f87cdcbfc3b8401396c4b2600fd27851/result.json`。
- `Test-Interaction.ps1`：主界面 18 种尺寸/主题/语言组合、焦点与菜单回归通过；更新窗口 6 种主题/语言组合和最小宽度通过，状态文字与按钮不溢出。WPF 渲染图已检查深色中文、浅色英文。
  - 图像：`artifacts/interaction/updates-zh-CN-Dark.png`、`updates-en-US-Light.png` 等。
- `Test-Browsing.ps1`、`Test-Reliability.ps1`、`Test-ViewerSafety.ps1`、`Test-Installer.ps1`、`Test-Stage2.ps1`、`Test-RepositoryLayout.ps1` 通过。
- 构建、MSBuild、发布目录、ZIP 解包校验、`dist` 校验通过；最终发布包 RuntimeSmoke 通过，包括单实例第二次启动。
- `git diff --check` 通过，只有现有 LF/CRLF 提示；密钥路径确认被 Git 忽略。

## 保留及未验证项

- 原用户进程 PID **19576** 未结束，仍运行旧的已加载版本；原 EXE 保存到 `artifacts/backups/updater-before-20261027-123458/running-previous.exe`。`dist` 已更新，但用户需从托盘退出并重新启动才使用新功能。
- 全量工作备份：`artifacts/backups/updater-before-20261027-123458`。已有图标、浏览功能及 `avatar-work` 工作均保留。
- 没有完整重跑所有截图、打印、前台激活等无关系统测试，不宣称全套 ALL_TESTS 通过。
- 外网分发、实际用户的 GitHub 可达性，以及公开 Release 的下载→升级闭环，需发布附件后再验收。API 查询遇到 GitHub 限流；直接清单地址返回 404。
- EXE Authenticode 状态仍为 NotSigned；清单的 RSA 签名不等于 Windows 代码签名。
- MSBuild 沿用环境中缺少 .NET Framework 4.8 Targeting Pack 的已知警告，通过 GAC 完成编译。
