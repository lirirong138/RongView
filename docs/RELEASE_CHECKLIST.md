# RongView 发布检查清单

## 构建前

- 确认没有运行中的 `RongView.exe`。
- 更新 `src\RongView\Properties\AssemblyInfo.cs` 的程序集版本与 `CHANGELOG.md`。
- 运行 `tests\Test-All.ps1 -RuntimeSmoke`。

## 生成发布包

```powershell
powershell -ExecutionPolicy Bypass -File .\build-release.ps1
```

## 发布前人工确认

- 在至少一台 Windows 10/11 x64 电脑上打开 JPEG、PNG、GIF、PSD、PSB 和一张带 EXIF 方向的照片。
- 检查深色/浅色主题、截图标注、复制、保存、调整尺寸和贴图。
- 验证注册与取消注册脚本；不得覆盖 Windows `UserChoice`。
- 对正式 ZIP 执行病毒扫描，并核对 `.zip.sha256`。
- 当前构建未做代码签名；公开分发前应使用可信代码签名证书签名 EXE 和安装包。
