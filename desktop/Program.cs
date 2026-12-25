// DeepSeek Replica 桌面版启动器（Windows）。
// 一个无外部依赖的小程序：把打包进来的前端 dist（web.zip 资源）通过本机 127.0.0.1 的 HTTP 服务提供出来，
// 然后调用系统默认浏览器打开。没有 Electron / WebView 依赖。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

    [assembly: AssemblyTitle("DeepSeek Replica")]
    [assembly: AssemblyDescription("DeepSeek Replica 桌面版（在浏览器中运行）")]
    [assembly: AssemblyProduct("DeepSeek Replica Desktop")]
    [assembly: AssemblyCompany("RedustUnofficial")]
    [assembly: AssemblyVersion("0.10.6.0")]
    [assembly: AssemblyFileVersion("0.10.6.0")]

namespace DeepSeekReplica.Desktop
{

    internal sealed class Asset
    {
        public byte[] Data;
        public string ContentType;
        public bool Immutable;
    }

    internal static class WebAssets
    {
        private const string ResourceName = "DeepSeekReplica.Web.zip";

        public static Dictionary<string, Asset> Load()
        {
            var result = new Dictionary<string, Asset>(StringComparer.Ordinal);
            Assembly assembly = Assembly.GetExecutingAssembly();
            using (Stream stream = assembly.GetManifestResourceStream(ResourceName))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("内嵌的 web.zip 资源缺失：" + ResourceName);
                }
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
                {
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        string name = entry.FullName.Replace('\\', '/').TrimStart('/');
                        if (name.Length == 0) continue;
                        byte[] data;
                        using (Stream input = entry.Open())
                        using (var buffer = new MemoryStream())
                        {
                            input.CopyTo(buffer);
                            data = buffer.ToArray();
                        }
                        string path = "/" + name;
                        result[path] = new Asset
                        {
                            Data = data,
                            ContentType = ContentTypes.For(path),
                            Immutable = path.StartsWith("/static/", StringComparison.Ordinal)
                        };
                    }
                }
            }
            return result;
        }
    }

    internal static class ContentTypes
    {
        public static string For(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            switch (ext)
            {
                case ".html": return "text/html; charset=utf-8";
                case ".js": case ".mjs": return "text/javascript; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".json": return "application/json; charset=utf-8";
                case ".svg": return "image/svg+xml";
                case ".png": return "image/png";
                case ".jpg": case ".jpeg": return "image/jpeg";
                case ".gif": return "image/gif";
                case ".webp": return "image/webp";
                case ".ico": return "image/x-icon";
                case ".woff": return "font/woff";
                case ".woff2": return "font/woff2";
                case ".ttf": return "font/ttf";
                case ".otf": return "font/otf";
                case ".txt": case ".md": return "text/plain; charset=utf-8";
                case ".map": return "application/json; charset=utf-8";
                case ".wasm": return "application/wasm";
                case ".mp3": return "audio/mpeg";
                case ".wav": return "audio/wav";
                case ".mp4": return "video/mp4";
                default: return "application/octet-stream";
            }
        }
    }

    internal sealed class LocalServer : IDisposable
    {
        public const string AppId = "deepseek-replica-desktop";
        private readonly TcpListener listener;
        private readonly Dictionary<string, Asset> assets;
        private readonly CancellationTokenSource stopped = new CancellationTokenSource();
        private static readonly byte[] NewLine = new byte[] { 13, 10, 13, 10 };

        public int Port { get; private set; }

        public LocalServer(int port, Dictionary<string, Asset> assets)
        {
            this.assets = assets;
            Port = port;
            listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            Task.Run(new Func<Task>(AcceptLoop));
        }

        private async Task AcceptLoop()
        {
            while (!stopped.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException)
                {
                    if (stopped.IsCancellationRequested) break;
                    continue;
                }
                TcpClient accepted = client;
                var ignored = Task.Run(new Action(() => Handle(accepted)));
            }
        }

        private void Handle(TcpClient client)
        {
            try
            {
                using (client)
                {
                    client.NoDelay = true;
                    client.SendTimeout = 15000;
                    client.ReceiveTimeout = 5000;
                    using (NetworkStream stream = client.GetStream())
                    {
                        string head = ReadHead(stream);
                        if (head == null) return;
                        string[] lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
                        if (lines.Length == 0) return;
                        string[] parts = lines[0].Split(' ');
                        if (parts.Length < 2)
                        {
                            SendText(stream, 400, "Bad Request", "bad request", false);
                            return;
                        }
                        string method = parts[0];
                        string target = parts[1];
                        bool headOnly = method == "HEAD";
                        if (method != "GET" && !headOnly)
                        {
                            SendText(stream, 405, "Method Not Allowed", "method not allowed", false);
                            return;
                        }

                        string path = NormalizePath(target);
                        if (path == null)
                        {
                            SendText(stream, 400, "Bad Request", "bad request", headOnly);
                            return;
                        }

                        if (path == "/__health")
                        {
                            string json = "{\"app\":\"" + AppId + "\",\"version\":\"" + BuildInfo.Version + "\",\"port\":" + Port + "}";
                            Send(stream, 200, "OK", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json), "no-store", headOnly);
                            return;
                        }

                        Asset asset;
                        if (!assets.TryGetValue(path, out asset))
                        {
                            // SPA 兜底：没有扩展名的路径一律回 index.html
                            bool looksLikeFile = path.LastIndexOf('.') > path.LastIndexOf('/');
                            if (!looksLikeFile && assets.TryGetValue("/index.html", out asset))
                            {
                                // fall through
                            }
                            else
                            {
                                asset = null;
                            }
                        }
                        if (asset == null)
                        {
                            SendText(stream, 404, "Not Found", "not found", headOnly);
                            return;
                        }
                        string cache = asset.Immutable ? "public, max-age=31536000, immutable" : "no-cache";
                        Send(stream, 200, "OK", asset.ContentType, asset.Data, cache, headOnly);
                    }
                }
            }
            catch (IOException)
            {
                // 浏览器关闭连接等，忽略
            }
            catch (SocketException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private static string NormalizePath(string target)
        {
            string path = target;
            if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                try { path = new Uri(path).AbsolutePath; } catch { return null; }
            }
            int cut = path.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0) path = path.Substring(0, cut);
            try { path = Uri.UnescapeDataString(path); } catch { return null; }
            if (path.Length == 0 || path[0] != '/') path = "/" + path;
            if (path.Contains("..")) return null;
            if (path.IndexOf('\0') >= 0) return null;
            return path;
        }

        private static string ReadHead(NetworkStream stream)
        {
            var buffer = new MemoryStream();
            var chunk = new byte[1];
            int matched = 0;
            while (buffer.Length < 32 * 1024)
            {
                int read;
                try { read = stream.Read(chunk, 0, 1); }
                catch (IOException) { return null; }
                if (read <= 0) break;
                buffer.WriteByte(chunk[0]);
                if (chunk[0] == NewLine[matched])
                {
                    matched++;
                    if (matched == 4) return Encoding.ASCII.GetString(buffer.ToArray(), 0, (int)buffer.Length - 4);
                }
                else
                {
                    matched = chunk[0] == NewLine[0] ? 1 : 0;
                }
            }
            return null;
        }

        private static void SendText(NetworkStream stream, int status, string reason, string text, bool headOnly)
        {
            Send(stream, status, reason, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(text), "no-store", headOnly);
        }

        private static void Send(NetworkStream stream, int status, string reason, string contentType,
            byte[] body, string cacheControl, bool headOnly)
        {
            var header = new StringBuilder();
            header.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
            header.Append("Content-Type: ").Append(contentType).Append("\r\n");
            header.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            if (cacheControl != null) header.Append("Cache-Control: ").Append(cacheControl).Append("\r\n");
            header.Append("X-Content-Type-Options: nosniff\r\n");
            header.Append("Referrer-Policy: no-referrer\r\n");
            header.Append("Connection: close\r\n\r\n");
            byte[] headerBytes = Encoding.ASCII.GetBytes(header.ToString());
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (!headOnly && body.Length > 0) stream.Write(body, 0, body.Length);
            stream.Flush();
        }

        public void Dispose()
        {
            if (stopped.IsCancellationRequested) return;
            stopped.Cancel();
            try { listener.Stop(); } catch { }
        }
    }

    internal static class Browser
    {
        private static void Log(string message)
        {
            try
            {
                string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                Directory.CreateDirectory(directory);
                File.AppendAllText(Path.Combine(directory, "launcher.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + "\r\n");
            }
            catch
            {
            }
        }

        /// <summary>直接 ShellExecute 一个网址（默认浏览器自己决定怎么开）。</summary>
        public static void Open(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception error)
            {
                Log("Open failed: " + error);
            }
        }

        /// <summary>
        /// 通过已经在运行的 explorer.exe（普通完整性）去打开网址：
        /// 默认浏览器会在它已有的窗口里新开一个标签页，和手点链接一样。
        /// 不能直接 ShellExecute：这个启动器在本机以低完整性（Low integrity）运行，
        /// 直连会把 Edge 继承成低完整性实例，出现沙箱渲染崩 / “现有实例正在以提升的权限运行”等弹窗。
        /// </summary>
        public static void OpenInBrowser(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + url + "\"") { UseShellExecute = true });
                Log("OpenInBrowser via explorer: " + url);
            }
            catch (Exception error)
            {
                Log("OpenInBrowser explorer failed: " + error);
                Open(url);
            }
        }

        /// <summary>询问端口上是不是已经在跑的 DeepSeek Replica 桌面服务</summary>
        public static bool IsOurServer(int port)
        {
            try
            {
                using (var client = new TcpClient())
                {
                    IAsyncResult ar = client.BeginConnect(IPAddress.Loopback, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(400)) return false;
                    client.EndConnect(ar);
                    client.ReceiveTimeout = 800;
                    using (NetworkStream stream = client.GetStream())
                    {
                        byte[] request = Encoding.ASCII.GetBytes(
                            "GET /__health HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\n\r\n");
                        stream.Write(request, 0, request.Length);
                        using (var reader = new StreamReader(stream, Encoding.UTF8))
                        {
                            string response = reader.ReadToEnd();
                            return response.Contains(LocalServer.AppId);
                        }
                    }
                }
            }
            catch
            {
                return false;
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly LocalServer server;
        private readonly string url;

        public MainForm(LocalServer server, string url, bool portFallback)
        {
            this.server = server;
            this.url = url;
            Text = "DeepSeek Replica";
            ClientSize = new Size(446, 232);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9F);
            BackColor = Color.White;

            var title = new Label
            {
                Text = "DeepSeek Replica",
                Font = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(20, 16)
            };
            var statusLabel = new Label
            {
                Text = portFallback
                    ? "默认端口被占用，已改用其他端口。已在浏览器新标签页中打开："
                    : "已在浏览器的新标签页中打开（和手点链接一样）。关闭本窗口将停止服务。",
                AutoSize = false,
                Size = new Size(404, 36),
                Location = new Point(22, 56),
                ForeColor = Color.FromArgb(90, 90, 90)
            };
            var linkLabel = new LinkLabel
            {
                Text = url,
                AutoSize = true,
                Location = new Point(22, 94),
                LinkColor = Color.FromArgb(77, 107, 254),
                ActiveLinkColor = Color.FromArgb(77, 107, 254)
            };
            linkLabel.LinkClicked += delegate { Browser.OpenInBrowser(url); };

            var dataLabel = new Label
            {
                Text = "对话历史保存在浏览器的本地存储里（Edge 默认配置），不在本文件夹。",
                AutoSize = false,
                AutoEllipsis = true,
                Size = new Size(404, 18),
                Location = new Point(22, 120),
                ForeColor = Color.FromArgb(130, 130, 130)
            };

            var open = new Button
            {
                Text = "在浏览器中打开",
                Size = new Size(132, 32),
                Location = new Point(22, 152)
            };
            open.Click += delegate { Browser.OpenInBrowser(url); };

            var quit = new Button
            {
                Text = "退出",
                Size = new Size(88, 32),
                Location = new Point(166, 152)
            };
            quit.Click += delegate { Close(); };

            Controls.AddRange(new Control[] { title, statusLabel, linkLabel, dataLabel, open, quit });
            AcceptButton = open;
            CancelButton = quit;
            FormClosing += delegate { server.Dispose(); };
        }
    }

    internal static class Program
    {
        private const int DefaultPort = 38531;
        private const int PortTries = 10;

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr processHandle, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returnLength);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        /// <summary>
        /// 当前进程是否以低完整性（Low integrity）运行。
        /// 带 Mandatory Label\Low 的文件夹（DSH 的沙箱工作区 L:\HarnessTest20260904 就是）里启动的 exe
        /// 会被 Windows 降成低完整性，子进程浏览器随之异常（沙箱渲染崩 / 权限弹窗）。
        /// </summary>
        private static bool IsLowIntegrity()
        {
            IntPtr token;
            if (!OpenProcessToken(GetCurrentProcess(), 0x0008, out token)) return false;
            try
            {
                int need = 0;
                GetTokenInformation(token, 25, IntPtr.Zero, 0, out need);
                if (need <= 0) return false;
                IntPtr buffer = Marshal.AllocHGlobal(need);
                try
                {
                    int length;
                    if (!GetTokenInformation(token, 25, buffer, need, out length)) return false;
                    IntPtr sid = Marshal.ReadIntPtr(buffer);
                    int rid = Marshal.ReadInt32(sid, 8);
                    return rid < 0x2000;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                CloseHandle(token);
            }
        }

        [STAThread]
        private static void Main(string[] args)
        {
            int port = DefaultPort;
            bool openBrowser = true;
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg == "--no-open")
                {
                    openBrowser = false;
                }
                else if (arg == "--port" && i + 1 < args.Length)
                {
                    int.TryParse(args[++i], out port);
                }
                else if (arg.StartsWith("--port=", StringComparison.Ordinal))
                {
                    int.TryParse(arg.Substring("--port=".Length), out port);
                }
            }
            if (port < 1024 || port > 65535) port = DefaultPort;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (IsLowIntegrity())
            {
                MessageBox.Show(
                    "这个文件夹带上了 Windows 的“低完整性”标记（通常在沙箱 / 受控工作区里，比如 DSH 的工作目录）。\n\n" +
                    "从这里启动，浏览器也会被降成低权限：页面会空白，还会弹“现有实例正在以提升的权限运行”。\n\n" +
                    "请把整个文件夹复制到桌面等普通位置（例如 C:\\Users\\你的用户名\\Desktop）后再双击 DeepSeekReplica.exe。",
                    "DeepSeek Replica", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // 已有实例在跑：把应用窗口叫到当前地址
            for (int i = 0; i < PortTries; i++)
            {
                int candidate = port + i;
                if (Browser.IsOurServer(candidate))
                {
                    if (openBrowser) Browser.OpenInBrowser("http://127.0.0.1:" + candidate + "/");
                    return;
                }
            }

            Dictionary<string, Asset> assets;
            try
            {
                assets = WebAssets.Load();
            }
            catch (Exception error)
            {
                MessageBox.Show("无法加载内嵌的界面资源：\n" + error.Message, "DeepSeek Replica");
                return;
            }

            LocalServer server = null;
            int actualPort = 0;
            for (int i = 0; i < PortTries; i++)
            {
                int candidate = port + i;
                try
                {
                    server = new LocalServer(candidate, assets);
                    actualPort = candidate;
                    break;
                }
                catch (SocketException)
                {
                    // 该端口被别的程序占用，换下一个
                }
            }
            if (server == null)
            {
                MessageBox.Show("从 " + port + " 到 " + (port + PortTries - 1) + " 的端口都被占用，无法启动本地服务。\n" +
                    "请先关闭占用端口的程序，或用 --port 指定其它端口。", "DeepSeek Replica");
                return;
            }

            string url = "http://127.0.0.1:" + actualPort + "/";
            if (openBrowser) Browser.OpenInBrowser(url);
            Application.Run(new MainForm(server, url, actualPort != port));
            server.Dispose();
        }
    }
}
