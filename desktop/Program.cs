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
        /// <summary>找系统里可用的 Chromium 内核浏览器（Chrome 优先，其次 Edge）</summary>
        public static string FindChromium()
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates = new string[]
            {
                // Edge 优先：从本启动器（.NET Framework）拉起 Chrome 时实测会崩（0x80000003），Edge 正常
                Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe"),
                Path.Combine(pf, @"Google\Chrome\Application\chrome.exe"),
                Path.Combine(pf86, @"Google\Chrome\Application\chrome.exe"),
                Path.Combine(local, @"Google\Chrome\Application\chrome.exe"),
            };
            foreach (string candidate in candidates)
            {
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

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

        public static void Open(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                try { Process.Start("cmd", "/c start \"\" \"" + url + "\""); } catch { }
            }
        }

        /// <summary>
        /// 用独立的浏览器配置目录（Chromium 的 --user-data-dir）打开一个精简的应用窗口。
        /// IndexedDB（对话历史、附件）与 localStorage（API Key、设置）都写进这个目录，
        /// 目录在 exe 旁边，整个文件夹搬走历史也跟着走。
        /// </summary>
        public static bool OpenApp(string url, string profileDirectory)
        {
            string exe = FindChromium();
            if (exe == null)
            {
                Open(url);
                return false;
            }
            try
            {
                Directory.CreateDirectory(profileDirectory);
                var info = new ProcessStartInfo(exe);
                // --no-sandbox：从本启动器（.NET Framework exe）拉起 Edge 时，沙箱化的渲染进程会崩，
                // 窗口变空白（profile 里只有 browser/gpu，没有 renderer）。关掉沙箱后正常。
                string debugPort = Environment.GetEnvironmentVariable("DEEPSEEK_REPLICA_DEBUG_PORT");
                string extra = string.IsNullOrEmpty(debugPort) ? "" : " --remote-debugging-port=" + debugPort;
                info.Arguments = "--app=\"" + url + "\"" +
                    " --user-data-dir=\"" + profileDirectory + "\"" +
                    " --no-first-run --no-default-browser-check --disable-background-mode --no-sandbox" +
                    " --window-size=1240,860" + extra;
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                info.WorkingDirectory = Path.GetDirectoryName(exe);
                Log("OpenApp exe=" + exe + " args=" + info.Arguments);
                Process started = Process.Start(info);
                Log("OpenApp started pid=" + (started == null ? "null" : started.Id.ToString()));
                return true;
            }
            catch (Exception error)
            {
                Log("OpenApp failed: " + error);
                Open(url);
                return false;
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
        private readonly string profileDirectory;

        public MainForm(LocalServer server, string url, bool portFallback, string profileDirectory)
        {
            this.server = server;
            this.url = url;
            this.profileDirectory = profileDirectory;
            Text = "DeepSeek Replica";
            ClientSize = new Size(446, 250);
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
                    ? "默认端口被占用，已改用其他端口（数据目录跟着本文件夹走）。应用窗口已打开："
                    : "应用已在独立浏览器窗口中运行。关闭本窗口将停止服务。",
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
            linkLabel.LinkClicked += delegate { Browser.OpenApp(url, profileDirectory); };

            var dataLabel = new Label
            {
                Text = "本地数据：" + profileDirectory,
                AutoSize = false,
                AutoEllipsis = true,
                Size = new Size(404, 18),
                Location = new Point(22, 120),
                ForeColor = Color.FromArgb(130, 130, 130)
            };

            var open = new Button
            {
                Text = "打开应用窗口",
                Size = new Size(132, 32),
                Location = new Point(22, 152)
            };
            open.Click += delegate { Browser.OpenApp(url, profileDirectory); };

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

            // 所有东西都相对 exe 所在目录，整个文件夹可以搬走
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string profileDirectory = Path.Combine(baseDirectory, "data", "profile");

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 已有实例在跑：把应用窗口叫到当前地址
            for (int i = 0; i < PortTries; i++)
            {
                int candidate = port + i;
                if (Browser.IsOurServer(candidate))
                {
                    if (openBrowser) Browser.OpenApp("http://127.0.0.1:" + candidate + "/", profileDirectory);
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
            if (openBrowser) Browser.OpenApp(url, profileDirectory);
            Application.Run(new MainForm(server, url, actualPort != port, profileDirectory));
            server.Dispose();
        }
    }
}
