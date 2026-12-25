# DeepSeek Replica 桌面版（Windows，浏览器运行）

把同一套前端（`src/`，就是 Android 版用的那一份）打包成一个 Windows 桌面启动器：
双击 **DeepSeekReplica.exe** → 本机 `127.0.0.1:38531` 起一个只监听回环地址的静态服务 →
用系统 **Edge / Chrome** 打开一个独立的 `--app` 窗口。不需要 Electron / WebView / Node / .NET SDK。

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
| `desktop\release\DeepSeekReplica-Desktop-v<版本>-win-x64.zip` | 发给别人的压缩包（exe + 使用说明） |

要求：Windows 10/11（自带 .NET Framework 4.8 的 `csc.exe` 即可编译），构建前需 `pnpm build` 能产出 `dist/`。

## 数据在哪（可移动）

所有运行数据都在 exe 旁边的 **`data\profile`** 里 —— 它是应用专用的浏览器配置目录
（Chromium 的 `--user-data-dir`）：IndexedDB（对话历史、附件）、localStorage（API Key、设置）都写在这里。

```
DeepSeekReplica-Desktop\
├─ DeepSeekReplica.exe
├─ 使用说明.txt
└─ data\profile\            ← 第一次启动自动创建
```

- **整个文件夹可以移动 / 改名 / 换盘**，只要关闭窗口后再搬，双击 exe 历史都在。
- 这是独立配置，不受系统默认浏览器的清缓存 / 换浏览器影响。
- 不要删 `data\profile`；要备份就复制整个 `data` 文件夹。

启动器查找浏览器的顺序：**Edge → Chrome**（从 .NET Framework 启动器拉起 Chrome 在本机实测会崩 0x80000003，Edge 正常）。
都没有时回退系统默认浏览器（那样数据就在默认浏览器配置里，不随文件夹走）。

## 工作原理

- `Program.cs`：`TcpListener` 只绑定 `127.0.0.1`，从内嵌的 `web.zip` 资源（构建时用 `/resource:` 编进 exe）读文件，
  按扩展名给 Content-Type；`/static/` 下带 hash 的静态资源长缓存，`index.html` 为 `no-cache`；不存在的无扩展名路径回落到 `index.html`。
- 用 `msedge.exe --app=http://127.0.0.1:38531/ --user-data-dir=<exe 目录>\data\profile --no-first-run --no-default-browser-check --disable-background-mode --no-sandbox --window-size=1240,860` 打开应用窗口。
  **`--no-sandbox` 是必须的**：从本启动器（.NET Framework exe）拉起 Edge 时，沙箱渲染进程会崩，窗口空白
  （profile 里没有 renderer 进程、还留下 Crashpad dump）；关掉沙箱后 renderer 正常、页面可加载。
  排错可用环境变量 `DEEPSEEK_REPLICA_DEBUG_PORT=9555`，启动器会追加 `--remote-debugging-port` 便于 CDP 检查。
- 一个小的 WinForms 窗口显示地址与本地数据路径，有「打开应用窗口」「退出」按钮；关窗口即停服务。
- 已经有一个实例在跑（`/__health` 返回 `deepseek-replica-desktop`）时，再双击 exe 只会把应用窗口叫过来。
- 端口默认 **38531**；被别的程序占用会自动顺延（数据按 `地址:端口` 隔离，换端口会看到另一份数据）。
  也可以 `DeepSeekReplica.exe --port 40000`；`--no-open` 只起服务不开浏览器。
- `data\launcher.log` 记录启动器打开浏览器时的日志（排错用）。

## 和 Android 版的差异

- 同一份前端代码：每轮花费、用量/余额侧边栏、长内容折叠、搜索按角色过滤都有。
- 设置弹窗是桌面版样式：三个开关（显示每轮回复花费 / 侧边栏显示用量与余额 / 自动折叠过长消息）在「设置 → 通用设置」。
- 桌面端侧边栏顶部有「搜索对话内容…」按钮：弹窗版搜索（全部 / 我的提问 / AI 回答）。
- 应用内自动更新、语音原生录音、相册快选等 Android 原生能力没有（浏览器里用网页版对应的能力）。
- 没有自动更新：升级 = 换新的 exe，`data` 文件夹不用动。
- 旧版（≤0.10.6）桌面版的数据在系统默认浏览器配置里，0.10.7 换成文件夹内配置后是空的；
  要迁移就在旧版「设置 → 数据管理」导出 ZIP，再到新版导入。

## 安全说明

- 只监听 `127.0.0.1`，局域网其它设备访问不到。
- 没有签名证书，从网上下载的 exe 可能触发 SmartScreen「未知发布者」提示；本地编译的不受影响。
- API Key 只保存在本文件夹的浏览器配置里，请求从浏览器直连 `api.deepseek.com`。
