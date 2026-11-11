# 1.2.2 同事分享包验证

- 产物：`release/RongView-1.2.2-win-x64.zip`
- 大小：326645 字节（约 319 KiB）。
- ZIP SHA-256：`ea6288b9db9e76a3cb474275d7b459ea05194bbc3290bf1d17d6a24a9259390f`
- 主程序 SHA-256：`cd130aa32cdec5fbe746d12cb4dd8be44558b99aa6205d4c7e1552b2a91f002d`
- 构建：`20261110T061508Z-2ae4cdca`，`-Preview -ProtectedRelease`，完整功能、免激活。

## 分享方式

发送原始 ZIP，完整解压后运行 RongView.exe。不要只复制 EXE。包内有简明中文使用说明，也保留可选的当前用户安装脚本。源码、调试符号、用户设置、日志与私钥不包含在包中。未上传 GitHub、未发送给其他人。

## 已通过

- ZIP 解压后逐文件哈希检查、RSA 签名检查、实际启动与第二进程转交。
- 对解压出的最终包运行 `Test-PackageIntegrity.ps1`：修改主程序、更新器、图标、SVG、安装脚本、使用说明均被拦截；资源缺失、清单删除、无效签名、伪造哈希清单均被拦截。
- 中文及带空格路径、额外用户文件、安装后的完整性验证、签名备份辅助程序恢复、损坏备份拒绝执行。
- 性能/排序/PSD/PSB、图片保存安全、查看器安全、可靠性、交互布局、搜索/缩略图/双图对比、61 项更新测试、GIF、删除撤销、隔离安装升级卸载、截图标注、OCR、翻译恢复、截图几何、窗口识别、活动窗口选择、导航绘制、打印。
- 标准 csproj Release 构建成功；本机缺少 .NET Framework 4.8 Targeting Pack，MSBuild 使用 GAC 并给出框架警告。交付包使用现有兼容编译脚本，已在本机实际启动。

最终包检查目录：`artifacts/release-verification/20261110T061508Z-2ae4cdca/RongView-1.2.2-win-x64`。

最终包防篡改测试目录：`artifacts/integrity-tests/0be2f117cc5e45e6a0acac4a10247754`。

## 尚未通过 / 未验收

- `Test-SingleInstanceActivation.ps1`：`normal:covered` 前台切换断言失败，但请求的 second.png 已在查看器打开。同一测试运行历史 1.2.1 发布包也复现；不能据此断言是本次防篡改变更造成，也未证明仅是环境问题。
- `Test-ScreenshotDpiRecovery.ps1`：窗口/内容尺寸恢复到 5120×1440，但 preferredSelection / preferredReleasesAfterMove 断言失败；未修改此功能实现。
- 因上述失败，不能标记 `Test-All.ps1` 全部通过。中断后已单独运行剩余导航、打印与标准工程构建检查。
- 未在同事的干净电脑验收，未验证真实 Google 在线翻译、公开更新源或 Windows 安装快捷方式/注册表写入。

## 保护边界

签名清单和哈希校验属于基础防篡改；不限制授权、不保证抵御有能力修改校验代码的攻击者、不等于 Windows Authenticode 代码签名。保护构建缺失清单仍会拒绝运行。源码继续保持 MIT 许可。

1.2.1 及更早的更新器不认识新增文件，需要手动完整解压或安装本版。未发布在线更新。
