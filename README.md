<div align="center">

# DeepSeek App Replica

尽可能复刻 DeepSeek 官方手机端（Android）交互与视觉体验的客户端

[![Release](https://img.shields.io/github/v/release/LiJiaHua1024/deepseek-app-replica?style=flat-square&color=2563eb&label=Release)](https://github.com/LiJiaHua1024/deepseek-app-replica/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Android%209%2B-3DDC84?style=flat-square&logo=android&logoColor=white)](https://github.com/LiJiaHua1024/deepseek-app-replica)
[![License](https://img.shields.io/badge/License-GPL%20v3-blue?style=flat-square)](LICENSE)

<br />

[**📥 前往 Releases 下载 APK 安装包**](https://github.com/LiJiaHua1024/deepseek-app-replica/releases/latest) · [**反馈问题**](https://github.com/LiJiaHua1024/deepseek-app-replica/issues)

</div>

---

与官方客户端的区别在于未接入官方账号体系，改为直接输入用户自己的 DeepSeek 开放平台 API Key。官方 App 通过账号登录受限于日常用量配额，而直接接入个人 API Key 采用按量计费（Pay-as-you-go），只要账户额度充裕即可自由使用不受限额打断；同时所有会话数据均保存在设备本地。

## 下载与安装

请前往 [GitHub Releases](https://github.com/LiJiaHua1024/deepseek-app-replica/releases) 页面获取最新发布的 APK 文件，安装至 Android 设备即可使用。

> 当前源码构建的 APK 支持 Android 9（API 级别 28）及以上版本，前端兼容 WebView 63+。兼容测试覆盖 Android 10 的预装 WebView 74、升级后的 WebView 83、Android 11 的预装 WebView 83，以及 Chrome 63/64 时代内核的启动与设置交互。

## 使用步骤

1. 安装并打开应用，点击左上角抽屉菜单进入「设置」。
2. 在 API 配置中填入你在 DeepSeek 开放平台申请的 API Key。
3. 返回主页面即可开始对话，支持深度思考、联网搜索、语音对讲与相册多模态等功能。

---

## 相对上游的改动（个人分支）

在 `v0.10.1` 基础上加了四项：

- **每轮花费**：回复结束后在消息下方显示本轮估算费用与 token 消耗（按官方峰谷价目表本地计算，键值见 `src/services/usage/pricing.ts`）。
- **用量 / 余额侧边栏**：侧边栏底部常驻卡片，显示今日已用、账户余额（`GET /user/balance`）、当前高峰/空闲时段及下次切换倒计时；点击展开明细。
- **长内容折叠**：用户消息与 AI 回复共用同一套折叠组件（`CollapsibleMessage`），超过 6 行默认只显示开头几行并渐隐，可「展开全文 / 收起」。
- **搜索按角色过滤**：抽屉搜索里新增「全部 / 我的提问 / AI 回答」三个范围。

三个开关都在「设置 → 个性化」里，默认开启。价格、节假日与峰谷规则以官方文档为准，本地只做估算。

---

## 应用内更新怎么走

更新清单放在 `dist` 分支，和安装包放在一起：

| 文件 | 用途 |
| --- | --- |
| `dist/update.json` | 版本、大小、sha256、下载源列表 |
| `dist/app-latest.apk` | 当前最新安装包 |

客户端按下面的顺序取，任何一个成功就停：

- **取清单**：`raw.githubusercontent.com` → `gh-proxy.com` → `ghfast.top` → `api.github.com/repos/.../releases/latest`
- **下载**：jsDelivr（按 commit 固定，避免分支缓存）→ jsDelivr 备用节点 → raw → gh-proxy → Release 直链

不走 `api.github.com` 做主通道，是因为它在国内被污染/限流的概率明显高于 `github.com` 和 raw；`release-assets.githubusercontent.com` 也经常被重置。校验靠两层：清单里的 `size` + `sha256`，以及安装前必须与已装应用签名一致（`UpdateRelease.verifyApk`）——所以即使走第三方代理，也装不进伪造的包。

发布新版本：

```bash
# 1. 改 android/app/build.gradle 与 package.json 的版本号
# 2. 构建
gradle -p android assembleRelease
# 3. 更新 dist 分支（清单 + APK）
GH_TOKEN=<token> python tools/publish-dist.py --version 0.10.5 --apk <apk 路径>
# 4. 建 Release 并上传 deepseek-app-replica-v0.10.5.apk
```

## 桌面版（Windows，在浏览器里运行）

`desktop/` 是同一份前端的 Windows 启动器：`DeepSeekReplica.exe` 内嵌 `dist/` 压缩包，
启动后在本机 `127.0.0.1:38531` 起一个只监听回环地址的静态服务，再经 `explorer.exe` 交给默认浏览器
（Edge）**在已有窗口里新开一个标签页**打开。无需 Node / Electron / WebView。
**对话历史、附件、API Key、设置保存在 Edge 默认配置的本地存储里**（不在 exe 文件夹里）。
不要从带 Low Mandatory Label 的沙箱目录（如 `L:\HarnessTest20260904`）启动：exe 会被降成低完整性，
Edge 会空白/弹权限提示；请把文件夹放到桌面等普通位置（启动器会检测并提示）。
下载来的 exe 如弹 SmartScreen，右键属性 → 解除锁定（或运行附带的 `解除锁定.cmd`）。
构建与数据说明见 `desktop/README.md`：

```powershell
powershell -ExecutionPolicy Bypass -File desktop\build.ps1
```

桌面端在「设置 → 通用设置」里有三个显示开关（每轮回复花费 / 侧边栏用量余额 / 自动折叠过长消息），
侧边栏顶部有「搜索对话内容…」入口（弹窗版，支持全部 / 我的提问 / AI 回答）。

---

## 技术架构

项目采用 Android 原生容器承载高性能 Web 交互内核的架构：

- **Android 原生层**：基于 Java 17 与 Android SDK 37（最低兼容 Android 9 / API 28）。通过 WebView 加载本地构建产物，并封装系统级能力：API Key 经 Android Keystore 加密存储、原生麦克风录音采集（`AudioRecord`）、系统相册快速预取以及独立的网页浏览器（`SourceBrowserActivity`）。
- **Web 交互层**：React 18 + TypeScript + Zustand 状态管理，基于 CSS Modules 进行交互细节调优，引入 KaTeX、Mermaid 与 Prism.js 提供排版渲染。
- **构建系统**：Rspack 2 高速打包，与 Gradle `buildWeb` 构建任务无缝联动。

## 源码构建

如果你希望自行从源码编译 APK：

### 环境要求
- Node.js 22.12+ 与 pnpm
- JDK 17+
- Android SDK Platform 37

### 构建步骤
```powershell
# 1. 克隆代码并安装前端依赖
git clone https://github.com/LiJiaHua1024/deepseek-app-replica.git
cd deepseek-app-replica
pnpm install

# 2. 编译生成 Android Debug APK（会自动触发前端构建打包）
.\android\gradlew.bat -p android :app:assembleDebug
```

编译输出路径：`android/app/build/outputs/apk/debug/app-debug.apk`

### 低版本 Android 回归

在 Android Studio 中启动 API 29 或 API 30 模拟器，保留系统镜像预装的 WebView，安装 Debug APK 并保持 API Key 未配置。将下列命令中的序列号换成 `adb devices` 显示的模拟器序列号。

```powershell
node scripts/test-android-onboarding.mjs emulator-5554
```

脚本使用测试 Key 和模拟 API 响应，检查无效 Key 提示、保存 Key 后聊天界面的实际尺寸和可点击性、键盘和侧栏、流式回复，以及重启后能否读取已保存的 Key。

---

## 项目结构

```text
├── android/            # Android 原生容器源码与 Gradle 工程
│   └── app/src/main/   # 原生代码（Keystore 存储、录音机、相册、沙箱浏览器）
├── src/
│   ├── app/            # 应用整体布局、主题体系与 Android 平台适配
│   ├── components/     # UI 组件库（聊天流、输入框、搜索抽屉、设置面板等）
│   ├── services/       # 业务逻辑（API 请求、流式解析、会话存储与备份）
│   ├── i18n/           # 界面语言及 DeepSeek Android 翻译资源
│   └── utils/          # 通用工具函数
├── rspack.config.ts    # Rspack 打包配置
└── package.json        # 项目配置与脚本入口
```

---

## 免责声明

本项目仅供个人技术研究与前端/移动端交互学习交流使用，非 DeepSeek 官方发布版本。项目内所有商标、标识及版权均归其各自所有者所有。

## 开源协议

本项目采用 [GPL-3.0 许可证](LICENSE)。部分基础代码源自 DeepSeek 官方开源的 [chat-demo](https://github.com/deepseek-ai/chat-demo)（基于 MIT 许可证），依其条款保留原作者版权声明。
