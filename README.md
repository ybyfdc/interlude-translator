# 幕间译 · Windows 与 Android

**[Android 手机版源码与构建说明](android/README.md)** · 支持划词翻译、手动框选屏幕、图片翻译和可拖动译文小窗。

## Windows 桌面源码

幕间译是基于 [Translumo](https://github.com/ramjke/Translumo) 的 Windows WPF 翻译工具。此公开版本来自桌面客户端分支，支持框选截图、OCR 识别、译文布局和桌面覆盖显示，并保留了 OCR 分组及快捷键等回归检查。

### 构建

在 Windows 10 或 11 上准备支持 .NET 8 目标的 .NET SDK，并安装所需的 Windows OCR 语言包。

~~~powershell
dotnet build Translumo.sln -p:SkipBinariesExtract=true
~~~

主程序入口位于 src/Translumo。可在应用里选择 OCR 和翻译服务。使用需要账号的翻译服务时，请在本机配置自己的凭据。第三方 OCR 模型和 Python 运行时可按所选 OCR 引擎单独配置。

### 目录

- src/Translumo 是 WPF 界面、系统托盘、热键和框选交互。
- src/Translumo.OCR、src/Translumo.Processing 和 src/Translumo.Translation 分别负责文字识别、处理和翻译。
- tests 存放不依赖截图素材的回归程序。

公开版使用 Windows DPAPI 为当前 Windows 用户保护本机设置，使用独立的设置文件。界面支持手动撤回或在切换应用时撤回译文。标准的 Windows 快捷键只响应用户预先配置的组合键。

### Windows 版来源与许可

- 基于 Aleksei Vekhov 与项目贡献者维护的 [Translumo](https://github.com/ramjke/Translumo)，其 Apache-2.0 许可保存在 LICENSE。公开版对截图交互、OCR 处理、界面主题、图标和设置保存做了修改。
- JetBrains Annotations 的版权和许可声明保留在源码文件顶部。其他 .NET 依赖通过 NuGet 安装，随附的项目文件记录了各依赖和版本。
- 公开版含 OCR、翻译、桌面覆盖层和用户主动设置的快捷键。界面图标和背景使用了独立替代资源。
