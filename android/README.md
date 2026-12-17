# 幕间译 Android 版 · 0.5.0

在其他应用里长按选词，点 **aha翻译** 查看简体中文译文。遇到图片、游戏菜单等选不中的文字，可以用 **框选翻译** 截取一张画面，拖动选区，确认后在小窗里看结果。

应用使用 Java 和 Android 系统 API，最低支持 Android 8.0（API 26），目标 API 35。安装后在首页保存自己的 DeepSeek API Key。翻译需要联网，调用费用由服务商按账户用量收取。

## 使用

| 场景 | 操作 |
| --- | --- |
| 可以选中文字 | 选中后点「aha翻译」。应用使用自定义菜单时，试试「分享 → 幕间译」。 |
| 只能复制文字 | 复制后点控制中心的「翻译剪贴板」，核对内容后再点「翻译」。 |
| 无法选中文字 | 在控制中心编辑快捷开关，添加「框选翻译」。回到目标页面，点该按钮并允许系统截屏。拖动框选，可重画，点「翻译选区」提交。 |
| 常用浮钮 | 自愿开启「幕间译 · 选词翻译浮钮」无障碍服务。点浮钮后也可选「框选屏幕」。长按隐藏浮钮。 |
| 已保存截图 | 从相册分享给幕间译，或在首页点「选择截图或图片」。 |

拖动小窗标题可以移位，也可以点「上下移」「收起」或「复制译文」。系统定制、应用的选词菜单和受保护页面会影响可用性。部分设备无法添加第三方快捷开关。屏幕捕获使用单次授权，获取有效画面后停止，不录音。

## 数据与权限

- 系统选词入口会直接把选中的文字发给 DeepSeek。分享和剪贴板入口先显示预览。图片和屏幕框选经确认后发送选区 JPEG，选「整图」会发送整张图片。请避开密码、私信等敏感内容。
- 通过系统屏幕捕获和前台服务获取画面。截取的屏幕在内存中处理，应用不将它保存到相册。系统可能显示录屏授权提示或状态图标。
- 浮钮使用可选的无障碍服务。选区事件可能包含整段文字，应用短暂保留选中部分，跳过标为密码的输入框。兼容显示模式可能需要「显示在其他应用上层」权限。控制中心框选可独立使用。
- API Key 在本机使用 Android Keystore 保护，网络请求直接发往 DeepSeek。提交问题时请遮住密钥、个人信息和原文。

## 在 Windows 构建

准备 JDK 17、Android SDK Platform 35、Android SDK Build Tools 36.0.0。将 JDK 的 bin 放进 PATH，设置 ANDROID_HOME 指向 SDK 目录。以下命令在仓库根目录的 PowerShell 中运行。

~~~powershell
cd android
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -DebugSign
~~~

生成的本机调试包位于 `outputs/interlude-debug.apk`。省略 `-DebugSign` 可生成未签名的 `outputs/interlude-unsigned.apk`。构建脚本使用 SDK 内的 aapt2、D8、zipalign 和 apksigner。可通过 `ANDROID_PLATFORM_JAR` 指定单独存放的 API 35 android.jar。

调试签名在本机首次构建时生成，保存在 `work/debug.keystore`，采用标准调试口令，仅用于本地测试。请勿提交密钥或用调试签名发行。自编译包和其他签名的同包名安装包不能互相覆盖，建议使用测试设备。

## 运行测试

将 Maven 3.9 的 bin 加入 PATH。在 android 目录运行以下命令。首次运行需要从 Maven Central 和 Google Maven 下载测试依赖。

~~~powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test
~~~

依赖已缓存时可加 `-Offline`。JUnit 和 Robolectric 测试覆盖选词入口、浮钮、图像裁剪、模拟授权、截屏资源释放、小窗交互和流式响应处理。测试使用模拟服务，无需真实 API Key。仍需在设备上检查系统授权、厂商菜单、截屏效果及真实翻译服务。

## 源码与许可

- [应用源码](src/java/cn/mujianyi/mobile/) 与 [权限和入口声明](src/AndroidManifest.xml)
- [界面资源](res/) 与 [测试代码](tests/)
- 沿用仓库根目录的 [Apache License 2.0](../LICENSE)。第三方服务适用其各自条款。
