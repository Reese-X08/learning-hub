using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("学习中心")]
[assembly: AssemblyProduct("学习中心 · Learning Hub")]
[assembly: AssemblyDescription("学习中心 Windows 启动器")]

internal static class Launcher
{
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
    static string host = "127.0.0.1";
    static int port = 4173;
    static string nodeOverride;

    // 只读取旧配置的字面量，不运行批处理或命令解释器。
    static void ReadSettings(string name)
    {
        string path = Path.Combine(Root, name);
        if (!File.Exists(path)) return;
        foreach (string line in File.ReadLines(path))
        {
            Match match = Regex.Match(line, "^\\s*set\\s+\"?(PORT|HOST|NODE_BIN)=([^\"\\r\\n]+)\"?\\s*$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success) continue;
            string value = match.Groups[2].Value.Trim();
            switch (match.Groups[1].Value.ToUpperInvariant())
            {
                case "PORT":
                    if (!int.TryParse(value, out port) || port < 1 || port > 65535)
                        throw new Exception(name + " 中的 PORT 需要是 1 到 65535 的整数。");
                    break;
                case "HOST":
                    host = value;
                    break;
                case "NODE_BIN":
                    if (name == "local.bat") nodeOverride = value;
                    break;
            }
        }
    }

    static string FindNode()
    {
        if (!String.IsNullOrEmpty(nodeOverride) && Path.IsPathRooted(nodeOverride)
            && File.Exists(nodeOverride)) return nodeOverride;
        string bundled = Path.Combine(Root, "node", "node.exe");
        if (File.Exists(bundled)) return bundled;
        foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        {
            string dir = entry.Trim().Trim('"');
            if (String.IsNullOrEmpty(dir) || !Path.IsPathRooted(dir)) continue;
            string path = Path.Combine(dir, "node.exe");
            if (File.Exists(path)) return path;
        }
        throw new Exception("找不到 Node.js。请完整解压便携版，保留 node 文件夹，或安装 Node.js 18 及以上版本。");
    }

    static Process StartServer()
    {
        var start = new ProcessStartInfo(FindNode(), "server.js") {
            WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true
        };
        start.EnvironmentVariables["HOST"] = host;
        start.EnvironmentVariables["PORT"] = port.ToString();
        string db = Path.Combine(Root, "data", "db.json");
        string template = Path.Combine(Root, "data", "db.template.json");
        if (!File.Exists(template)) template = Path.Combine(Root, "templates", "db.template.json");
        if (!File.Exists(db) && File.Exists(template))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(db));
            File.Copy(template, db, false);
        }
        return Process.Start(start);
    }

    [DataContract]
    sealed class Session
    {
        [DataMember(IsRequired = true)] public bool authenticated { get; set; }
        [DataMember(IsRequired = true)] public bool requirePassword { get; set; }
        [DataMember(IsRequired = true)] public string version { get; set; }
    }

    // 仅检查目标地址，避免枚举系统进程或端口。服务启动后只轮询 HTTP。
    static bool PortFree(IPAddress address)
    {
        using (var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp))
        {
            socket.ExclusiveAddressUse = true;
            try { socket.Bind(new IPEndPoint(address, port)); return true; }
            catch (SocketException) { return false; }
        }
    }

    static bool IsHub(string url)
    {
        var req = (HttpWebRequest)WebRequest.Create(url + "api/session");
        req.Proxy = null;
        req.AllowAutoRedirect = false;
        req.KeepAlive = false;
        req.Timeout = req.ReadWriteTimeout = 1200;
        try
        {
            using (var res = (HttpWebResponse)req.GetResponse())
            {
                if (res.StatusCode == HttpStatusCode.OK && res.ContentType.StartsWith("application/json")
                    && res.ContentLength > 0 && res.ContentLength <= 2048)
                {
                    var serializer = new DataContractJsonSerializer(typeof(Session));
                    var session = (Session)serializer.ReadObject(res.GetResponseStream());
                    if (session != null && !String.IsNullOrWhiteSpace(session.version)) return true;
                }
            }
        }
        catch (SerializationException) { }
        catch (WebException error)
        {
            if (error.Response != null) error.Response.Close();
            var socket = error.InnerException as SocketException;
            if (error.Status == WebExceptionStatus.ConnectFailure && socket != null
                && socket.SocketErrorCode == SocketError.ConnectionRefused) return false;
        }
        throw new Exception("无法确认端口 " + port + " 上的服务是学习中心。请检查端口占用或稍后重试。其他程序未被关闭。");
    }

    static void OpenWindow(string url)
    {
        string[] dirs = { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) };
        foreach (string browser in new[] { @"Microsoft\Edge\Application\msedge.exe", @"Google\Chrome\Application\chrome.exe" })
        foreach (string dir in dirs)
        {
            if (String.IsNullOrEmpty(dir)) continue;
            string path = Path.Combine(dir, browser);
            if (!File.Exists(path)) continue;
            try
            {
                Process.Start(new ProcessStartInfo(path, "--app=" + url) { UseShellExecute = false });
                return;
            }
            catch (System.ComponentModel.Win32Exception) { }
        }
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    [STAThread]
    static int Main(string[] args)
    {
        bool headless = Array.IndexOf(args, "--no-browser") >= 0;
        try
        {
            if (!File.Exists(Path.Combine(Root, "server.js")) || !File.Exists(Path.Combine(Root, "public", "index.html")))
                throw new Exception("请保留完整程序目录，将学习中心.exe 放在 server.js 旁边。需要桌面图标时请创建快捷方式。");
            ReadSettings("启动.bat");
            ReadSettings("local.bat");
            IPAddress address;
            if (host == "localhost") host = "127.0.0.1";
            if (!IPAddress.TryParse(host, out address)) throw new Exception("HOST 应填写本机 IP 地址或 localhost。");
            if (address.Equals(IPAddress.Any)) address = IPAddress.Loopback;
            if (address.Equals(IPAddress.IPv6Any)) address = IPAddress.IPv6Loopback;
            string url = new UriBuilder("http", address.ToString(), port).Uri.AbsoluteUri;
            using (var gate = new Mutex(false, @"Local\LearningHub-Launch-" + port))
            {
                try { if (!gate.WaitOne(0)) return 0; }
                catch (AbandonedMutexException) { }
                try
                {
                    if (PortFree(address) || !IsHub(url))
                    {
                        using (Process server = StartServer())
                        {
                            Stopwatch clock = Stopwatch.StartNew();
                            while (PortFree(address) || !IsHub(url))
                            {
                                if (server.HasExited)
                                    throw new Exception("后台服务启动失败。请检查 Node.js、程序文件和 data 目录的读写权限。");
                                if (clock.Elapsed.TotalSeconds >= 15)
                                    throw new Exception("等待本地服务超时。请稍后重试，或在浏览器打开 " + url);
                                Thread.Sleep(125);
                            }
                        }
                    }
                    if (!headless) OpenWindow(url);
                }
                finally { gate.ReleaseMutex(); }
            }
            return 0;
        }
        catch (Exception error)
        {
            if (headless) { using (var log = new StreamWriter(Console.OpenStandardError())) log.WriteLine(error.Message); }
            else MessageBox.Show(error.Message, "学习中心 · 启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
