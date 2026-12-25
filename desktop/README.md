# DeepSeek Replica 桌面版（Windows，浏览器标签页）

把同一套前端（`src/`，就是 Android 版用的那一份）打包成一个 Windows 桌面启动器：
双击 **DeepSeekReplica.exe** → 本机 `127.0.0.1:38531` 起一个只监听回环地址的静态服务 →
通过系统 shell（`explorer.exe`）把网址交给默认浏览器，**在已经打开的 Edge 窗口里新开一个标签页**。
不需要 Electron / WebView / Node / .NET SDK。

## 构建

```powershell
# 在仓库根目录（source/）
powershell -ExecutionPolicy Bypass -File desktop\build.ps1
# 想跳过 pnpm build（dist 已是最新）：加 -SkipWeb
```

产物：

| 路径 | 说明 |
| --- | --- |
| `desktop\build\DeepSeekReplica.exe` | 单文件启动器（内嵌 dist 压缩包，约 2.9 MB） |
| `desktop\release\DeepSeekReplica-Desktop-v<版本>-win-x64.zip` | 发给别人的压缩包（exe + 使用说明 + 解除锁定.cmd） |

要求：Windows 10/11（自带 .NET Framework 4.8 的 `csc.exe` 即可编译），构建前需 `pnpm build` 能产出 `dist/`。

## 数据在哪

- 对话历史 / 附件 / API Key / 设置都在**默认浏览器的本地存储**里（Edge 默认配置：
  `%LOCALAPPDATA%\Microsoft\Edge\User Data\Default\Local Storage`、`IndexedDB`）。
- 不在 exe 文件夹里。启动器自己的 `data\launcher.log` 只是日志。
- 所以：文件夹可以随便搬；但把文件夹搬到别的电脑/换一个 Windows 账户，历史不会跟着走
  （要迁就旧版「设置 → 数据管理」导出 ZIP → 新版导入）。

## 重要：不要从“低完整性”文件夹里启动

DSH 的沙箱工作区 `L:\HarnessTest20260904` 上带 Windows 的 **Mandatory Label\Low**。
从这种文件夹里启动 exe，Windows 会把进程降成低完整性（实测同一 exe 在 `C:\...\Temp` 是 Medium，
在 `L:\HarnessTest20260904` 下就是 Low），随之：

- 从启动器拉起的 Edge 渲染进程沙箱会崩 → 窗口空白；
- 或者弹“**Microsoft Edge 未响应，因为现有实例正在以提升的权限运行。是否要用普通权限重启现有实例?**”，点“是”会关掉所有 Edge 窗口。

把整个文件夹放到**普通位置**（桌面、文档等）就行。启动器会检测自己是否在低完整性下运行：
如果是，弹一个提示框并退出（提示把文件夹复制到桌面）。

## 浏览器怎么开

```
explorer.exe "http://127.0.0.1:38531/"
```

由已经在运行的 explorer（普通完整性）转交默认浏览器（Edge）→ Edge 在已有窗口里新开一个标签页，
和手点一个链接一样。不走 `--app`、不建独立 profile、不加特殊参数。

> 早期版本试过 `msedge.exe --app=... --user-data-dir=<文件夹>\data\profile` 独立窗口 + 数据进文件夹的方案，
> 但因为启动器在低完整性目录下运行，Edge 继承后要么沙箱崩（空白），要么和正常 Edge 实例冲突（权限弹窗），
> 所以改成现在这样：数据和正常浏览一样放在 Edge 默认配置里。

## 工作原理

- `Program.cs`：`TcpListener` 只绑定 `127.0.0.1`，从内嵌的 `web.zip` 资源（构建时用 `/resource:` 编进 exe）读文件，
  按扩展名给 Content-Type；`/static/` 下带 hash 的静态资源长缓存，`index.html` 为 `no-cache`；不存在的无扩展名路径回落到 `index.html`。
- 小的 WinForms 窗口显示地址，有「在浏览器中打开」「退出」按钮；关窗口即停服务。
- 已经有一个实例在跑（`/__health` 返回 `deepseek-replica-desktop`）时，再双击 exe 只会把这个标签页重新打开。
- 端口默认 **38531**；被别的程序占用会自动顺延（数据按 `地址:端口` 隔离，换端口会看到另一份数据）。
  也可以 `DeepSeekReplica.exe --port 40000`；`--no-open` 只起服务不开浏览器。
- `data\launcher.log` 记录启动器打开浏览器时的日志（排错用）。

## SmartScreen（“Windows 已保护你的电脑”）

从网上下载的 exe 带 Mark-of-the-Web（Zone.Identifier），未签名 → 会弹 SmartScreen。
最简单：右键 exe → 属性 → 勾选「解除锁定」→ 确定；或运行附带的 `解除锁定.cmd`
（等价于 PowerShell `Unblock-File .\DeepSeekReplica.exe`）。本地构建/拷贝过来的没有 MOTW，不会弹。
要彻底免掉需要可信的代码签名证书（自签对 SmartScreen 没用）。

## 和 Android 版的差异

- 同一份前端代码：每轮花费、用量/余额侧边栏、长内容折叠、搜索按角色过滤都有。
- 设置弹窗是桌面版样式：三个开关（显示每轮回复花费 / 侧边栏显示用量与余额 / 自动折叠过长消息）在「设置 → 通用设置」。
- 桌面端侧边栏顶部有「搜索对话内容…」按钮：弹窗版搜索（全部 / 我的提问 / AI 回答）。
- 应用内自动更新、语音原生录音、相册快选等 Android 原生能力没有（浏览器里用网页版对应的能力）。
- 没有自动更新：升级 = 换新的 exe。
- 数据在 Edge 默认配置里，和日常浏览共用（清浏览器数据会一起清掉，注意）。

## 安全说明

- 只监听 `127.0.0.1`，局域网其它设备访问不到。
- API Key 保存在 Edge 的本地存储里，请求从浏览器直连 `api.deepseek.com`。
