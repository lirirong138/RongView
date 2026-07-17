# 荣学长看图 / RongView

荣学长看图是一款 Windows 本地图片查看工具，支持图片浏览、截图标注、贴图参考、基础编辑和文件关联。

## 主要功能

- 打开单张图片或图片文件夹
- 上一张、下一张、首页、末页导航
- 适应窗口、实际大小、缩放和平移
- 左旋、右旋、保存、另存为
- 截图、截图标注、复制图片、复制路径
- 图片贴到屏幕，支持置顶、透明度和批量管理
- 纯图片模式、全屏、窗口置顶
- 深色/浅色主题和多种图片背景
- 简体中文、繁体中文、英文界面
- 删除图片后支持 Ctrl+Z 撤销
- 支持注册为 Windows 图片打开方式

## 构建

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

构建产物：

```powershell
.\dist\RongView.exe
```

## 运行

直接启动：

```powershell
.\dist\RongView.exe
```

打开文件或文件夹：

```powershell
.\dist\RongView.exe "D:\Pictures"
```

注册图片文件关联：

```powershell
powershell -ExecutionPolicy Bypass -File .\Register-RongView.ps1
```

## 快捷键

| 快捷键 | 功能 |
| --- | --- |
| `Ctrl+O` | 打开图片 |
| `Ctrl+Shift+O` | 打开文件夹 |
| `Left` / `Right` | 上一张 / 下一张 |
| `Up` / `Down` | 上一张 / 下一张 |
| `PageUp` / `PageDown` | 上一张 / 下一张 |
| `Home` / `End` | 第一张 / 最后一张 |
| `+` / `-` | 放大 / 缩小 |
| `Ctrl+0` | 适应窗口 |
| `Ctrl+1` | 实际大小 |
| `[` / `]` | 左旋 / 右旋 |
| `Ctrl+S` | 保存 |
| `Ctrl+Shift+S` | 另存为 |
| `Ctrl+C` | 复制图片路径 |
| `Ctrl+Z` | 撤销删除 |
| `F11` / `Enter` | 全屏 |
| `Space` | 播放 / 停止幻灯片 |
| `Delete` | 删除当前图片 |
| `Esc` | 退出全屏或关闭 |
