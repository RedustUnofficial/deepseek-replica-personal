# DeepSeek Replica 桌面版（Windows，浏览器运行）

把同一套前端（`src/`，就是 Android 版用的那一份）打包成一个 Windows 桌面启动器：
双击 **DeepSeekReplica.exe** → 本机 `127.0.0.1:38531` 起一个只监听回环地址的静态服务 →
自动用系统默认浏览器打开应用。不需要 Electron / WebView / Node / .NET SDK。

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

## 工作原理

- `Program.cs`：`TcpListener` 只绑定 `127.0.0.1`，从内嵌的 `web.zip` 资源（构建时用 `/resource:` 编进 exe）读文件，
  按扩展名给 Content-Type；`/static/` 下带 hash 的静态资源长缓存，`index.html` 为 `no-cache`；不存在的无扩展名路径回落到 `index.html`。
- 一个小的 WinForms 窗口显示地址，有「在浏览器中打开」「退出」按钮；关窗口即停服务。
- 已经有一个实例在跑（`/__health` 返回 `deepseek-replica-desktop`）时，再双击 exe 只会把浏览器叫过来。
- 端口默认 **38531**；被别的程序占用会自动顺延（此时窗口里有提示；注意浏览器本地数据是按 `地址:端口` 隔离的，换端口=新数据）。
  也可以 `DeepSeekReplica.exe --port 40000`；`--no-open` 只起服务不开浏览器。

## 和 Android 版的差异

- 同一份前端代码：每轮花费、用量/余额侧边栏、长内容折叠、搜索按角色过滤都有。
- 设置弹窗是桌面版样式：三个开关（显示每轮回复花费 / 侧边栏显示用量与余额 / 自动折叠过长消息）在「设置 → 通用设置」。
- 桌面端新增：侧边栏顶部「搜索对话内容…」按钮，点开是弹窗版搜索（全部 / 我的提问 / AI 回答）。
- 数据保存在浏览器本地（localStorage + IndexedDB，按 `http://127.0.0.1:38531` 这个源隔离）；换浏览器或清站点数据会丢。
- 应用内自动更新、语音原生录音、相册快选等 Android 原生能力没有（浏览器里用网页版对应的能力）。
- 没有自动更新：升级 = 换新的 exe/zip，本地数据在浏览器里不受影响。

## 安全说明

- 只监听 `127.0.0.1`，局域网其它设备访问不到。
- 没有签名证书，从网上下载的 exe 可能触发 SmartScreen「未知发布者」提示；本地编译的不受影响。
- API Key 只保存在浏览器 localStorage，请求从浏览器直连 `api.deepseek.com`。
