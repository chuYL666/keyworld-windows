# Keyworld for Windows

把 macOS 菜单栏小工具 **Keyworld** 搬到 Windows 上的实现：41 套机械轴实录、3D 键帽试打、
全局按键音效、录制导出 WAV。原版是 Swift/AppKit 应用，本仓库用 .NET Framework 的
WinForms 重写了外壳，界面沿用原版网页，声音素材从原版安装包里逐文件还原（带哈希校验）。

## 直接使用

**方式一：安装包（推荐）** —— 下载 `dist/Keyworld-Setup.exe` 双击，选安装位置后点「安装」。
默认装到 `%LOCALAPPDATA%\Programs\Keyworld`，装的时候会顺手建桌面和开始菜单快捷方式、
勾上开机自启；不需要管理员权限，装完在「设置 → 应用」里能看到 Keyworld 并能正常卸载。
升级时直接再运行一次安装包，会覆盖旧版本、保留轴体偏好和按键统计。
支持静默：`Keyworld-Setup.exe /S`（等同于 `--silent`）、`--dir=<路径>` 指定目录、
`uninstall.exe --uninstall /S` 静默卸载。

**方式二：便携包** —— 下载 `dist/Keyworld-Windows.zip` 解压，双击 `Keyworld.exe`，
不写注册表安装信息，整个目录复制走就能用。

两种方式都需要系统自带 Microsoft Edge 作为界面渲染引擎（Win10/11 都有）。

## 功能

- **41 套轴体实录**：CHERRY、Gateron、Kailh、Topre、Alps 等，可搜索、可试听。
- **键盘试打**：网页里打字或点键帽，按下/抬起都有对应声音；立体键盘跟随高亮。
- **全局按键音效**：在其他应用里打字也有声音，由主程序用 `waveOut` 直接播放，
  窗口关掉缩进托盘也照响。
- **录制导出 WAV**：录一段自己的敲击，导出成音频文件。
- **托盘驻留**：点 × 只是收进托盘，托盘菜单里「退出」才真正结束进程。
- **开机自启**：写 `HKCU\...\Run`，界面按钮和托盘勾选双向同步。
- **单实例**：重复双击不会开出第二个进程、第二个托盘图标，只会把已有实例的卡片弹出来。
- **记住轴体**：选择存进注册表，下次打开自动恢复。
- **按键统计**：今日/本周（周一起）/本月/每分钟/本次/累计，24 小时分布，每个键的明细热力，可关闭统计、可清零。
- **30 天趋势**：近 30 天每日按键曲线（托盘卡片和网页各有一张），最多保留 30 天、更早的自动覆盖。
- **钩子自检**：键盘钩子被系统静默卸掉时会自动觉察并重装（钩子回调只入队，重活交给工作线程），避免"程序还在但打字没声音"。
- **内置更新**：检查清单 → 下载 → 自动替换 → 自动重启，全程在软件里完成。

## 目录结构

```
Keyworld.exe            主程序（WinForms + 回环 HTTP 服务 + 全局键盘钩子 + waveOut 音频）
app/index.html          界面（原版网页 + 一小段 Windows 桥接脚本）
app/sounds/*.wav        41 套轴体录音
app/sounds/*.json       每套录音的按键片段索引
build/build.ps1         编译脚本（用系统自带 csc.exe，无需 VS / .NET SDK）
build/build_setup.ps1   打包安装包（生成 dist/Keyworld-Setup.exe）
build/setup/Setup.cs    安装/卸载向导（WinForms 自绘，内嵌 payload）
build/setup/payload.ps1 把运行时文件打成自定义容器 payload.bin
build/patch_page.cjs    从原版网页生成 app/index.html
src/Keyworld.cs         主程序源码（C# 5）
dist/                   发行包与更新清单
```

## 自己编译

```powershell
powershell -ExecutionPolicy Bypass -File build\build.ps1
```

只用 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`，产物是同目录的
`Keyworld.exe`。改 `app/index.html` 请改 `build/patch_page.cjs` 后运行
`node build\patch_page.cjs`（它会覆盖 `app/index.html`）。

## 更新机制

程序启动时按以下顺序确定「清单地址」：

1. 注册表 `HKCU\Software\Keyworld\UpdateManifestUrl`（字符串）
2. exe 同目录的 `update.json`
3. 源码里内置的默认地址（仓库根目录的 `update.json`）

清单格式：

```json
{"version":"0.3.6","url":"https://.../<提交号>/dist/Keyworld-Windows.zip","notes":"这次改了什么"}
```

`url` 一律写成**带提交号的固定地址**（例如
`https://gh-proxy.com/https://raw.githubusercontent.com/chuYL666/keyworld-windows/<sha>/dist/Keyworld-Windows.zip`）。
原因：`main` 分支上的大文件会被 GitHub 与加速线路缓存几分钟，刚推完立刻点更新会拿到上一版包；
换成提交号后地址唯一、内容不可变，缓存就影响不到它。

发版流程：

1. 改 `AppVersion` → 编译 → 打包 `dist/Keyworld-Windows.zip` → 提交并推送，记下这次的提交号
2. 把根目录 `update.json` 的 `version`、`notes` 写好，`url` 换成上一步提交号的固定地址
3. 再提交推送一次。老版本点「检查更新」即可升级

## 声音来源与许可

录音来自 Mechvibes（Hải Nguyễn）、KBSim（Thomas Lai）、Thock（MWLabs）、
Button Sounds（Josh Comeau / Dimitri Bouriez）和 A1. ☆ 的 Akko 录音，许可为 MIT 或
CC BY 4.0。具体署名见 `app/SOURCES.txt` 与各 `app/LICENSE-*.txt`。

界面与素材版权归原作者，本仓库仅做 Windows 平台移植。
