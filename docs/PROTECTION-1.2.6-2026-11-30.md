# 1.2.6 品牌保护与混淆交付记录

日期：2026-11-30。范围：官方包完整性与实际启动入口保护、适度代码混淆；保留免费离线使用。未购买/接入 Windows Authenticode 证书，未修改 MIT 许可，未提交或推送 Git、未发布线上 Release。

## 交付

- 完整包：`release/RongView-1.2.6-win-x64.zip`。
- 已解压目录：`release/RongView-1.2.6-win-x64`，入口为 `RongView.exe`。
- 更新清单：`release/update-feed/1.2.6/update.xml`，已用原有私钥签名，仅保留本地。
- 构建 ID：`20261130T084301Z-a5cb3afd`。
- EXE SHA-256：`76237b90df6fcbb837c9b745ddcda11f2823d68ecf9ab77d50072d601b0af5ac`。
- ZIP SHA-256：`0288d99950c425081354fbeb5a0a6b10c9e6b81e984b328fda2ca9151f7ff236`。

当前工作目录原有 SVG、连续浏览和贴图功能改动予以保留，保护包基于此工作树构建。实施前备份位于 `artifacts/backups/protection-before-20261130-162221`。运行中的 `dist/RongView.exe` 未关闭或覆盖，仍为旧版；使用新版前应正常退出旧程序，再从上述新目录启动。

1.2.5 及更早更新器的白名单不支持新增 SVG 渲染器，首次升级请完整解压到新目录或使用安装脚本。不要单独复制 EXE，也不要直接把这个清单发布为旧客户端可以自动升级的保证。

## 已实施

1. 签名清单 schema 2 绑定入口名、产品名、发布者、版权和版本，并校验最终程序、资源、脚本及说明的 SHA-256。
2. 校验实际运行进程和程序集路径，防止改名副本借用同目录中的正版 EXE 通过验证。完整目录可移动、快捷方式可改名；程序入口保持 `RongView.exe`。
3. 主程序与更新器使用固定版本 Obfuscar 2.2.50 进行内部类型/私有符号重命名及字符串隐藏。保留公共接口、属性、事件和原生接口兼容性。
4. 构建工具包下载及缓存均校验固定 SHA-256；混淆失败时停止发布。对混淆后的最终文件签名，映射表仅保存在本地 `artifacts/obfuscation`。
5. 发布流程自动检查实际产物、防止映射/工具/私钥进入发布包，并运行解压后真实程序的启动及单实例检查。
6. 保留旧 schema 1 辅助程序备份恢复验证；普通开发/Visual Studio 构建不混淆，也不强制要求完整性清单。

保护目的是提高修改和逆向成本。客户端校验与混淆不保证无法破解，也不会撤销现有 MIT 源码许可。无激活、机器绑定或联网使用限制。

## 验证结果

| 验证 | 结果 | 证据 |
| --- | --- | --- |
| 原始包、移动到中文/空格目录、改名快捷方式 | 通过 | `artifacts/integrity-tests/bb55a2be407447598a95fbc748ac3c54` |
| 改名 EXE 旁保留正版 EXE | 已拒绝 | 同上 |
| 修改主程序/更新器/图标/安装脚本/说明/SVG 渲染器、缺失文件 | 已拒绝 | 同上 |
| 清单缺失、无效 RSA、伪造哈希及品牌、启动时降为 schema 1 | 已拒绝 | 同上 |
| 合法旧 schema 辅助程序备份恢复、损坏备份拦截、安装后完整性 | 通过 | 同上 |
| 混淆后的看图、WPF 文件名绑定、中文搜索与翻图、贴图旋转/镜像、双图对比 | 通过 | `artifacts/protected-behavior/bcb477c393684bd0ad6384fea1d5d093` |
| 混淆后的真实 WinRT OCR、截图裁切、翻译结果/复制、失败保留原文和网页入口 | 通过 | 同上；翻译服务使用模拟响应，不是 Google 网络可用性验收 |
| 最终 ZIP 解压后的启动、响应及单实例交接 | 通过 | `artifacts/protection-final-release-20261130.log` |
| 更新协议/事务回归 | 63 项通过 | `artifacts/protection-update-regression-20261130.log` |
| 最终混淆更新器替换 1.2.5 程序、重启 1.2.6、逐文件哈希及用户文件/浏览记忆保留 | 通过 | `artifacts/update-release/2c7a2bba1c4b4175ba2ec72e1f126279/result.json` |

更新实测使用新版更新器和本地签名包，未验证旧版更新器通过互联网下载并安装本版。没有上传 GitHub，线上端到端验收尚未进行。

## 全量回归边界

`Test-All.ps1 -Preview -RuntimeSmoke` 在前台焦点检查处失败，不能标注为全量通过。此前已完成的仓库布局、图像安全/SVG、连续浏览、可靠性、界面交互、搜索/对比/浏览记忆、更新、GIF、删除恢复、安装、批注、OCR、翻译、启动、截图几何及窗口识别检查通过。后续导航视觉、打印、贴图变换和 Visual Studio 工程构建另行通过。

- 单实例再次打开被遮挡窗口：图片已打开，但 `normal:covered` 前台焦点断言失败；单独复测仍失败。对本次修改前备份源码重新编译后也复现同一失败，证据在 `artifacts/protection-before-comparison/69455f8c01e84941b6076c6d1766ccf0/activation.txt`。正式 1.2.5 历史包在此次单独测试中通过。根因未定位，本次没有修改焦点实现。
- 高 DPI 截图恢复：首次后续检查失败，独立复测通过；修改前备份源码的对照检查也通过。保留初次失败证据，不宣称此项已消除环境/时序不稳定性。
- Visual Studio/MSBuild 构建成功，但本机缺少 .NET Framework 4.8 targeting pack，使用 GAC 引用并产生 MSB3644 警告；正式构建及运行检查通过，不代表已做干净系统验收。

日志：`artifacts/protection-source-regression-20261130.log`、`artifacts/protection-activation-retest-20261130.log`、`artifacts/protection-dpi-retest-20261130.log`。

## 后续构建

```powershell
./tests/Test-All.ps1 -Preview -RuntimeSmoke
./scripts/build.ps1 -Preview -ProtectedRelease
./scripts/build-release.ps1 -Preview -UseExistingBuild
```

每次新版本需先提升版本号，已生成的发布包不可覆盖。构建和密钥维护见 `docs/AUTO-UPDATE.md`。不要删除 `artifacts/update-signing`，不要重新初始化既有签名私钥。
