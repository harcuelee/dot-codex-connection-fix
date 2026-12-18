// Windows 10/11, .NET Framework 4.7.2+. Build with the adjacent build.cmd.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

// Only fixed, public messages may reach the UI or diagnostic output.
internal sealed class LauncherProblem : Exception
{
    internal readonly string Code;
    internal LauncherProblem(string code, string hint) : base(hint) { Code = code; }
}

internal static class ProxyLauncher
{
    internal const string Backend = "codex-cloud-backend.chatgpt.com";
    internal const string TestPrompt = "请只读查询这台 Windows 电脑上最近最多 3 条本地 Codex 会话。只回数量或错误类型，不返回标题、链接或正文。不要打开会话、发送消息、执行命令或操作桌面。";
    internal const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
    internal static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    const string Internet = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    internal static string AppAlias()
    {
        // Package-specific execution alias registered by Windows, not a PATH search.
        string exe = Path.Combine(Local, "Microsoft", "WindowsApps", Family, "chatgpt-desktop.exe");
        if (!File.Exists(exe) || (File.GetAttributes(exe) & FileAttributes.ReparsePoint) == 0)
            throw new LauncherProblem("alias", "找不到 chatgpt-desktop.exe。请检查 ChatGPT 的安装状态和 Windows 的“应用执行别名”。");
        return exe;
    }

    internal static string WindowsExceptions()
    {
        object policy = Registry.GetValue(@"HKEY_LOCAL_MACHINE\Software\Policies\Microsoft\Windows\CurrentVersion\Internet Settings",
                                          "ProxySettingsPerUser", null);
        string hive = (policy is int && (int)policy == 0) ? "HKEY_LOCAL_MACHINE" : "HKEY_CURRENT_USER";
        string key = hive + "\\" + Internet;
        if (!Object.Equals(Registry.GetValue(key, "ProxyEnable", 0), 1)) return "";
        return Registry.GetValue(key, "ProxyOverride", "") as string ?? "";
    }

    internal static string NoProxy(string exceptions)
    {
        var items = new List<string> { "localhost", "127.0.0.1", "::1", "[::1]" };
        foreach (string token in (exceptions ?? "").Split(new char[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string v = token.Trim().ToLowerInvariant();
            // Node has no equivalent for all single-label hostnames.
            if (v == "<local>") continue;
            if (v.StartsWith("https://")) v = v.Substring(8);
            // Convert a trailing IPv4 wildcard into an inclusive range for Node.
            if (Regex.IsMatch(v, @"^[0-9]{1,3}(\.[0-9]{1,3}){0,2}\.\*$"))
            {
                string[] octets = v.Substring(0, v.Length - 2).Split('.');
                if (octets.Any(s => int.Parse(s, CultureInfo.InvariantCulture) > 255)) continue;
                string prefix = String.Join(".", octets);
                string first = prefix, last = prefix;
                for (int i = octets.Length; i < 4; ++i) { first += ".0"; last += ".255"; }
                v = first + "-" + last;
            }
            else if (!Regex.IsMatch(v, @"^(?:(?:\*?\.)?[a-z0-9_-]+(?:\.[a-z0-9_-]+)*|\[[0-9a-f:]+\])(?::[0-9]{1,5})?$"))
            {
                // Unsupported Windows wildcard / scheme syntax must not become a blanket bypass.
                if (v == "*") throw new LauncherProblem("bypass", "系统代理例外包含 *，请检查后端域名的代理规则。");
                continue;
            }
            string host = v.EndsWith(":443") ? v.Substring(0, v.Length - 4) : v;
            if (host == Backend || (host.StartsWith("*.") && Backend.EndsWith(host.Substring(1), StringComparison.Ordinal)) ||
                (host.StartsWith(".") && (Backend == host.Substring(1) || Backend.EndsWith(host, StringComparison.Ordinal))))
                throw new LauncherProblem("bypass", "系统代理例外包含 " + Backend + "，请检查绕过规则。");
            if (!items.Contains(v)) items.Add(v);
        }
        return String.Join(",", items);
    }

    internal static ProcessStartInfo BuildStart(string executable, Uri proxy, string bypass)
    {
        if (proxy == null || !proxy.IsAbsoluteUri ||
            (proxy.Scheme != "http" && proxy.Scheme != "https") || proxy.Port <= 0 ||
            proxy.UserInfo.Length != 0 || proxy.PathAndQuery != "/" || proxy.Fragment.Length != 0 ||
            (proxy.Host != "127.0.0.1" && proxy.Host != "localhost" && proxy.Host != "[::1]") ||
            proxy.OriginalString.IndexOf('%') >= 0)
            throw new LauncherProblem("proxy", "只支持本机 HTTP 或 HTTPS 代理。请检查代理地址和端口，代理地址不能包含账号密码。");
        var info = new ProcessStartInfo(executable);
        info.UseShellExecute = false;
        info.WorkingDirectory = Path.GetDirectoryName(executable);
        // This dictionary belongs only to the new process. Do not change the parent or registry.
        var env = info.EnvironmentVariables;
        env.Remove("NODE_USE_ENV_PROXY");
        env.Remove("HTTPS_PROXY");
        env.Remove("NO_PROXY");
        env["NODE_USE_ENV_PROXY"] = "1";
        env["HTTPS_PROXY"] = proxy.GetLeftPart(UriPartial.Authority);
        env["NO_PROXY"] = NoProxy(bypass);
        return info;
    }

    internal static ProcessStartInfo Prepare()
    {
        string exe = AppAlias();
        // Ask Windows about this HTTPS destination, including per-protocol settings and PAC.
        Uri url = new Uri("https://" + Backend + "/");
        IWebProxy sys = WebRequest.GetSystemWebProxy();
        Uri proxy = sys.GetProxy(url);
        if (proxy == null || proxy == url || proxy.Host == url.Host)
            throw new LauncherProblem("direct", "Windows 为 " + Backend + " 返回了直连。请检查系统代理开关、例外或自动配置，再重新打开启动器。");
        return BuildStart(exe, proxy, WindowsExceptions());
    }

    internal static void CheckListener(ProcessStartInfo info)
    {
        var uri = new Uri(info.EnvironmentVariables["HTTPS_PROXY"]);
        var addresses = uri.Host == "localhost" ? new[] { IPAddress.Loopback, IPAddress.IPv6Loopback } :
            new[] { uri.Host == "[::1]" ? IPAddress.IPv6Loopback : IPAddress.Loopback };
        foreach (IPAddress address in addresses)
        {
            try
            {
                using (var c = new TcpClient(address.AddressFamily))
                    if (c.ConnectAsync(address, uri.Port).Wait(3500) && c.Connected) return;
            }
            catch (AggregateException) { }
            catch (SocketException) { }
        }
        throw new LauncherProblem("listener", "无法连接本机代理端口。请确认代理软件已运行，再重试。");
    }

    // Check the current Windows session only. Never close any existing process.
    internal static Dictionary<int,DateTime> Instances()
    {
        var result = new Dictionary<int,DateTime>();
        int session;
        using (Process self = Process.GetCurrentProcess()) session = self.SessionId;
        foreach (var p in Process.GetProcessesByName("ChatGPT"))
        using (p)
        {
            try
            {
                if (p.SessionId != session) continue;
                string file = p.MainModule.FileName;
                if (file.IndexOf(@"\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) < 0 ||
                    !file.EndsWith(@"__2p2nqsd0c76g0\app\ChatGPT.exe", StringComparison.OrdinalIgnoreCase)) continue;
                result[p.Id] = p.StartTime.ToUniversalTime();
            }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { /* Chromium sandboxes some helpers. */ }
        }
        return result;
    }

    [STAThread]
    internal static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--check")
        {
            try
            {
                var st = Prepare();
                Console.WriteLine("Alias=ok Proxy=loopback");
                CheckListener(st);
                Console.WriteLine("ProxyTCP=ok");
                var current = Instances();
                Console.WriteLine("Running=" + (current.Count > 0));
                Console.WriteLine(new LogMonitor().Read(current, DateTime.MinValue).Summary);
                return 0;
            }
            catch (LauncherProblem e) { Console.Error.WriteLine("Check=" + e.Code); return 1; }
            catch (Exception) { Console.Error.WriteLine("Check=unavailable"); return 1; }
        }
        if (args.Length != 0) return 2;
        using (var guard = new Mutex(false, @"Local\DotProxy-OpenAI.Codex-v1"))
        {
            try { if (!guard.WaitOne(0)) return 0; } catch (AbandonedMutexException) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new LauncherWindow());
        }
        return 0;
    }
}

// Inspect just the desktop connection-state events. Never read conversation databases,
// send a message, copy a raw log line, or infer Dot authorization from a socket.
internal sealed class LogState
{
    internal string Local = "unknown", Durable = "unknown";
    private DateTime lastLocal, lastDurable;
    internal bool Ready { get { return Local == "connected" && Durable == "connected"; } }
    internal string Summary { get { return "local=" + Local + " durable=" + Durable; } }
    static readonly Regex State = new Regex(
        @"(?:remote_connections\.manager_state_set|app_server_connection\.state_changed) hostId=(local|durable) .*?\bnext(?:State)?=(connected|connecting|disconnected|error)\b");


    internal void Parse(string line, DateTime since)
    {
        if (line.Length < 25 || !line.Contains("hostId=")) return;
        Match m = State.Match(line);
        if (!m.Success) return;
        DateTime timestamp;
        if (!DateTime.TryParseExact(line.Substring(0,24), "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out timestamp)
            || timestamp < since) return;
        if (m.Groups[1].Value == "local" && timestamp >= lastLocal)
        {
            Local = m.Groups[2].Value;
            lastLocal = timestamp;
        }
        if (m.Groups[1].Value == "durable" && timestamp >= lastDurable)
        {
            Durable = m.Groups[2].Value;
            lastDurable = timestamp;
        }
    }

    internal void Merge(LogState other)
    {
        if (other.lastLocal > lastLocal) { Local = other.Local; lastLocal = other.lastLocal; }
        if (other.lastDurable > lastDurable) { Durable = other.Durable; lastDurable = other.lastDurable; }
    }
}

// Keep offsets and state only. No raw log lines are retained between polls.
internal sealed class LogMonitor
{
    const int MaxRead = 256 * 1024;
    static readonly Regex Pid = new Regex(@"-(\d+)-t\d+-i\d+-\d+\.log$");
    sealed class Cursor
    {
        internal DateTime Started;
        internal long Offset;
        internal readonly LogState State = new LogState();
    }
    readonly Dictionary<string, Cursor> files = new Dictionary<string, Cursor>();

    internal LogState ReadFile(string path, DateTime started)
    {
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            Cursor cursor;
            long end = file.Length;
            if (!files.TryGetValue(path, out cursor) || cursor.Started != started || cursor.Offset > end)
                files[path] = cursor = new Cursor { Started = started };
            if (cursor.Offset == end) return cursor.State;
            long start = Math.Max(cursor.Offset, end - MaxRead);
            file.Position = start;
            var bytes = new byte[(int)(end - start)];
            int n = 0, read;
            while (n < bytes.Length && (read = file.Read(bytes, n, bytes.Length - n)) > 0) n += read;
            // Skip a truncated prefix and retry any unfinished final line on the next poll.
            int from = start == cursor.Offset ? 0 : Array.IndexOf(bytes, (byte)'\n', 0, n) + 1;
            int to = n == 0 ? -1 : Array.LastIndexOf(bytes, (byte)'\n', n - 1, n);
            if (to >= from)
            {
                using (var lines = new StringReader(Encoding.UTF8.GetString(bytes, from, to - from + 1)))
                {
                    string line;
                    while ((line = lines.ReadLine()) != null) cursor.State.Parse(line, started);
                }
            }
            if (to >= 0) cursor.Offset = start + to + 1;
            return cursor.State;
        }
    }

    internal LogState Read(Dictionary<int,DateTime> running, DateTime since)
    {
        var result = new LogState();
        if (running.Count == 0) return result;
        var dirs = new HashSet<string>();
        foreach (DateTime t in running.Values.Concat(new []{ DateTime.UtcNow }))
            foreach (DateTime d in new []{ t, t.ToLocalTime() })
                dirs.Add(Path.Combine(ProxyLauncher.Local, "Codex", "Logs", d.ToString("yyyy", CultureInfo.InvariantCulture),
                    d.ToString("MM", CultureInfo.InvariantCulture), d.ToString("dd", CultureInfo.InvariantCulture)));
        foreach (string dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            try
            {
                foreach (string path in Directory.EnumerateFiles(dir, "codex-desktop-*.log"))
                {
                    Match m = Pid.Match(Path.GetFileName(path));
                    int pid;
                    DateTime created;
                    if (!m.Success || !int.TryParse(m.Groups[1].Value, out pid) ||
                        !running.TryGetValue(pid, out created) || created < since) continue;
                    try
                    {
                        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                            result.Merge(ReadFile(path, created));
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return result;
    }
}

internal sealed class LauncherWindow : Form
{
    readonly Label heading = new Label(), detail = new Label(), status = new Label();
    readonly Button action = new Button(), copyTest = new Button();
    bool cancelled;
    internal LauncherWindow()
    {
        Text = "Dot  ·  ChatGPT 代理启动器";
        Font = new Font("Microsoft YaHei UI", 10F);
        AutoScaleMode = AutoScaleMode.Font;
        AutoScaleDimensions = new SizeF(8F, 20F);
        ClientSize = new Size(516, 256);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        BackColor = Color.White;
        ShowIcon = false;
        heading.SetBounds(23, 20, 472, 34);
        heading.Font = new Font(Font.FontFamily, 14F, FontStyle.Bold);
        heading.ForeColor = Color.FromArgb(23,48,61);
        detail.SetBounds(24, 64, 468, 95);
        status.SetBounds(24, 164, 468, 35);
        status.ForeColor = Color.FromArgb(9,100,99);
        action.SetBounds(385, 204, 105, 34);
        action.Text = "取消";
        action.DialogResult = DialogResult.Cancel;
        action.Click += delegate { Close(); };
        CancelButton = action;
        copyTest.SetBounds(24, 204, 206, 34);
        copyTest.Text = "复制只读验证指令";
        copyTest.Visible = false;
        copyTest.Click += delegate {
            try
            {
                Clipboard.SetText(ProxyLauncher.TestPrompt);
                copyTest.Text = "已复制，请粘贴给 Dot";
            }
            catch (System.Runtime.InteropServices.ExternalException) { copyTest.Text = "剪贴板正忙，请再试"; }
        };
        Controls.AddRange(new Control[]{heading,detail,status,copyTest,action});
        FormClosed += delegate { cancelled = true; };
        Shown += async delegate { await Run(); };
    }

    static string Display(string value)
    {
        switch (value)
        {
            case "connected": return "已连接";
            case "connecting": return "连接中";
            case "error": return "失败";
            case "disconnected": return "已断开";
            default: return "待确认";
        }
    }

    void Finish(string title, string body)
    {
        heading.Text = title;
        detail.Text = body;
        action.Text = "关闭";
    }

    async Task Run()
    {
        bool launched = false;
        try
        {
            heading.Text = "检查 ChatGPT 与系统代理";
            detail.Text = "正在定位官方应用…";
            ProxyLauncher.AppAlias();
            if (ProxyLauncher.Instances().Count > 0)
            {
                heading.Text = "等待你完全退出 ChatGPT";
                detail.Text = "请先保存工作，等重要任务结束后，从系统托盘选择退出 ChatGPT。\r\n仅关窗口可能仍会留在后台。退出后会自动用当前代理启动一次。\r\n取消不会关闭 ChatGPT。";
                DateTime until = DateTime.UtcNow.AddMinutes(5);
                do
                {
                    int remaining = (int)Math.Ceiling((until - DateTime.UtcNow).TotalSeconds);
                    if (remaining <= 0) { status.Text = ""; Finish("等待已结束", "未关闭或重启任何应用。准备好后可以再次打开启动器。"); return; }
                    status.Text = "还有 " + remaining + " 秒停止等待";
                    await Task.Delay(1000);
                    if (cancelled) return;
                } while (ProxyLauncher.Instances().Count > 0);
                await Task.Delay(1200);
                if (cancelled) return;
            }
            heading.Text = "检查 Windows 代理";
            detail.Text = "正在为 " + ProxyLauncher.Backend + " 解析代理并检查端口。";
            status.Text = "";
            ProcessStartInfo info = await Task.Run(delegate {
                var start = ProxyLauncher.Prepare();
                ProxyLauncher.CheckListener(start);
                return start;
            });
            if (cancelled) return;
            if (ProxyLauncher.Instances().Count != 0)
                throw new LauncherProblem("running", "发现另一实例已启动。请完全退出 ChatGPT 后再试。");
            DateTime begin = DateTime.UtcNow;
            using (Process p = Process.Start(info))
            {
                if (p == null) throw new LauncherProblem("launch", "Windows 没有返回已启动的应用进程。");
            }
            launched = true;
            action.Text = "停止检查";
            heading.Text = "正在检查新启动的 ChatGPT";
            detail.Text = "已为新进程设置本机代理。正在检查连接日志，最多约 90 秒。\r\n也可直接复制只读指令，到 Dot 验证。关闭此窗口不会退出 ChatGPT。";
            copyTest.Visible = true;
            var monitor = new LogMonitor();
            while ((DateTime.UtcNow - begin).TotalSeconds < 90)
            {
                await Task.Delay(2000);
                if (cancelled) return;
                var log = await Task.Run(delegate { return monitor.Read(ProxyLauncher.Instances(), begin); });
                if (cancelled) return;
                status.Text = "本地连接   " + Display(log.Local) + "       ·       云端连接   " + Display(log.Durable);
                if (log.Ready)
                {
                    Finish("日志显示本地与云端均已连接", "点击“复制只读验证指令”，到 Dot 粘贴并发送。能返回会话数量，才表示列表查询有了响应。");
                    return;
                }
            }
            Finish("暂时无法从日志确认连接", "可以先用只读指令验证。若仍超时，请检查登录状态、代理和 Dot 的电脑授权。日志格式变化也会导致状态待确认。");
        }
        catch (Exception ex)
        {
            var problem = ex as LauncherProblem;
            string hint = problem != null ? problem.Message : launched ?
                "可以直接在 Dot 中做只读查询。" : "请检查 ChatGPT 安装状态和系统代理，然后重试。";
            if (!cancelled) Finish(launched ? "启动后的检查未完成" : "没有启动 ChatGPT", hint);
        }
    }
}
