# RongView 自动更新

## 用户侧行为

从 1.2.0 开始支持自动更新。旧版本需要完整解压或安装一次 1.2.0。程序启动 12 秒后检查，长期开启时每小时判断是否距上次检查已满 24 小时；失败的检查同样节流，离线不弹窗。

默认开启自动检查、自动下载。后台下载后，“更多”按钮显示绿色圆点，“更多 → 软件更新”或“设置 → 关于 → 软件更新”可查看版本、下载状态、更新说明，关闭自动检查/下载，取消下载，跳过版本或手动重试。点击“重启更新”才退出并安装，关闭窗口/退出托盘不会隐式安装。

重启更新会检查是否仍有未保存的旋转/镜像、图片写入、截图或其他辅助窗口；有则保留现场并提示先处理。隐藏到托盘不等于退出，不会触发文件替换。

图片不上传。更新服务只请求公开版本清单与程序包，无内置 GitHub token。服务地址固定为 `https://github.com/lirirong138/RongView/releases/latest/download/update.xml`。连接失败、404 或签名不符均不触碰已安装文件。

## 发布新版本

版本号固定为三段正式版本，例如 `1.2.1`，不接收预发布版本或降级。

1. 修改 `src/RongView/Properties/AssemblyInfo.cs` 的三处版本号，更新 README 与 CHANGELOG。
2. 用 PowerShell 7 执行 `./scripts/build.ps1 -Preview`，运行 `./tests/Test-Updates.ps1` 及与变更相关的回归测试。
3. 执行 `./scripts/build-release.ps1 -Preview -UseExistingBuild`。产生完整 ZIP、版本目录和 SHA-256 文件，并自动解包检查。
4. 在持有签名密钥的 Windows 账户执行：

   ```powershell
   ./scripts/New-UpdateManifest.ps1 -Archive ./release/RongView-1.2.1-win-x64.zip -NotesFile ./release-notes.txt
   ```

   `NotesFile` 为纯文本，最多 4000 字。省略时只显示版本号。输出 `release/update-feed/1.2.1/update.xml`；脚本会解包验证待签名 ZIP，并检查它使用的公钥和当前签名密钥一致。

5. 在 GitHub 仓库创建**草稿 Release**，tag 必须为 `v1.2.1`。同时上传 `RongView-1.2.1-win-x64.zip`、对应 `.zip.sha256` 和上一步的 **`update.xml`**。清单文件名不能改成带版本号的名称。
6. 确认全部附件上传完毕后，将草稿发布为正式的 Latest Release；不要标记 prerelease。先放齐附件再发布，防止用户取得只有清单或只有 ZIP 的半成品版本。
7. 从不登录 GitHub 的环境访问清单地址，确认返回 200；用上一版本点击“检查更新”，完成下载、重启与版本确认。

GitHub latest 资产链接规则见 [官方说明](https://docs.github.com/en/repositories/releasing-projects-on-github/linking-to-releases)。此仓库必须可公开读取发布附件；私有仓库需要另行建立公开分发仓库并修改固定源后重新打包。

已发布版本不可覆盖同名 ZIP；修正问题必须升版本号并重新签名。不要删除旧版本附件。未来迁移下载域名或公钥，需要先用现有信任链发布迁移版本。

## 签名密钥

验证公钥嵌入 `UpdateTrust.cs`，私钥不进入源码、Git 或发布包。初始化工具 `Initialize-UpdateSigning.ps1` 仅用于尚未配置的项目，已固定公钥时拒绝重新生成。

当前本机密钥位于 `artifacts/update-signing/private-key.dpapi`，使用创建它的 Windows 用户 DPAPI 加密。应在同一个 Windows 用户账户签名，不能在沙箱用户下解密。目录被 Git 忽略，发布检查也禁止包含 `.dpapi/.key/.pem/.pfx` 文件。

**请备份该加密密钥和对应 Windows 用户凭据/配置。仅复制 DPAPI 文件到另一台电脑或新账户通常无法解密；丢失密钥后不能给已有用户签发更新，只能让用户手动安装新信任链版本。** 不要清理 `artifacts/update-signing`，也不要把密钥当成普通构建缓存。

清单签名使用 RSA-3072 / SHA-256，验证原始 payload 字节，外层 Base64 避免 XML 格式化造成签名歧义。它保障更新来源和包完整性，但不等于 Windows Authenticode 代码签名；当前 EXE 仍未签名，SmartScreen 信誉与证书签名需另行处理。

## 更新事务与恢复

- 缓存位于 `%LOCALAPPDATA%/RongView/Updates/<安装路径摘要>/`，每个安装目录独立。
- 下载大小限制 128 MiB，ZIP 解压总大小限制 512 MiB，清单限制 64 KiB；拒绝路径穿越、重复文件、设备名、符号链接和目录联接。
- 主程序验证签名与 ZIP 哈希，独立更新器再次验证；完整解压、逐文件校验及版本验证通过后才通知主程序退出。辅助程序自身从缓存运行，可替换安装目录中的更新器。
- 安装期间持有目录独占锁及当前用户/会话单实例互斥锁，后续启动暂停。不会强行终止其他 RongView 进程或提权。
- 只修改受限的程序文件目录；更新前将旧文件持久写入 `.rongview-update-backup-<编号>` 并落盘事务日志，再逐文件原子替换。未变动的废弃程序文件可清除；已修改的废弃文件保留。
- 失败恢复备份，异常中断保留事务日志，下次启动先恢复。备份损坏或文件仍被占用时停止，不假称成功。
- 当前用户安装记录同步新版本及卸载文件清单；未知文件和 `%LOCALAPPDATA%/RongView` 中的设置、浏览记忆不参与替换。
- 每次成功更新保留一份旧文件备份，可在确认新版本稳定后清理。已成功安装但新版本本身存在逻辑问题，不会自动判定并降级；可退出程序后人工从备份恢复，或发布更高版本修复。

自动恢复覆盖文件替换中断，不保证存储介质损坏、断电造成的硬件级数据丢失，或手动删除/篡改恢复备份后的恢复。

## 验证

`tests/Test-Updates.ps1` 使用每次新生成的临时测试密钥和隔离安装目录，覆盖签名、版本、URL、路径、ZIP、校验、安装/便携、保留用户文件、旧文件清理、写入失败回滚、进程中断恢复、偏好和节流、后台下载与取消、独立更新器等待旧进程退出及重启新版本。测试不读取生产私钥。

`tests/Test-Interaction.ps1` 覆盖更新窗口三种语言、深浅主题、最小宽度、状态文字和工具栏提示。外网发布与真实用户网络端到端验收需在正式上传附件后进行；本地事务测试不能替代线上验收。
