# RongView 界面与交互整理 · 2026-10-25

本轮执行优化方案中的 B 阶段：工具栏、画布、状态栏、辅助窗口共享样式、快捷键与焦点。保留上一轮可靠性与打印/OCR/翻译工作，未改动 `avatar-work/`，未提交 Git。原始方案记录见 [整体优化方案](OPTIMIZATION-2026-10-23.md)，上一轮记录见 [可靠性验收](PHASE1-ACCEPTANCE-2026-10-24.md)。

## 已实施

| 区域 | 当前行为 |
| --- | --- |
| 工具栏 | 固定单行，左侧打开与列表，中部切图/播放/缩放，右侧保存/打印/截图与“编辑、导出、更多”；不足 1000 DIP 时收起打开文件夹和 100% 按钮，菜单及快捷键仍可用 |
| 编辑与导出 | 编辑收纳旋转、镜像、还原预览和删除；导出收纳保存、另存、打印、缩放导出、复制图片与路径。菜单保留固定操作标识，去掉标题中的快捷键后仍能正确禁用 |
| 画布 | 默认 Grid 为图片区域棋盘格，跟随缩放、旋转、镜像、平移；外侧画布使用中性色。原全画布棋盘格可在“更多 → 画布背景”或设置中重新选择，纯色选项继续保留 |
| 切图箭头 | 鼠标靠近画布左右边缘时显示，隐藏时不拦截点击和拖动；可选择始终显示，并保存偏好 |
| 状态栏 | 序号、文件名、尺寸、格式和大小持续可见；长文件名省略且可悬停查看路径，文件大小使用已加载元数据；操作提示独立显示 6 秒，缩放不会覆盖提示 |
| 预览变换 | 旋转/镜像后显示“还原预览”，同时还原变换状态和实际 ScaleTransform；提示预览修改需要保存才会写入文件 |
| 焦点 | 输入框、列表和菜单保留控件自身操作；异步加载图片不再强制抢走列表焦点；按钮保留 Enter/空格，增加可见焦点框；点击画布将键盘焦点明确交给画布 |
| 快捷键 | 匹配精确修饰键，Ctrl+C 仍为路径，Ctrl+Alt+C 复制图片，自定义截图快捷键冲突时截图优先；F1 打开说明页；Esc 优先退出全屏或纯图片模式 |
| 辅助窗口 | 提取 ViewerUiTheme，共享现有颜色与按钮/文本框样式；OCR/翻译沿用深浅主题、窗口边框和主按钮。翻译窗口不足 940 DIP、OCR 窗口不足 660 DIP 时使用分页；反复缩放保留输入内容，操作按钮可换行，Tab 可离开文本框 |

没有加入缩略图、搜索、对比、裁剪等 C/D 阶段功能。本轮导航使用按需显示，没有加入持续动画。

## 自动与视觉验证

- 新增 `tests/Test-Interaction.ps1` 及隔离的 WPF 测试程序；屏蔽注册表、托盘、单实例与全局热键注册，使用测试设置和透明 PNG 样本。
- 主窗口覆盖简中、英文、繁中 × 深/浅主题 × 780/980/1180 DIP，共 18 组：单行、边界、按钮互不重叠、图片区域棋盘格、文件信息与提示分离、还原变换、隐藏箭头不拦截输入。
- 在真实 WPF 窗口中验证文本框 Delete/Enter、列表切图后焦点保持、按钮 Enter/空格不被主窗口提前处理、按钮聚焦时 F11 仍可进入/退出全屏、焦点边框、画布空格默认不启动幻灯片。
- 空白状态下，三种语言的编辑、导出、纯图片菜单都正确禁用；“复制路径”同名资源键也纳入状态判断。
- 辅助窗口覆盖三语 × 深/浅主题 × 720/1120 DIP，共 12 组；重复宽窄切换，检查编辑内容保留与按钮边界。
- 实际查看主窗口深浅主题以及 OCR/翻译宽窄布局的 WPF 渲染图；修正了英文菜单点击区重叠、多行文本被共享样式垂直居中的问题。
- 最终构建运行 `tests/Test-All.ps1 -Preview -SkipBuild`，结果 `ALL_TESTS=PASS`：仓库结构、Stage2、SafeDocuments、ViewerSafety、Reliability、Interaction、GIF、删除恢复、隔离安装、截图标注、OCR、翻译、发布、截图几何、窗口识别、活动窗口选择、单实例、DPI 恢复、导航渲染、打印及 MSBuild 均完成。

主要证据：`artifacts/interaction/results.txt`、`artifacts/interaction/viewer-*.png`、`artifacts/interaction/translation-*.png`、`artifacts/phase2-test-all-final.log`、`artifacts/phase2-release-final.log`。

正式程序校验：`artifacts/phase2-production-release.json`、`artifacts/phase2-production-check.json`。最终核对进程 PID 67700，用户 `WS-86C3AC02\admin`，路径为正式 dist，响应正常；最终版本再次通过实际 F1 打开说明页及控件树核对。

## 正式程序验证边界

正常用户桌面中的正式 `dist/RongView.exe` 已完成启动、二次打开和单实例检查，并能读取工具栏控件树。实际 F1 按键成功打开“快捷键与操作”，控件树包含复制图片、自定义截图快捷键等说明；Esc 关闭说明页。

桌面截图工具返回 `FrameArrived timed out`，刷新窗口重试后返回 `window capture timed out`；通过控件点击还返回 `coordinate input geometry is unavailable`。因此正式窗口的像素级截图与鼠标菜单验收未完成，不能以控件树或源码渲染替代。WPF 的真实窗口布局与焦点专项测试已通过。

尚未验证多显示器及 125%/150%/200% 实机缩放、实物打印、在线翻译服务可用性。完整回归中的翻译测试使用替身；截图桌面验证环境为 1920×1080、96 DPI。MSBuild 仍提示缺少 .NET Framework 4.8 Targeting Pack，使用 GAC 引用后完成编译。

## 备份与发布

- 开始前源码、测试、文档、补丁与正式目录：`artifacts/backups/phase2-before-20261025-215821/`。
- 原正式 1.0.7 完整目录：同一备份根下 `dist-replaced/`。
- 菜单状态最后修正前的临时 1.0.8 包保存在同一备份根下 `candidate-1-release/`，不作为最终交付。
- 最终版本：1.0.8；构建 ID：`20261025T141338Z-761b6f04`。
- 最终正式程序：`E:\Codex\RongView\dist\RongView.exe`；`Test-Release -RuntimeSmoke` 通过，包含启动、响应与二次打开。
- 最终发布包：`E:\Codex\RongView\release\RongView-1.0.8-win-x64.zip`。
- EXE SHA-256：`F2F57825CDC0226A4CE2BC43FB1FE50D1AC27C3B23B193CA154C46D67EC496FC`。
- ZIP SHA-256：`1787fd5d33b47d0a405aa4cd187d952032a88f4fd4c3c194ca8a24ac8ecff39b`。
- Preview、发布目录、ZIP 解包目录和正式 dist 的 EXE 哈希一致，发布清单逐项核验通过。
- 源码 Git 基线 `4e4e5c66e87653dceb86c596fc023aa94f4c84db`，`sourceDirty=true`；来源以构建记录中的每文件哈希为准，未将基线提交冒充完整构建内容。
- 被替换的临时 1.0.8 正式目录保存在备份根下 `candidate-1-dist/`。所有旧版本均保留；最终包取 `release/` 下这一份。
