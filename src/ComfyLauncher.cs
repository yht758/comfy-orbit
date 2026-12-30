using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

internal static class Program
{
    [DllImport("user32.dll")]
    static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
    [DllImport("user32.dll")]
    static extern bool SetProcessDPIAware();

    static void EnableHighDpi()
    {
        try
        {
            if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return;
        }
        catch { }
        try { SetProcessDPIAware(); } catch { }
    }

    // Main 中绝不直接引用任何 Microsoft.Web.WebView2.* 类型，确保 AssemblyResolve 先注册
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--self-test")
        {
            try
            {
                LauncherLogic.CheckSelf();
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
        }

        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e)
        {
            try
            {
                var shortName = new AssemblyName(e.Name).Name;
                var candidate = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "webview2", shortName + ".dll");
                if (File.Exists(candidate))
                    return Assembly.LoadFrom(candidate);
            }
            catch { }
            return null;
        };

        return RunGui(args);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int RunGui(string[] args)
    {
        EnableHighDpi();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Length >= 2 && args[0] == "--preview")
        {
            string outPath = args[1];
            string theme = args.Length >= 3 ? args[2] : "dark";
            using (var form = new LauncherForm(true, outPath, theme))
            {
                Application.Run(form);
            }
            return File.Exists(outPath) ? 0 : 1;
        }

        Application.Run(new LauncherForm(false, null, null));
        return 0;
    }
}

internal sealed class LauncherConfig
{
    public string projectId = "";
    public string zone = "asia-northeast1-c";
    public string instanceName = "";
    public string machineType = "g2-standard-4";
    public string sshUser = "";
    public string sshKeyPath = "";
    public string knownHostsPath = "";
    public int localPort = 18188;
    public int remotePort = 8188;
    public string gpuLabel = "Cloud GPU";
    public string regionLabel = "GPU";
    public double hourlyCostUsd = 0.52;
    public string billingAccountId = "";
    public string provisioningModel = "SPOT";

    internal string UiUrl { get { return "http://127.0.0.1:" + localPort + "/"; } }
    internal string ConsoleUrl
    {
        get
        {
            return String.IsNullOrWhiteSpace(projectId)
                ? "https://console.cloud.google.com/compute/instances"
                : "https://console.cloud.google.com/compute/instances?project=" + Uri.EscapeDataString(projectId.Trim());
        }
    }
    internal string BillingCreditsUrl
    {
        get
        {
            return String.IsNullOrWhiteSpace(billingAccountId)
                ? "https://console.cloud.google.com/billing"
                : "https://console.cloud.google.com/billing/" + Uri.EscapeDataString(billingAccountId.Trim()) + "/credits";
        }
    }

    internal bool IsConfigured()
    {
        return !IsPlaceholder(projectId, "your-gcp-project-id")
            && !IsPlaceholder(zone, "")
            && !IsPlaceholder(instanceName, "")
            && !IsPlaceholder(sshUser, "your-ssh-user");
    }

    static bool IsPlaceholder(string val, string placeholder)
    {
        if (String.IsNullOrWhiteSpace(val)) return true;
        return !String.IsNullOrEmpty(placeholder) && String.Equals(val.Trim(), placeholder, StringComparison.OrdinalIgnoreCase);
    }

    internal void Normalize()
    {
        projectId = (projectId ?? "").Trim();
        zone = String.IsNullOrWhiteSpace(zone) ? "asia-northeast1-c" : zone.Trim();
        instanceName = (instanceName ?? "").Trim();
        machineType = String.IsNullOrWhiteSpace(machineType) ? "g2-standard-4" : machineType.Trim();
        sshUser = (sshUser ?? "").Trim();
        sshKeyPath = (sshKeyPath ?? "").Trim();
        knownHostsPath = (knownHostsPath ?? "").Trim();
        if (localPort < 1 || localPort > 65535) localPort = 18188;
        if (remotePort < 1 || remotePort > 65535) remotePort = 8188;
        gpuLabel = String.IsNullOrWhiteSpace(gpuLabel) ? "Cloud GPU" : gpuLabel.Trim();
        regionLabel = String.IsNullOrWhiteSpace(regionLabel) ? "GPU" : regionLabel.Trim();
        if (hourlyCostUsd < 0 || double.IsNaN(hourlyCostUsd) || double.IsInfinity(hourlyCostUsd)) hourlyCostUsd = 0.52;
        billingAccountId = (billingAccountId ?? "").Trim();
        provisioningModel = LauncherLogic.NormalizeModel(provisioningModel);
    }
}

internal sealed class VmInfo
{
    public string State;
    public string IP;
    public DateTime? LastStartUtc;
    public int MaxRunSeconds;
    public string MachineType = "g2-standard-4";
    public string ProvisioningModel = "SPOT";
}

internal sealed class SystemStatsInfo
{
    public bool Connected;
    public string GpuName;
    public double VramTotalGb;
    public double VramUsedGb;
    public double RamTotalGb;
    public double RamUsedGb;
}

internal sealed class UserPrefs
{
    public string theme = "dark";
    public bool splashEnabled = true;
    public string closeBehavior = "ask";
}

internal sealed class StockoutException : Exception
{
    public StockoutException(string message) : base(message) { }
}

internal static class LauncherLogic
{
    internal const string InstallerUrl = "https://dl.google.com/dl/cloudsdk/channels/rapid/GoogleCloudSDKInstaller.exe";

    static LauncherLogic()
    {
        try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }
    }

    internal static readonly string[] AllowedG2Types = { "g2-standard-4", "g2-standard-8", "g2-standard-12", "g2-standard-16" };
    internal static readonly string AppDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ComfyOrbit");
    internal static readonly string PortableConfigPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
    internal static readonly string UserConfigPath = Path.Combine(AppDataDir, "config.json");
    internal static readonly string GcloudSettingsPath = Path.Combine(AppDataDir, "gcloud-path.txt");
    internal static readonly string PrefsPath = Path.Combine(AppDataDir, "preferences.json");

    static readonly string[] ValidStates = { "RUNNING", "TERMINATED", "PROVISIONING", "STAGING", "STOPPING", "SUSPENDING", "SUSPENDED", "REPAIRING" };

    internal static string ActiveConfigPath
    {
        get { return File.Exists(PortableConfigPath) ? PortableConfigPath : UserConfigPath; }
    }

    internal static LauncherConfig LoadConfig()
    {
        foreach (var path in new[] { PortableConfigPath, UserConfigPath })
        {
            try
            {
                if (File.Exists(path))
                {
                    var raw = File.ReadAllText(path, Encoding.UTF8);
                    var cfg = new JavaScriptSerializer().Deserialize<LauncherConfig>(raw);
                    if (cfg != null)
                    {
                        cfg.Normalize();
                        return cfg;
                    }
                }
            }
            catch { }
        }
        return new LauncherConfig();
    }

    internal static void SaveConfig(LauncherConfig cfg)
    {
        cfg.Normalize();
        var path = ActiveConfigPath;
        var dir = Path.GetDirectoryName(path);
        if (!String.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, new JavaScriptSerializer().Serialize(cfg), new UTF8Encoding(false));
    }

    internal static bool ValidCloud(string p)
    {
        return !String.IsNullOrEmpty(p) && File.Exists(p) && String.Equals(Path.GetFileName(p), "gcloud.cmd", StringComparison.OrdinalIgnoreCase);
    }

    internal static string FindCloud()
    {
        try
        {
            if (File.Exists(GcloudSettingsPath))
            {
                var saved = File.ReadAllText(GcloudSettingsPath, Encoding.UTF8).Trim().Trim('\uFEFF');
                if (ValidCloud(saved)) return saved;
            }
        }
        catch { }

        try
        {
            var sibling = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"GoogleCloudSDK\google-cloud-sdk\bin\gcloud.cmd");
            if (ValidCloud(sibling)) return sibling;
        }
        catch { }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var candidates = new[]
        {
            Path.Combine(local, @"Google\Cloud SDK\google-cloud-sdk\bin\gcloud.cmd"),
            Path.Combine(pf, @"Google\Cloud SDK\google-cloud-sdk\bin\gcloud.cmd"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"google-cloud-sdk\bin\gcloud.cmd")
        };
        foreach (var p in candidates)
        {
            try { if (ValidCloud(p)) return p; } catch { }
        }

        foreach (var raw in new[] { Environment.GetEnvironmentVariable("PATH"), Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) })
        {
            foreach (var dir in (raw ?? "").Split(';'))
            {
                try
                {
                    var trimmed = dir.Trim().Trim('"');
                    if (String.IsNullOrEmpty(trimmed)) continue;
                    var p = Path.Combine(trimmed, "gcloud.cmd");
                    if (ValidCloud(p)) return p;
                }
                catch { }
            }
        }
        return null;
    }

    internal static UserPrefs LoadPrefs()
    {
        try
        {
            if (File.Exists(PrefsPath))
            {
                var raw = File.ReadAllText(PrefsPath, Encoding.UTF8);
                var p = new JavaScriptSerializer().Deserialize<UserPrefs>(raw);
                if (p != null)
                {
                    if (p.theme != "light" && p.theme != "dark") p.theme = "dark";
                    if (p.closeBehavior != "closeOnly" && p.closeBehavior != "ask") p.closeBehavior = "ask";
                    return p;
                }
            }
        }
        catch { }
        return new UserPrefs();
    }

    internal static void SavePrefs(UserPrefs prefs)
    {
        try
        {
            Directory.CreateDirectory(AppDataDir);
            File.WriteAllText(PrefsPath, new JavaScriptSerializer().Serialize(prefs), new UTF8Encoding(false));
        }
        catch { }
    }

    internal static string VisibleCommand(string path, string args) { return "/d /s /k \"\"" + path + "\" " + args + "\""; }
    internal static string HiddenCommand(string path, string args) { return "/d /s /c \"\"" + path + "\" " + args + "\""; }
    internal static string CommonArgs(LauncherConfig cfg, string zoneOverride = null)
    {
        string z = String.IsNullOrWhiteSpace(zoneOverride) ? cfg.zone : zoneOverride.Trim();
        return " --project=" + cfg.projectId + " --zone=" + z + " --quiet";
    }
    internal static string Quote(string s) { return "\"" + s + "\""; }

    internal static string ExtractRegion(string zone)
    {
        var z = (zone ?? "").Trim();
        int idx = z.LastIndexOf('-');
        return idx > 0 ? z.Substring(0, idx) : z;
    }

    internal static string ExtractShortName(string resourceUrl)
    {
        var s = (resourceUrl ?? "").Trim();
        if (s.Length == 0) return "";
        int idx = s.LastIndexOf('/');
        return idx >= 0 && idx + 1 < s.Length ? s.Substring(idx + 1) : s;
    }

    internal static string NormalizeModel(string model)
    {
        var m = (model ?? "SPOT").Trim().ToUpperInvariant();
        return m == "STANDARD" ? "STANDARD" : "SPOT";
    }

    internal static double EstimateHourlyUsd(string machineType, string model, double fallback)
    {
        bool isSpot = NormalizeModel(model) == "SPOT";
        switch ((machineType ?? "").Trim())
        {
            case "g2-standard-4": return isSpot ? 0.52 : 0.85;
            case "g2-standard-8": return isSpot ? 0.64 : 1.08;
            case "g2-standard-12": return isSpot ? 0.77 : 1.30;
            case "g2-standard-16": return isSpot ? 0.89 : 1.53;
            default: return fallback > 0 ? fallback : (isSpot ? 0.52 : 0.85);
        }
    }

    internal static bool IsStockoutError(string message)
    {
        var s = message ?? "";
        return s.IndexOf("stockout", StringComparison.OrdinalIgnoreCase) >= 0
            || s.IndexOf("ZONE_RESOURCE_POOL_EXHAUSTED", StringComparison.OrdinalIgnoreCase) >= 0
            || s.IndexOf("does not have enough resources", StringComparison.OrdinalIgnoreCase) >= 0
            || s.IndexOf("currently unavailable in the", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    internal static string BuildSetMachineTypeArgs(LauncherConfig cfg, string machineType)
    {
        var mt = (machineType ?? "").Trim();
        if (!AllowedG2Types.Contains(mt))
            throw new ArgumentException("为防误选昂贵多卡机型，原地切换仅允许单卡 L4 规格：g2-standard-4 / 8 / 12 / 16");
        return "compute instances set-machine-type " + cfg.instanceName + CommonArgs(cfg) + " --machine-type=" + mt;
    }

    internal static string BuildSetSchedulingArgs(LauncherConfig cfg, string model, int maxRunSeconds)
    {
        if (maxRunSeconds < 0 || maxRunSeconds > 86400)
            throw new ArgumentOutOfRangeException("maxRunSeconds", "自动关机时长须为 0（不限时）或 1–24 小时。");
        string pm = NormalizeModel(model);
        var sb = new StringBuilder();
        sb.Append("compute instances set-scheduling ").Append(cfg.instanceName).Append(CommonArgs(cfg));
        sb.Append(" --provisioning-model=").Append(pm);
        sb.Append(pm == "SPOT" ? " --preemptible" : " --no-preemptible");
        sb.Append(" --maintenance-policy=TERMINATE --no-restart-on-failure");
        if (pm == "SPOT")
        {
            sb.Append(" --instance-termination-action=STOP");
            if (maxRunSeconds > 0) sb.Append(" --max-run-duration=").Append(maxRunSeconds).Append('s');
            else sb.Append(" --clear-max-run-duration");
        }
        else
        {
            if (maxRunSeconds > 0) sb.Append(" --instance-termination-action=STOP --max-run-duration=").Append(maxRunSeconds).Append('s');
            else sb.Append(" --clear-instance-termination-action --clear-max-run-duration");
        }
        return sb.ToString();
    }

    internal static string BuildSetSchedulingJson(string model, int maxRunSeconds)
    {
        if (maxRunSeconds < 0 || maxRunSeconds > 86400)
            throw new ArgumentOutOfRangeException("maxRunSeconds", "自动关机时长须为 0（不限时）或 1–24 小时。");
        string pm = NormalizeModel(model);
        var body = new Dictionary<string, object>();
        body["provisioningModel"] = pm;
        body["preemptible"] = (pm == "SPOT");
        body["onHostMaintenance"] = "TERMINATE";
        body["automaticRestart"] = false;
        if (pm == "SPOT")
        {
            body["instanceTerminationAction"] = "STOP";
            body["maxRunDuration"] = maxRunSeconds > 0
                ? (object)new Dictionary<string, object> { { "seconds", maxRunSeconds.ToString() } }
                : null;
        }
        else
        {
            // Explicitly pass null to clear Spot's leftover preemptionNoticeDuration
            body["preemptionNoticeDuration"] = null;
            if (maxRunSeconds > 0)
            {
                body["instanceTerminationAction"] = "STOP";
                body["maxRunDuration"] = new Dictionary<string, object> { { "seconds", maxRunSeconds.ToString() } };
            }
            else
            {
                body["instanceTerminationAction"] = null;
                body["maxRunDuration"] = null;
            }
        }
        return new JavaScriptSerializer().Serialize(body);
    }

    internal static string BuildCreateFromMachineImageArgs(LauncherConfig cfg, string targetZone, string imgName, string machineType, string model, int maxRunSeconds)
    {
        var mt = (machineType ?? cfg.machineType).Trim();
        string pm = NormalizeModel(model);
        var sb = new StringBuilder();
        sb.Append("compute instances create ").Append(cfg.instanceName);
        sb.Append(" --project=").Append(cfg.projectId);
        sb.Append(" --zone=").Append(targetZone);
        sb.Append(" --source-machine-image=").Append(imgName);
        if (mt.Length > 0) sb.Append(" --machine-type=").Append(mt);
        sb.Append(" --maintenance-policy=TERMINATE --no-restart-on-failure");
        sb.Append(" --provisioning-model=").Append(pm);
        if (pm == "SPOT")
        {
            sb.Append(" --instance-termination-action=STOP");
            if (maxRunSeconds > 0) sb.Append(" --max-run-duration=").Append(maxRunSeconds).Append('s');
        }
        else if (maxRunSeconds > 0)
        {
            sb.Append(" --instance-termination-action=STOP --max-run-duration=").Append(maxRunSeconds).Append('s');
        }
        sb.Append(" --quiet");
        return sb.ToString();
    }

    internal static List<string> ParseZonesList(string raw, string excludeZone)
    {
        var list = (raw ?? "")
            .Split(new[] { ';', ',', '\r', '\n', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(z => ExtractShortName(z))
            .Where(z => z.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(z => z)
            .ToList();
        if (!String.IsNullOrWhiteSpace(excludeZone))
            list = list.Where(z => !String.Equals(z, excludeZone.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        return list;
    }

    internal static string SshArgs(LauncherConfig cfg, string ip)
    {
        return "-N -T -o BatchMode=yes -o ExitOnForwardFailure=yes -o ConnectTimeout=10 -o ServerAliveInterval=15 -o ServerAliveCountMax=3 -o StrictHostKeyChecking=yes -o HostKeyAlias="
            + cfg.instanceName
            + " -o " + Quote("UserKnownHostsFile=" + cfg.knownHostsPath.Replace('\\', '/'))
            + " -o IdentitiesOnly=yes -i " + Quote(cfg.sshKeyPath.Replace('\\', '/'))
            + " -L 127.0.0.1:" + cfg.localPort + ":127.0.0.1:" + cfg.remotePort
            + " " + cfg.sshUser + "@" + ip;
    }

    internal static string TrimLog(string s)
    {
        s = (s ?? "").Trim();
        return s.Length > 800 ? s.Substring(s.Length - 800) : s;
    }

    internal static VmInfo ParseVm(string raw)
    {
        var text = (raw ?? "").Trim();
        if (text.Length == 0) throw new InvalidOperationException("无法读取虚拟机状态。");

        bool hasPipe = text.Contains("|");
        string[] parts = hasPipe
            ? text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0].Split('|')
            : text.Split(new[] { '\t', ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0) throw new InvalidOperationException("无法读取虚拟机状态。");
        string state = parts[0].Trim();
        if (!ValidStates.Contains(state)) throw new InvalidOperationException("未知虚拟机状态：" + state);

        var info = new VmInfo { State = state, MaxRunSeconds = hasPipe ? 0 : 3600 };

        if (parts.Length > 1)
        {
            IPAddress ip;
            var ipRaw = parts[1].Trim();
            if (ipRaw.Length > 0 && IPAddress.TryParse(ipRaw, out ip) && ip.AddressFamily == AddressFamily.InterNetwork)
                info.IP = ip.ToString();
        }
        if (parts.Length > 2)
        {
            var tsRaw = parts[2].Trim();
            DateTimeOffset dto;
            if (tsRaw.Length > 0 && DateTimeOffset.TryParse(tsRaw, out dto))
                info.LastStartUtc = dto.UtcDateTime;
        }
        if (parts.Length > 3)
        {
            var durRaw = parts[3].Trim();
            int sec;
            if (durRaw.Length > 0 && int.TryParse(durRaw, out sec) && sec > 0)
                info.MaxRunSeconds = sec;
        }
        if (parts.Length > 4)
        {
            var mt = ExtractShortName(parts[4]);
            if (mt.Length > 0) info.MachineType = mt;
        }
        string pm = parts.Length > 5 ? parts[5].Trim() : "";
        if (pm.Length > 0)
        {
            info.ProvisioningModel = NormalizeModel(pm);
        }
        else if (parts.Length > 6)
        {
            string preemptRaw = parts[6].Trim();
            if (preemptRaw.Length > 0)
                info.ProvisioningModel = String.Equals(preemptRaw, "true", StringComparison.OrdinalIgnoreCase) ? "SPOT" : "STANDARD";
        }
        return info;
    }

    internal static long ToUnixMs(DateTime utc)
    {
        var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return (long)(utc.ToUniversalTime() - epoch).TotalMilliseconds;
    }

    internal static string CleanGpuName(string raw)
    {
        var name = (raw ?? "").Trim();
        if (name.Length == 0) return "Cloud GPU";
        int colonIdx = name.IndexOf(':');
        if (colonIdx > 0 && name.StartsWith("cuda", StringComparison.OrdinalIgnoreCase))
        {
            int spIdx = name.IndexOf(' ', colonIdx);
            if (spIdx > 0 && spIdx + 1 < name.Length)
                name = name.Substring(spIdx + 1).Trim();
        }
        int sepIdx = name.IndexOf(" : ");
        if (sepIdx > 0) name = name.Substring(0, sepIdx).Trim();
        return name.Length == 0 ? "Cloud GPU" : name;
    }

    internal static SystemStatsInfo ParseSystemStats(string json)
    {
        var info = new SystemStatsInfo { Connected = false };
        if (String.IsNullOrWhiteSpace(json)) return info;
        try
        {
            var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            if (root == null || !root.ContainsKey("devices")) return info;

            var devices = root["devices"] as ArrayList;
            if (devices == null || devices.Count == 0) return info;

            var dev0 = devices[0] as Dictionary<string, object>;
            if (dev0 == null) return info;

            info.Connected = true;
            info.GpuName = dev0.ContainsKey("name") ? CleanGpuName(Convert.ToString(dev0["name"])) : "Cloud GPU";

            const double GiB = 1024.0 * 1024.0 * 1024.0;
            double vTotal = GetDouble(dev0, "vram_total");
            double vFree = GetDouble(dev0, "vram_free");
            if (vTotal > 0)
            {
                info.VramTotalGb = vTotal / GiB;
                info.VramUsedGb = Math.Max(0, (vTotal - vFree) / GiB);
            }

            if (root.ContainsKey("system"))
            {
                var sys = root["system"] as Dictionary<string, object>;
                if (sys != null)
                {
                    double rTotal = GetDouble(sys, "ram_total");
                    double rFree = GetDouble(sys, "ram_free");
                    if (rTotal > 0)
                    {
                        info.RamTotalGb = rTotal / GiB;
                        info.RamUsedGb = Math.Max(0, (rTotal - rFree) / GiB);
                    }
                }
            }
            return info;
        }
        catch
        {
            return new SystemStatsInfo { Connected = false };
        }
    }

    static double GetDouble(Dictionary<string, object> dict, string key)
    {
        if (dict == null || !dict.ContainsKey(key) || dict[key] == null) return 0;
        try { return Convert.ToDouble(dict[key]); } catch { return 0; }
    }

    internal static bool PortInUse(int port)
    {
        try
        {
            using (var c = new TcpClient())
            {
                var a = c.BeginConnect("127.0.0.1", port, null, null);
                if (!a.AsyncWaitHandle.WaitOne(250)) return false;
                c.EndConnect(a);
                return true;
            }
        }
        catch { return false; }
    }

    internal static SystemStatsInfo FetchSystemStatsSync(string uiUrl, int timeoutMs = 1800)
    {
        try
        {
            var req = (HttpWebRequest)WebRequest.Create(uiUrl + "system_stats");
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.Proxy = null;
            using (var res = (HttpWebResponse)req.GetResponse())
            {
                if (res.StatusCode != HttpStatusCode.OK) return new SystemStatsInfo { Connected = false };
                using (var reader = new StreamReader(res.GetResponseStream(), Encoding.UTF8))
                    return ParseSystemStats(reader.ReadToEnd());
            }
        }
        catch
        {
            return new SystemStatsInfo { Connected = false };
        }
    }

    internal static string ReadEmbeddedUi()
    {
        var asm = Assembly.GetExecutingAssembly();
        using (var s = asm.GetManifestResourceStream("ComfyOrbit.ui.html"))
        {
            if (s == null) throw new InvalidOperationException("缺少嵌入资源 ComfyOrbit.ui.html");
            using (var r = new StreamReader(s, Encoding.UTF8))
                return r.ReadToEnd();
        }
    }

    internal static void CheckSelf()
    {
        var v1 = ParseVm("RUNNING|198.51.100.10|2026-12-25T10:00:00.000-08:00|3600|https://www.googleapis.com/compute/v1/projects/p/zones/asia-northeast1-c/machineTypes/g2-standard-8|STANDARD");
        if (v1.State != "RUNNING" || v1.IP != "198.51.100.10" || !v1.LastStartUtc.HasValue || v1.MaxRunSeconds != 3600 || v1.MachineType != "g2-standard-8" || v1.ProvisioningModel != "STANDARD")
            throw new Exception("ParseVm pipe format failed");

        var v2 = ParseVm("RUNNING\t198.51.100.10");
        if (v2.State != "RUNNING" || v2.IP != "198.51.100.10" || v2.MaxRunSeconds != 3600)
            throw new Exception("ParseVm legacy format failed");

        var v3 = ParseVm("TERMINATED|||14400");
        if (v3.State != "TERMINATED" || v3.IP != null || v3.MaxRunSeconds != 14400)
            throw new Exception("ParseVm 14400 failed");

        var v4 = ParseVm("TERMINATED|||");
        if (v4.MaxRunSeconds != 0)
            throw new Exception("ParseVm unlimited failed");

        var cfg = new LauncherConfig
        {
            projectId = "demo-gcp-project",
            zone = "asia-northeast1-c",
            instanceName = "comfyui-demo",
            machineType = "g2-standard-4",
            sshUser = "demo-user",
            sshKeyPath = @"C:\keys\demo_key",
            knownHostsPath = @"C:\keys\demo_known_hosts",
            localPort = 18188,
            remotePort = 8188,
            provisioningModel = "SPOT"
        };

        if (ExtractRegion("asia-northeast1-c") != "asia-northeast1")
            throw new Exception("ExtractRegion failed");
        if (!IsStockoutError("reason: stockout message: does not have enough resources"))
            throw new Exception("IsStockoutError positive failed");
        if (IsStockoutError("Permission denied (publickey)"))
            throw new Exception("IsStockoutError negative failed");

        var ssh = SshArgs(cfg, "198.51.100.10");
        if (!ssh.Contains("StrictHostKeyChecking=yes") || !ssh.Contains("127.0.0.1:18188:127.0.0.1:8188") || !ssh.Contains("HostKeyAlias=comfyui-demo"))
            throw new Exception("SshArgs security check failed");

        var mtArgs = BuildSetMachineTypeArgs(cfg, "g2-standard-8");
        if (!mtArgs.Contains("--machine-type=g2-standard-8"))
            throw new Exception("BuildSetMachineTypeArgs failed");

        var sSpot4 = BuildSetSchedulingArgs(cfg, "SPOT", 14400);
        if (!sSpot4.Contains("--provisioning-model=SPOT") || !sSpot4.Contains("--preemptible") || !sSpot4.Contains("--instance-termination-action=STOP") || !sSpot4.Contains("--max-run-duration=14400s") || sSpot4.Contains("DELETE"))
            throw new Exception("BuildSetSchedulingArgs SPOT 4h failed");

        var sStd0 = BuildSetSchedulingArgs(cfg, "STANDARD", 0);
        if (!sStd0.Contains("--clear-instance-termination-action --clear-max-run-duration") || !sStd0.Contains("--provisioning-model=STANDARD") || !sStd0.Contains("--no-preemptible"))
            throw new Exception("BuildSetSchedulingArgs STANDARD unlimited failed");

        var v5 = ParseVm("TERMINATED|||3600|g2-standard-8||false");
        if (v5.ProvisioningModel != "STANDARD")
            throw new Exception("ParseVm fallback preemptible=false failed");

        var v6 = ParseVm("TERMINATED|||3600|g2-standard-8||true");
        if (v6.ProvisioningModel != "SPOT")
            throw new Exception("ParseVm fallback preemptible=true failed");

        var jSpot4 = BuildSetSchedulingJson("SPOT", 14400);
        if (!jSpot4.Contains("\"provisioningModel\":\"SPOT\"") || !jSpot4.Contains("\"preemptible\":true") || !jSpot4.Contains("\"instanceTerminationAction\":\"STOP\"") || !jSpot4.Contains("\"seconds\":\"14400\"") || jSpot4.Contains("DELETE"))
            throw new Exception("BuildSetSchedulingJson SPOT 4h failed");

        var jSpot0 = BuildSetSchedulingJson("SPOT", 0);
        if (!jSpot0.Contains("\"maxRunDuration\":null") || !jSpot0.Contains("\"provisioningModel\":\"SPOT\"") || !jSpot0.Contains("\"preemptible\":true"))
            throw new Exception("BuildSetSchedulingJson SPOT unlimited failed");

        var jStd1 = BuildSetSchedulingJson("STANDARD", 3600);
        if (!jStd1.Contains("\"provisioningModel\":\"STANDARD\"") || !jStd1.Contains("\"preemptible\":false") || !jStd1.Contains("\"preemptionNoticeDuration\":null") || !jStd1.Contains("\"instanceTerminationAction\":\"STOP\"") || !jStd1.Contains("\"seconds\":\"3600\"") || jStd1.Contains("DELETE"))
            throw new Exception("BuildSetSchedulingJson STANDARD 1h failed");

        var jStd0 = BuildSetSchedulingJson("STANDARD", 0);
        if (!jStd0.Contains("\"preemptionNoticeDuration\":null") || !jStd0.Contains("\"instanceTerminationAction\":null") || !jStd0.Contains("\"maxRunDuration\":null") || !jStd0.Contains("\"preemptible\":false"))
            throw new Exception("BuildSetSchedulingJson STANDARD unlimited failed");

        var cr = BuildCreateFromMachineImageArgs(cfg, "asia-northeast1-a", "tmp-img-1", "g2-standard-4", "SPOT", 3600);
        if (!cr.Contains("--source-machine-image=tmp-img-1") || !cr.Contains("--zone=asia-northeast1-a") || !cr.Contains("--provisioning-model=SPOT") || cr.Contains("--preemptible") || cr.Contains("--no-preemptible") || !cr.Contains("--instance-termination-action=STOP") || cr.Contains("DELETE"))
            throw new Exception("BuildCreateFromMachineImageArgs SPOT failed");

        var crStd = BuildCreateFromMachineImageArgs(cfg, "asia-northeast1-a", "tmp-img-1", "g2-standard-4", "STANDARD", 3600);
        if (!crStd.Contains("--provisioning-model=STANDARD") || crStd.Contains("--preemptible") || crStd.Contains("--no-preemptible"))
            throw new Exception("BuildCreateFromMachineImageArgs STANDARD failed");

        var parsedZones = ParseZonesList("https://www.googleapis.com/compute/v1/projects/p/zones/asia-northeast1-a;https://www.googleapis.com/compute/v1/projects/p/zones/asia-northeast1-b;https://www.googleapis.com/compute/v1/projects/p/zones/asia-northeast1-c", "asia-northeast1-c");
        if (parsedZones.Count != 2 || parsedZones[0] != "asia-northeast1-a" || parsedZones[1] != "asia-northeast1-b")
            throw new Exception("ParseZonesList failed");

        var stL4 = ParseSystemStats("{\"system\":{\"ram_total\":17179869184,\"ram_free\":10737418240},\"devices\":[{\"name\":\"cuda:0 NVIDIA L4 : cudaMallocAsync\",\"vram_total\":24152899584,\"vram_free\":12076449792}]}");
        if (!stL4.Connected || stL4.GpuName != "NVIDIA L4" || Math.Abs(stL4.VramUsedGb - 11.24) > 0.1 || Math.Abs(stL4.RamUsedGb - 6.0) > 0.1)
            throw new Exception("ParseSystemStats L4 failed");

        var stA100 = ParseSystemStats("{\"devices\":[{\"name\":\"cuda:0 NVIDIA A100-SXM4-40GB\",\"vram_total\":42949672960,\"vram_free\":21474836480}]}");
        if (!stA100.Connected || stA100.GpuName != "NVIDIA A100-SXM4-40GB")
            throw new Exception("ParseSystemStats A100 failed");

        if (!HiddenCommand(@"C:\Google Cloud SDK\bin\gcloud.cmd", "compute instances describe test").StartsWith("/d /s /c"))
            throw new Exception("HiddenCommand check failed");

        var html = ReadEmbeddedUi();
        if (html.Length < 4000 || !html.Contains("ComfyOrbit"))
            throw new Exception("Embedded UI resource check failed");
    }
}

internal sealed class LauncherForm : Form
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    [DllImport("dwmapi.dll")]
    static extern int DwmExtendFrameIntoClientArea(IntPtr hWnd, ref MARGINS pMarInset);
    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct MARGINS { public int cxLeftWidth, cxRightWidth, cyTopHeight, cyBottomHeight; }

    readonly WebView2 webView = new WebView2();
    readonly List<Dictionary<string, object>> logBuffer = new List<Dictionary<string, object>>();
    readonly StringBuilder sshError = new StringBuilder();
    readonly System.Windows.Forms.Timer pollTimer = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer exitFallbackTimer = new System.Windows.Forms.Timer();

    readonly bool isPreview;
    readonly string previewOutPath;
    readonly UserPrefs prefs;
    LauncherConfig config;

    string gcloud;
    string currentUiState = "unknown";
    string currentTitle = "正在检查状态…";
    string currentSub = "读取云端 GPU 虚拟机实时状态，不会触发开机费用。";
    int currentStep;
    int currentProgress;
    long? runningSinceMs;
    int maxRunSeconds = 3600;
    volatile bool busy;
    volatile bool mayBeRunning;
    volatile bool tunnelConnected;
    volatile bool webReady;
    string lastKnownVmState = "";
    bool zonesPrefetched;
    bool exiting;
    bool allowClose;
    bool finishStarted;
    bool statsInFlight;
    Process tunnel;
    readonly object tunnelLock = new object();

    public LauncherForm(bool preview, string previewOutPath, string previewTheme)
    {
        this.isPreview = preview;
        this.previewOutPath = previewOutPath;
        this.prefs = LauncherLogic.LoadPrefs();
        this.config = LauncherLogic.LoadConfig();

        if (preview)
        {
            if (previewTheme == "dark" || previewTheme == "light")
                this.prefs.theme = previewTheme;
            this.config = new LauncherConfig
            {
                projectId = "demo-gcp-project",
                zone = "asia-northeast1-c",
                instanceName = "comfyui-spot-demo",
                machineType = "g2-standard-4",
                sshUser = "demo-user",
                sshKeyPath = @"C:\Users\demo\.ssh\comfyui_tunnel_key",
                knownHostsPath = @"C:\Users\demo\.ssh\comfyui_known_hosts",
                localPort = 18188,
                remotePort = 8188,
                gpuLabel = "NVIDIA L4 · 24 GB",
                regionLabel = "L4",
                hourlyCostUsd = 0.52,
                billingAccountId = "",
                provisioningModel = "SPOT"
            };
        }

        var bgColor = prefs.theme == "light" ? Color.FromArgb(244, 244, 246) : Color.FromArgb(9, 9, 11);

        float dpiScale = 1f;
        try
        {
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                dpiScale = Math.Max(1f, g.DpiX / 96f);
        }
        catch { }

        Text = "ComfyOrbit";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.None;
        MaximizeBox = false;
        MinimizeBox = true;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size((int)Math.Round(520 * dpiScale), (int)Math.Round(618 * dpiScale));
        BackColor = bgColor;
        DoubleBuffered = true;
        if (preview) ShowInTaskbar = false;
        try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        webView.Dock = DockStyle.Fill;
        webView.DefaultBackgroundColor = bgColor;
        Controls.Add(webView);

        gcloud = LauncherLogic.FindCloud();

        pollTimer.Interval = 4000;
        pollTimer.Tick += delegate { PollStatsAsync(); };

        exitFallbackTimer.Interval = 220;
        exitFallbackTimer.Tick += delegate
        {
            exitFallbackTimer.Stop();
            FinishExitAsync();
        };

        FormClosing += HandleClosing;
        Load += async delegate { await InitWebViewAsync(); };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int round = 2;
            DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
            int dark = prefs.theme == "dark" ? 1 : 0;
            DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
            var m = new MARGINS { cxLeftWidth = 0, cxRightWidth = 0, cyTopHeight = 0, cyBottomHeight = 1 };
            DwmExtendFrameIntoClientArea(Handle, ref m);
        }
        catch { }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style |= 0x20000;
            cp.ClassStyle |= 0x20000;
            return cp;
        }
    }

    async Task InitWebViewAsync()
    {
        try
        {
            var loaderDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "webview2");
            try { CoreWebView2Environment.SetLoaderDllFolderPath(loaderDir); } catch { }

            var userDataDir = Path.Combine(LauncherLogic.AppDataDir, "WebView2Data");
            Directory.CreateDirectory(userDataDir);

            var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
            await webView.EnsureCoreWebView2Async(env);

            var core = webView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;

            core.WebMessageReceived += OnWebMessage;

            var html = LauncherLogic.ReadEmbeddedUi();
            if (isPreview)
                html = html.Replace("<script>", "<script>window.__PREVIEW_NO_SPLASH__=true;");
            core.NavigateToString(html);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "WebView2 界面引擎初始化失败：\n" + ex.Message + "\n\n请确认 webview2 文件夹完整。",
                "ComfyOrbit",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
            allowClose = true;
            Close();
        }
    }

    void SendToUi(object payload)
    {
        try
        {
            if (!webReady || IsDisposed || !IsHandleCreated) return;
            var raw = new JavaScriptSerializer().Serialize(payload);
            if (InvokeRequired)
            {
                BeginInvoke(new Action(delegate
                {
                    try
                    {
                        if (!IsDisposed && webView != null && webView.CoreWebView2 != null)
                            webView.CoreWebView2.PostWebMessageAsJson(raw);
                    }
                    catch { }
                }));
            }
            else if (webView != null && webView.CoreWebView2 != null)
            {
                webView.CoreWebView2.PostWebMessageAsJson(raw);
            }
        }
        catch { }
    }

    void AddLog(string level, string message)
    {
        var entry = new Dictionary<string, object>
        {
            { "type", "log" },
            { "level", level },
            { "time", DateTime.Now.ToString("HH:mm:ss") },
            { "message", message }
        };
        lock (logBuffer)
        {
            logBuffer.Add(entry);
            if (logBuffer.Count > 300) logBuffer.RemoveAt(0);
        }
        SendToUi(entry);
    }

    Dictionary<string, object> ConfigDto()
    {
        return new Dictionary<string, object>
        {
            { "projectId", config.projectId },
            { "zone", config.zone },
            { "instanceName", config.instanceName },
            { "machineType", config.machineType },
            { "sshUser", config.sshUser },
            { "sshKeyPath", config.sshKeyPath },
            { "knownHostsPath", config.knownHostsPath },
            { "localPort", config.localPort },
            { "remotePort", config.remotePort },
            { "gpuLabel", config.gpuLabel },
            { "regionLabel", config.regionLabel },
            { "hourlyCostUsd", config.hourlyCostUsd },
            { "billingAccountId", config.billingAccountId },
            { "provisioningModel", config.provisioningModel },
            { "configured", config.IsConfigured() },
            { "configPath", LauncherLogic.ActiveConfigPath }
        };
    }

    Dictionary<string, object> StateDto()
    {
        return new Dictionary<string, object>
        {
            { "type", "state" },
            { "uiState", currentUiState },
            { "title", currentTitle },
            { "sub", currentSub },
            { "busy", busy },
            { "step", currentStep },
            { "progress", currentProgress },
            { "runningSinceMs", runningSinceMs },
            { "maxRunSeconds", maxRunSeconds },
            { "tunnelConnected", tunnelConnected },
            { "mayBeRunning", mayBeRunning },
            { "zone", config.zone },
            { "machineType", config.machineType },
            { "provisioningModel", config.provisioningModel },
            { "hourlyCostUsd", config.hourlyCostUsd }
        };
    }

    void PushState(string uiState, string title, string sub, bool isBusy, int step, int progress)
    {
        currentUiState = uiState;
        currentTitle = title;
        currentSub = sub;
        busy = isBusy;
        currentStep = step;
        currentProgress = progress;
        SendToUi(StateDto());
    }

    void PushSdk()
    {
        SendToUi(new Dictionary<string, object>
        {
            { "type", "sdk" },
            { "ready", LauncherLogic.ValidCloud(gcloud) },
            { "path", gcloud ?? "" }
        });
    }

    void PersistConfigSilently()
    {
        try
        {
            LauncherLogic.SaveConfig(config);
            SendToUi(new Dictionary<string, object> { { "type", "config" }, { "config", ConfigDto() } });
        }
        catch { }
    }

    void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        Dictionary<string, object> msg;
        try { msg = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(e.WebMessageAsJson); }
        catch { return; }
        if (msg == null || !msg.ContainsKey("type")) return;
        string type = Convert.ToString(msg["type"]);

        switch (type)
        {
            case "ready": OnUiReady(); break;
            case "drag": ReleaseCapture(); SendMessage(Handle, 0xA1, 0x2, 0); break;
            case "minimize": WindowState = FormWindowState.Minimized; break;
            case "requestClose": RequestClose(); break;
            case "forceClose": StartSmoothExit(); break;
            case "exitAnimationDone": exitFallbackTimer.Stop(); FinishExitAsync(); break;
            case "refresh": BeginWork(RefreshState); break;
            case "startConfirmed":
                int? desiredHours = null;
                if (msg.ContainsKey("desiredHours") && msg["desiredHours"] != null)
                {
                    int dh;
                    if (int.TryParse(Convert.ToString(msg["desiredHours"]), out dh) && dh >= 0 && dh <= 24)
                        desiredHours = dh;
                }
                BeginWork(delegate { StartVm(desiredHours); });
                break;
            case "setDuration":
                int targetHours = -1;
                if (msg.ContainsKey("hours") && msg["hours"] != null)
                    int.TryParse(Convert.ToString(msg["hours"]), out targetHours);
                if (targetHours < 0 || targetHours > 24)
                {
                    SendToUi(new Dictionary<string, object> { { "type", "toast" }, { "message", "时长须为 0–24 小时" } });
                    break;
                }
                BeginWork(delegate { UpdateMaxRunDuration(targetHours); });
                break;
            case "listZones": ListCandidateZonesAsync(); break;
            case "updateInstanceConfig":
                string nextMt = msg.ContainsKey("machineType") ? Convert.ToString(msg["machineType"]) : config.machineType;
                string nextModel = msg.ContainsKey("provisioningModel") ? Convert.ToString(msg["provisioningModel"]) : config.provisioningModel;
                bool startAfter = msg.ContainsKey("startAfter") && Convert.ToBoolean(msg["startAfter"]);
                BeginWork(delegate { UpdateInstanceConfig(nextMt, nextModel, startAfter); });
                break;
            case "migrateZone":
                string targetZone = msg.ContainsKey("targetZone") ? Convert.ToString(msg["targetZone"]) : "";
                bool autoPick = msg.ContainsKey("autoPick") && Convert.ToBoolean(msg["autoPick"]);
                BeginWork(delegate { MigrateZone(targetZone, autoPick); });
                break;
            case "stopConfirmed":
                bool exitAfter = msg.ContainsKey("exitAfter") && Convert.ToBoolean(msg["exitAfter"]);
                BeginWork(delegate { StopVm(exitAfter); });
                break;
            case "openUi": LaunchUrl(config.UiUrl); AddLog("info", "已打开 ComfyUI 网页。"); break;
            case "openCredits": LaunchUrl(config.BillingCreditsUrl); break;
            case "openConsole": LaunchUrl(config.ConsoleUrl); break;
            case "login": Login(); break;
            case "chooseCloud": ChooseCloud(); break;
            case "installCloud": LaunchUrl(LauncherLogic.InstallerUrl); break;
            case "browseFile": BrowseConfigFile(msg.ContainsKey("field") ? Convert.ToString(msg["field"]) : ""); break;
            case "saveConfig": SaveConfigFromUi(msg); break;
            case "runDiag": RunDiagAsync(); break;
            case "killTunnel":
                Task.Run(delegate
                {
                    StopTunnelSafe();
                    tunnelConnected = false;
                    SendToUi(new Dictionary<string, object> { { "type", "stats" }, { "connected", false } });
                    AddLog("info", "已关闭本程序管理的 SSH 隧道进程。");
                    RunDiagAsync();
                });
                break;
            case "copyText":
                try
                {
                    var text = msg.ContainsKey("text") ? Convert.ToString(msg["text"]) : "";
                    var label = msg.ContainsKey("label") ? Convert.ToString(msg["label"]) : "已复制";
                    if (!String.IsNullOrEmpty(text))
                    {
                        Clipboard.SetText(text);
                        SendToUi(new Dictionary<string, object> { { "type", "toast" }, { "message", label } });
                    }
                }
                catch { }
                break;
            case "setPrefs":
                if (msg.ContainsKey("theme"))
                {
                    var t = Convert.ToString(msg["theme"]);
                    if (t == "dark" || t == "light")
                    {
                        prefs.theme = t;
                        var bg = t == "light" ? Color.FromArgb(244, 244, 246) : Color.FromArgb(9, 9, 11);
                        BackColor = bg;
                        webView.DefaultBackgroundColor = bg;
                        try { int dark = t == "dark" ? 1 : 0; DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)); } catch { }
                    }
                }
                if (msg.ContainsKey("splashEnabled"))
                    prefs.splashEnabled = Convert.ToBoolean(msg["splashEnabled"]);
                if (msg.ContainsKey("closeBehavior"))
                    prefs.closeBehavior = Convert.ToString(msg["closeBehavior"]) == "closeOnly" ? "closeOnly" : "ask";
                LauncherLogic.SavePrefs(prefs);
                break;
        }
    }

    void BrowseConfigFile(string field)
    {
        if (field != "sshKeyPath" && field != "knownHostsPath") return;
        string title = field == "sshKeyPath" ? "选择 SSH 私钥文件" : "选择 known_hosts 主机校验文件";
        using (var d = new OpenFileDialog { Title = title, Filter = "所有文件|*.*", CheckFileExists = true })
        {
            if (d.ShowDialog(this) == DialogResult.OK)
                SendToUi(new Dictionary<string, object> { { "type", "filePicked" }, { "field", field }, { "path", d.FileName } });
        }
    }

    void SaveConfigFromUi(Dictionary<string, object> msg)
    {
        try
        {
            var next = new LauncherConfig
            {
                projectId = GetStr(msg, "projectId"),
                zone = GetStr(msg, "zone"),
                instanceName = GetStr(msg, "instanceName"),
                machineType = GetStr(msg, "machineType"),
                sshUser = GetStr(msg, "sshUser"),
                sshKeyPath = GetStr(msg, "sshKeyPath"),
                knownHostsPath = GetStr(msg, "knownHostsPath"),
                localPort = GetInt(msg, "localPort", 18188),
                remotePort = GetInt(msg, "remotePort", 8188),
                gpuLabel = GetStr(msg, "gpuLabel"),
                regionLabel = GetStr(msg, "regionLabel"),
                hourlyCostUsd = GetDouble(msg, "hourlyCostUsd", 0.52),
                billingAccountId = GetStr(msg, "billingAccountId"),
                provisioningModel = GetStr(msg, "provisioningModel")
            };
            next.Normalize();
            LauncherLogic.SaveConfig(next);
            config = next;

            SendToUi(new Dictionary<string, object> { { "type", "config" }, { "config", ConfigDto() } });
            SendToUi(new Dictionary<string, object> { { "type", "toast" }, { "message", "配置已保存" } });
            AddLog("ok", "已保存实例配置：" + (config.instanceName.Length > 0 ? config.instanceName : "（未填写实例名）"));
            RunDiagAsync();

            if (config.IsConfigured() && LauncherLogic.ValidCloud(gcloud) && !busy)
            {
                pollTimer.Start();
                BeginWork(RefreshState);
            }
        }
        catch (Exception ex)
        {
            AddLog("error", "保存配置失败：" + ex.Message);
            SendToUi(new Dictionary<string, object> { { "type", "toast" }, { "message", "保存失败，请检查输入" } });
        }
    }

    static string GetStr(Dictionary<string, object> d, string k) { return (d.ContainsKey(k) && d[k] != null) ? Convert.ToString(d[k]) : ""; }
    static int GetInt(Dictionary<string, object> d, string k, int fallback) { int v; return (d.ContainsKey(k) && d[k] != null && int.TryParse(Convert.ToString(d[k]), out v)) ? v : fallback; }
    static double GetDouble(Dictionary<string, object> d, string k, double fallback) { double v; return (d.ContainsKey(k) && d[k] != null && double.TryParse(Convert.ToString(d[k]), out v)) ? v : fallback; }

    void OnUiReady()
    {
        webReady = true;
        bool openSettings = false;

        if (isPreview)
        {
            currentUiState = "connected";
            currentTitle = "ComfyUI 已就绪";
            currentSub = "私有加密通道已连接，点击下方按钮立即进入创作界面。";
            runningSinceMs = LauncherLogic.ToUnixMs(DateTime.UtcNow.AddMinutes(-14).AddSeconds(-28));
            maxRunSeconds = 14400;
            tunnelConnected = true;
            mayBeRunning = true;
        }
        else if (!config.IsConfigured() || gcloud == null)
        {
            currentUiState = "unconfigured";
            currentTitle = gcloud == null ? "首次使用需配置 CLI" : "尚未配置云端实例";
            currentSub = "请在「设置」页完成 Google Cloud CLI 登录并填写实例信息。";
            openSettings = true;
        }

        List<Dictionary<string, object>> logsCopy;
        lock (logBuffer) { logsCopy = new List<Dictionary<string, object>>(logBuffer); }

        SendToUi(new Dictionary<string, object>
        {
            { "type", "init" },
            { "preview", isPreview },
            { "openSettings", openSettings },
            { "config", ConfigDto() },
            { "prefs", new Dictionary<string, object>
                {
                    { "theme", prefs.theme },
                    { "splashEnabled", prefs.splashEnabled },
                    { "closeBehavior", prefs.closeBehavior }
                }
            },
            { "sdk", new Dictionary<string, object>
                {
                    { "ready", LauncherLogic.ValidCloud(gcloud) },
                    { "path", gcloud ?? "" }
                }
            },
            { "vm", StateDto() },
            { "logs", logsCopy }
        });

        AddLog("info", "ComfyOrbit v1.1.1 已就绪。尚未执行开机或创建云端资源。");

        if (isPreview)
        {
            SendToUi(new Dictionary<string, object>
            {
                { "type", "stats" },
                { "connected", true },
                { "gpuName", "NVIDIA L4" },
                { "vramTotalGb", 22.5 },
                { "vramUsedGb", 14.2 },
                { "ramTotalGb", 16.0 },
                { "ramUsedGb", 7.4 }
            });
            CapturePreviewLater();
            return;
        }

        if (gcloud != null && config.IsConfigured())
        {
            pollTimer.Start();
            BeginWork(RefreshState);
        }
    }

    async void CapturePreviewLater()
    {
        try
        {
            await Task.Delay(750);
            Directory.CreateDirectory(Path.GetDirectoryName(previewOutPath));
            using (var fs = File.Create(previewOutPath))
                await webView.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.ToString()); }
        finally { allowClose = true; Close(); }
    }

    void RequestClose()
    {
        if (exiting) return;
        if (busy) { SendToUi(new Dictionary<string, object> { { "type", "showBusyNotice" } }); return; }
        if ((mayBeRunning || IsTunnelAlive()) && prefs.closeBehavior != "closeOnly")
        {
            SendToUi(new Dictionary<string, object> { { "type", "showExitConfirm" } });
            return;
        }
        StartSmoothExit();
    }

    void StartSmoothExit()
    {
        if (exiting) return;
        exiting = true;
        pollTimer.Stop();
        if (webReady && webView.CoreWebView2 != null)
        {
            SendToUi(new Dictionary<string, object> { { "type", "playExit" } });
            exitFallbackTimer.Start();
        }
        else FinishExitAsync();
    }

    void FinishExitAsync()
    {
        if (finishStarted) return;
        finishStarted = true;
        pollTimer.Stop();
        exitFallbackTimer.Stop();
        try { Hide(); } catch { }
        Task.Run(delegate
        {
            StopTunnelSafe();
            try { BeginInvoke(new Action(delegate { allowClose = true; Application.Exit(); })); } catch { }
        });
    }

    void HandleClosing(object sender, FormClosingEventArgs e)
    {
        if (isPreview || allowClose) return;
        e.Cancel = true;
        RequestClose();
    }

    bool IsTunnelAlive() { lock (tunnelLock) { try { return tunnel != null && !tunnel.HasExited; } catch { return false; } } }

    void StartTunnel(string ip)
    {
        StopTunnelSafe();
        lock (sshError) { sshError.Clear(); }
        var proc = new Process();
        proc.StartInfo = new ProcessStartInfo("ssh.exe", LauncherLogic.SshArgs(config, ip))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        proc.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
        {
            if (e.Data != null) lock (sshError) { if (sshError.Length < 4000) sshError.AppendLine(e.Data); }
        };
        proc.OutputDataReceived += delegate { };
        proc.Start();
        proc.BeginErrorReadLine();
        proc.BeginOutputReadLine();
        lock (tunnelLock) { tunnel = proc; }
    }

    void StopTunnelSafe()
    {
        Process p;
        lock (tunnelLock) { p = tunnel; tunnel = null; }
        if (p == null) return;
        try { if (!p.HasExited) { p.Kill(); p.WaitForExit(1500); } } catch { }
        finally { try { p.Dispose(); } catch { } }
    }

    void PollStatsAsync()
    {
        if (isPreview || exiting || busy || statsInFlight) return;
        if (!mayBeRunning && !IsTunnelAlive() && !tunnelConnected) return;
        statsInFlight = true;
        Task.Run(delegate
        {
            try
            {
                var stats = LauncherLogic.FetchSystemStatsSync(config.UiUrl, 1600);
                tunnelConnected = stats.Connected;
                SendToUi(new Dictionary<string, object>
                {
                    { "type", "stats" },
                    { "connected", stats.Connected },
                    { "gpuName", stats.GpuName ?? config.gpuLabel },
                    { "vramTotalGb", Math.Round(stats.VramTotalGb, 2) },
                    { "vramUsedGb", Math.Round(stats.VramUsedGb, 2) },
                    { "ramTotalGb", Math.Round(stats.RamTotalGb, 2) },
                    { "ramUsedGb", Math.Round(stats.RamUsedGb, 2) }
                });
                if (!busy && currentUiState == "connected" && !stats.Connected)
                {
                    VmInfo check = null;
                    try { check = Describe(); } catch { }
                    if (busy) return;
                    if (check != null && (check.State == "TERMINATED" || check.State == "SUSPENDED"))
                    {
                        StopTunnelSafe();
                        mayBeRunning = false;
                        tunnelConnected = false;
                        runningSinceMs = null;
                        PushState("stopped", "云服务器已停止", "检测到云端实例已停机（可能已达自动关机时限或被回收）。", false, 0, 0);
                        AddLog("warn", "检测到云端实例已停机（" + check.State + "），已自动释放本地隧道。");
                    }
                    else
                    {
                        PushState("running", "已开机，连接已断开", "云端仍在运行计费中，可点击重新建立私有连接。", false, 0, 0);
                    }
                }
                else if (!busy && currentUiState == "running" && stats.Connected)
                    PushState("connected", "ComfyUI 已就绪", "点击下方按钮即可打开网页开始使用。", false, 0, 100);
            }
            catch { }
            finally { statsInFlight = false; }
        });
    }

    void RunDiagAsync()
    {
        Task.Run(delegate
        {
            var items = new List<Dictionary<string, object>>();
            bool hasCloud = LauncherLogic.ValidCloud(gcloud);
            items.Add(new Dictionary<string, object> { { "name", "Google Cloud CLI" }, { "status", hasCloud ? "ok" : "err" }, { "detail", hasCloud ? "已找到 gcloud.cmd" : "未配置路径" } });
            bool hasCfg = config.IsConfigured();
            items.Add(new Dictionary<string, object> { { "name", "实例配置" }, { "status", hasCfg ? "ok" : "warn" }, { "detail", hasCfg ? config.instanceName + " (" + config.zone + ")" : "请在下方填写项目 ID 与实例名" } });
            bool hasKey = false; try { hasKey = !String.IsNullOrWhiteSpace(config.sshKeyPath) && File.Exists(config.sshKeyPath); } catch { }
            items.Add(new Dictionary<string, object> { { "name", "SSH 专用私钥" }, { "status", hasKey ? "ok" : "err" }, { "detail", hasKey ? "文件存在" : "未配置或文件不存在" } });
            bool hasHosts = false; try { hasHosts = !String.IsNullOrWhiteSpace(config.knownHostsPath) && File.Exists(config.knownHostsPath); } catch { }
            items.Add(new Dictionary<string, object> { { "name", "主机指纹校验" }, { "status", hasHosts ? "ok" : "err" }, { "detail", hasHosts ? "known_hosts 正常" : "未配置或文件缺失" } });
            bool portBusy = LauncherLogic.PortInUse(config.localPort);
            bool ownTunnel = IsTunnelAlive();
            items.Add(new Dictionary<string, object> { { "name", "本地端口 " + config.localPort }, { "status", portBusy ? (ownTunnel ? "ok" : "warn") : "ok" }, { "detail", portBusy ? (ownTunnel ? "本程序 SSH 隧道占用中" : "被外部程序或旧连接占用") : "空闲可用" } });
            SendToUi(new Dictionary<string, object> { { "type", "diag" }, { "items", items }, { "canKillTunnel", ownTunnel } });
        });
    }

    void ListCandidateZonesAsync()
    {
        if (!LauncherLogic.ValidCloud(gcloud) || !config.IsConfigured()) return;
        Task.Run(delegate
        {
            try
            {
                var zones = QueryCandidateZones(config.zone, config.machineType, true);
                SendToUi(new Dictionary<string, object> { { "type", "zones" }, { "currentZone", config.zone }, { "zones", zones } });
            }
            catch (Exception ex) { AddLog("warn", "查询候选可用区失败：" + LauncherLogic.TrimLog(ex.Message)); }
        });
    }

    List<string> QueryCandidateZones(string baseZone, string machineType, bool includeCurrent)
    {
        string region = LauncherLogic.ExtractRegion(baseZone);
        string raw = Gcloud("compute regions describe " + region + " --project=" + config.projectId + " --format=\"value(zones)\" --quiet", 30000);
        return LauncherLogic.ParseZonesList(raw, includeCurrent ? null : baseZone);
    }

    static void LaunchUrl(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }

    bool EnsureReady()
    {
        if (!LauncherLogic.ValidCloud(gcloud)) { gcloud = LauncherLogic.FindCloud(); PushSdk(); }
        if (gcloud == null)
        {
            SendToUi(new Dictionary<string, object> { { "type", "openTab" }, { "tab", "settings" } });
            SendToUi(new Dictionary<string, object> { { "type", "showInfoModal" }, { "tone", "amber" }, { "title", "尚未找到 Google Cloud CLI" }, { "desc", "请在「设置」页点击「官方安装」，安装完成后点「选择路径」或重启启动器。" } });
            return false;
        }
        if (!config.IsConfigured())
        {
            SendToUi(new Dictionary<string, object> { { "type", "openTab" }, { "tab", "settings" } });
            SendToUi(new Dictionary<string, object> { { "type", "showInfoModal" }, { "tone", "amber" }, { "title", "请先填写实例配置" }, { "desc", "请在「设置」页填写 Google Cloud 项目 ID、可用区、实例名和 SSH 用户名后点击「保存配置」。" } });
            return false;
        }
        return true;
    }

    void Login()
    {
        if (!LauncherLogic.ValidCloud(gcloud)) { gcloud = LauncherLogic.FindCloud(); PushSdk(); }
        if (gcloud == null)
        {
            SendToUi(new Dictionary<string, object> { { "type", "showInfoModal" }, { "tone", "amber" }, { "title", "尚未找到 Google Cloud CLI" }, { "desc", "请先安装 Google Cloud CLI，完成后再点「Google 登录」。" } });
            return;
        }
        Process.Start(new ProcessStartInfo("cmd.exe", LauncherLogic.VisibleCommand(gcloud, "auth login")) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Normal });
        AddLog("info", "已打开登录窗口，请在浏览器授权后关闭命令行并点击「刷新」。");
    }

    void ChooseCloud()
    {
        using (var d = new OpenFileDialog { Title = "选择 Google Cloud SDK 的 bin\\gcloud.cmd", Filter = "Google Cloud CLI|gcloud.cmd", CheckFileExists = true })
        {
            if (d.ShowDialog(this) == DialogResult.OK && LauncherLogic.ValidCloud(d.FileName))
            {
                gcloud = d.FileName;
                Directory.CreateDirectory(LauncherLogic.AppDataDir);
                File.WriteAllText(LauncherLogic.GcloudSettingsPath, gcloud, new UTF8Encoding(false));
                PushSdk();
                AddLog("ok", "已保存 gcloud 路径：" + gcloud);
                RunDiagAsync();
                if (config.IsConfigured()) BeginWork(RefreshState);
            }
        }
    }

    string Gcloud(string args, int timeout = 180000)
    {
        if (!LauncherLogic.ValidCloud(gcloud))
            throw new InvalidOperationException("尚未找到 gcloud.cmd，请先在「设置」中配置。");
        var p = new Process();
        p.StartInfo = new ProcessStartInfo("cmd.exe", LauncherLogic.HiddenCommand(gcloud, args))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        p.StartInfo.EnvironmentVariables["CLOUDSDK_CORE_DISABLE_PROMPTS"] = "1";
        p.StartInfo.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
        using (p)
        {
            p.Start();
            var output = p.StandardOutput.ReadToEndAsync();
            var err = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeout)) { try { p.Kill(); } catch { } throw new TimeoutException("Google Cloud 命令超时，请检查网络后点击「刷新」。"); }
            Task.WaitAll(output, err);
            if (p.ExitCode != 0) throw new InvalidOperationException("Google Cloud 命令失败：" + LauncherLogic.TrimLog(err.Result));
            return output.Result.Trim();
        }
    }

    static string ExtractApiErrorMessage(string rawBody, string fallback)
    {
        if (!String.IsNullOrWhiteSpace(rawBody))
        {
            try
            {
                var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(rawBody);
                if (root != null && root.ContainsKey("error"))
                {
                    var errObj = root["error"] as Dictionary<string, object>;
                    if (errObj != null)
                    {
                        if (errObj.ContainsKey("message") && errObj["message"] != null)
                            return Convert.ToString(errObj["message"]);
                        if (errObj.ContainsKey("errors"))
                        {
                            var errs = errObj["errors"] as ArrayList;
                            if (errs != null && errs.Count > 0)
                            {
                                var msgs = new List<string>();
                                foreach (var item in errs)
                                {
                                    var d = item as Dictionary<string, object>;
                                    if (d != null && d.ContainsKey("message") && d["message"] != null)
                                        msgs.Add(Convert.ToString(d["message"]));
                                }
                                if (msgs.Count > 0) return String.Join("; ", msgs);
                            }
                        }
                    }
                }
            }
            catch { }
            return LauncherLogic.TrimLog(rawBody);
        }
        return fallback;
    }

    Dictionary<string, object> SendComputeRequest(string method, string url, string token, string jsonBody, int timeoutMs = 30000)
    {
        var req = (HttpWebRequest)WebRequest.Create(url);
        req.Method = method;
        req.Timeout = timeoutMs;
        req.ReadWriteTimeout = timeoutMs;
        req.Headers["Authorization"] = "Bearer " + token;
        if (jsonBody != null)
        {
            var bytes = Encoding.UTF8.GetBytes(jsonBody);
            req.ContentType = "application/json; charset=utf-8";
            req.ContentLength = bytes.Length;
            using (var rs = req.GetRequestStream())
                rs.Write(bytes, 0, bytes.Length);
        }
        try
        {
            using (var res = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(res.GetResponseStream(), Encoding.UTF8))
            {
                var txt = sr.ReadToEnd();
                return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(txt);
            }
        }
        catch (WebException wex)
        {
            string errBody = "";
            try
            {
                if (wex.Response != null)
                    using (var sr = new StreamReader(wex.Response.GetResponseStream(), Encoding.UTF8))
                        errBody = sr.ReadToEnd();
            }
            catch { }
            throw new InvalidOperationException("Google Cloud API 请求失败：" + ExtractApiErrorMessage(errBody, wex.Message));
        }
    }

    void SetInstanceScheduling(string zone, string model, int maxRunSeconds)
    {
        string token = Gcloud("auth print-access-token", 30000).Trim();
        if (String.IsNullOrEmpty(token))
            throw new InvalidOperationException("无法获取 Google Cloud 访问令牌，请在「设置」中重新登录。");

        string url = "https://compute.googleapis.com/compute/v1/projects/" + config.projectId
            + "/zones/" + zone + "/instances/" + config.instanceName + "/setScheduling";
        string body = LauncherLogic.BuildSetSchedulingJson(model, maxRunSeconds);
        var op = SendComputeRequest("POST", url, token, body, 30000);
        if (op == null)
            throw new InvalidOperationException("Google Cloud API 返回空响应。");

        if (op.ContainsKey("status") && String.Equals(Convert.ToString(op["status"]), "DONE", StringComparison.OrdinalIgnoreCase))
        {
            if (op.ContainsKey("error") && op["error"] != null)
                throw new InvalidOperationException("设置调度策略失败：" + ExtractApiErrorMessage(new JavaScriptSerializer().Serialize(op), "未知错误"));
            return;
        }

        string opUrl = op.ContainsKey("selfLink") ? Convert.ToString(op["selfLink"]) : "";
        if (String.IsNullOrWhiteSpace(opUrl) && op.ContainsKey("name"))
        {
            opUrl = "https://compute.googleapis.com/compute/v1/projects/" + config.projectId
                + "/zones/" + zone + "/operations/" + Convert.ToString(op["name"]);
        }
        if (String.IsNullOrWhiteSpace(opUrl))
            throw new InvalidOperationException("无法追踪 Google Cloud 异步操作状态。");

        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(1000);
            var cur = SendComputeRequest("GET", opUrl, token, null, 20000);
            if (cur != null && cur.ContainsKey("status") && String.Equals(Convert.ToString(cur["status"]), "DONE", StringComparison.OrdinalIgnoreCase))
            {
                if (cur.ContainsKey("error") && cur["error"] != null)
                    throw new InvalidOperationException("设置调度策略失败：" + ExtractApiErrorMessage(new JavaScriptSerializer().Serialize(cur), "未知错误"));
                return;
            }
        }
        throw new TimeoutException("等待 Google Cloud 调度策略生效超时，请点击「刷新」确认当前状态。");
    }

    VmInfo Describe(string zoneOverride = null, bool autoDiscover = true)
    {
        string zone = String.IsNullOrWhiteSpace(zoneOverride) ? config.zone : zoneOverride.Trim();
        string raw;
        try
        {
            raw = Gcloud("compute instances describe " + config.instanceName + LauncherLogic.CommonArgs(config, zone)
                + " --format=\"value[separator=|](status,networkInterfaces[0].accessConfigs[0].natIP,lastStartTimestamp,scheduling.maxRunDuration.seconds,machineType,scheduling.provisioningModel,scheduling.preemptible)\"", 45000);
        }
        catch (Exception ex)
        {
            if (autoDiscover && zoneOverride == null && ex.Message.IndexOf("was not found", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string found = Gcloud("compute instances list --project=" + config.projectId + " --filter=\"name=" + config.instanceName + "\" --format=\"value(zone)\" --quiet", 45000);
                var foundZone = found.Split(new[] { '\r', '\n', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(z => LauncherLogic.ExtractShortName(z)).FirstOrDefault();
                if (!String.IsNullOrWhiteSpace(foundZone) && !String.Equals(foundZone, zone, StringComparison.OrdinalIgnoreCase))
                {
                    AddLog("info", "已在可用区 " + foundZone + " 自动找回实例并更新配置。");
                    config.zone = foundZone;
                    PersistConfigSilently();
                    return Describe(foundZone, false);
                }
            }
            throw;
        }

        var info = LauncherLogic.ParseVm(raw);
        if (zoneOverride == null)
        {
            lastKnownVmState = info.State;
            mayBeRunning = info.State != "TERMINATED" && info.State != "SUSPENDED";
            maxRunSeconds = info.MaxRunSeconds;
            bool changed = false;
            if (!String.IsNullOrWhiteSpace(info.MachineType) && !String.Equals(config.machineType, info.MachineType, StringComparison.OrdinalIgnoreCase))
            {
                config.machineType = info.MachineType;
                changed = true;
            }
            string pm = LauncherLogic.NormalizeModel(info.ProvisioningModel);
            if (!String.Equals(config.provisioningModel, pm, StringComparison.OrdinalIgnoreCase))
            {
                config.provisioningModel = pm;
                config.hourlyCostUsd = LauncherLogic.EstimateHourlyUsd(config.machineType, pm, config.hourlyCostUsd);
                changed = true;
            }
            if (changed) PersistConfigSilently();

            if (info.State == "RUNNING")
            {
                if (info.LastStartUtc.HasValue) runningSinceMs = LauncherLogic.ToUnixMs(info.LastStartUtc.Value);
                else if (!runningSinceMs.HasValue) runningSinceMs = LauncherLogic.ToUnixMs(DateTime.UtcNow);
            }
            else if (info.State == "TERMINATED" || info.State == "SUSPENDED") runningSinceMs = null;
        }
        return info;
    }

    void BeginWork(Action action)
    {
        if (busy) return;
        if (!EnsureReady()) return;
        busy = true;
        Task.Run(delegate
        {
            try { action(); }
            catch (StockoutException sex)
            {
                AddLog("warn", "可用区缺货：" + LauncherLogic.TrimLog(sex.Message));
                PushState("stopped", "当前可用区暂时缺货", config.zone + " 暂无 " + config.machineType + " (" + config.provisioningModel + ") 库存，可尝试自动换区或切按需版。", false, 0, 0);
                SendToUi(new Dictionary<string, object>
                {
                    { "type", "showStockoutModal" },
                    { "zone", config.zone },
                    { "machineType", config.machineType },
                    { "provisioningModel", config.provisioningModel },
                    { "standardPrice", LauncherLogic.EstimateHourlyUsd(config.machineType, "STANDARD", config.hourlyCostUsd) },
                    { "spotPrice", LauncherLogic.EstimateHourlyUsd(config.machineType, "SPOT", config.hourlyCostUsd) }
                });
            }
            catch (Exception ex)
            {
                string trimmed = LauncherLogic.TrimLog(ex.Message);
                AddLog("error", "错误：" + trimmed);
                SendToUi(new Dictionary<string, object>
                {
                    { "type", "showInfoModal" },
                    { "tone", "red" },
                    { "title", "操作未完成" },
                    { "desc", trimmed + "\n\n完整记录可在「日志」页复制。" }
                });
                if (!mayBeRunning && !tunnelConnected && lastKnownVmState == "TERMINATED")
                    PushState("stopped", "云服务器已停止", "上次配置修改未成功，实例仍保持关机不计费。", false, 0, 0);
                else
                    PushState("error", "操作未完成", "请切换到「日志」页查看详情，或重试操作。", false, 0, 0);
            }
            finally { busy = false; }
        });
    }

    void RefreshState()
    {
        PushState("busy", "正在检查状态…", "向 Google Cloud 查询实例状态，不会触发开机。", true, 0, 35);
        var v = Describe();
        if (v.State == "RUNNING")
        {
            var stats = LauncherLogic.FetchSystemStatsSync(config.UiUrl, 1800);
            tunnelConnected = stats.Connected;
            if (stats.Connected)
            {
                PushState("connected", "ComfyUI 已就绪", "点击下方按钮即可打开网页开始使用。", false, 0, 100);
                SendToUi(new Dictionary<string, object>
                {
                    { "type", "stats" },
                    { "connected", true },
                    { "gpuName", stats.GpuName ?? config.gpuLabel },
                    { "vramTotalGb", Math.Round(stats.VramTotalGb, 2) },
                    { "vramUsedGb", Math.Round(stats.VramUsedGb, 2) },
                    { "ramTotalGb", Math.Round(stats.RamTotalGb, 2) },
                    { "ramUsedGb", Math.Round(stats.RamUsedGb, 2) }
                });
            }
            else PushState("running", "已开机，等待连接", "云端已运行中，点击下方按钮建立私有隧道。", false, 0, 0);
            AddLog("ok", "状态：RUNNING（" + config.zone + " · " + config.machineType + " · " + config.provisioningModel + "）");
        }
        else if (v.State == "TERMINATED" || v.State == "SUSPENDED")
        {
            tunnelConnected = false;
            PushState("stopped", "云服务器已停止", "现在不扣 GPU 费用，点击下方按钮即可一键开机。", false, 0, 0);
            AddLog("info", "状态：" + v.State + "（" + config.zone + " · " + config.machineType + " · " + config.provisioningModel + "）");
        }
        else
        {
            tunnelConnected = false;
            PushState("running", "状态：" + v.State, "云端正在切换状态，稍等片刻再点「刷新」。", false, 0, 0);
            AddLog("warn", "状态：" + v.State);
        }
        if (!zonesPrefetched)
        {
            zonesPrefetched = true;
            ListCandidateZonesAsync();
        }
    }

    static string FormatDurationLabel(int seconds)
    {
        if (seconds <= 0) return "不限时（需手动关机）";
        return seconds % 3600 == 0 ? (seconds / 3600) + " 小时" : Math.Round(seconds / 60.0) + " 分钟";
    }

    void UpdateMaxRunDuration(int hours)
    {
        PushState("busy", "正在更新自动关机时长…", "仅修改云端保护策略，不会启动虚拟机。", true, 0, 45);
        var v = Describe();
        if (v.State != "TERMINATED")
        {
            PushState(tunnelConnected ? "connected" : "running", "请先停止虚拟机", "Google Cloud 要求在关机状态下才能修改自动停机时长。", false, 0, 0);
            SendToUi(new Dictionary<string, object> { { "type", "showInfoModal" }, { "tone", "amber" }, { "title", "需要关机后才能修改" }, { "desc", "Google Cloud 限制必须在实例已停止（TERMINATED）状态下修改自动关机时长。" } });
            return;
        }
        SetInstanceScheduling(config.zone, config.provisioningModel, hours * 3600);
        var verified = Describe();
        var label = FormatDurationLabel(verified.MaxRunSeconds);
        PushState("stopped", "云服务器已停止", "自动关机保护已设为：" + label + "。现在不扣 GPU 费用。", false, 0, 0);
        AddLog("ok", "已更新云端自动关机时长：" + label + "（停机不删盘）。");
        SendToUi(new Dictionary<string, object> { { "type", "toast" }, { "message", "已设为 " + (hours == 0 ? "不限时" : hours + " 小时自动关机") } });
    }

    void UpdateInstanceConfig(string targetMachineType, string targetModel, bool startAfter)
    {
        string mt = (targetMachineType ?? config.machineType).Trim();
        if (!LauncherLogic.AllowedG2Types.Contains(mt))
            throw new ArgumentException("仅支持切换单卡 L4 规格：g2-standard-4 / 8 / 12 / 16");
        string pm = LauncherLogic.NormalizeModel(targetModel);

        PushState("busy", "正在校验实例状态…", "准备更新规格/计费模式，保留全部磁盘与数据。", true, 1, 20);
        var v = Describe();
        if (v.State != "TERMINATED")
        {
            PushState(tunnelConnected ? "connected" : "running", "请先停止虚拟机", "必须关机后才能切换机型规格或计费模式。", false, 0, 0);
            SendToUi(new Dictionary<string, object> { { "type", "showInfoModal" }, { "tone", "amber" }, { "title", "需要关机后才能切换配置" }, { "desc", "Google Cloud 限制必须在已停止（TERMINATED）状态下切换机型规格或 Spot/按需模式。" } });
            return;
        }

        if (!String.Equals(mt, v.MachineType, StringComparison.OrdinalIgnoreCase))
        {
            PushState("busy", "正在切换机型规格…", v.MachineType + " → " + mt + "（保留全部磁盘）。", true, 1, 45);
            Gcloud(LauncherLogic.BuildSetMachineTypeArgs(config, mt), 60000);
            config.machineType = mt;
            config.hourlyCostUsd = LauncherLogic.EstimateHourlyUsd(mt, config.provisioningModel, config.hourlyCostUsd);
            PersistConfigSilently();
            AddLog("ok", "已切换机型规格：" + v.MachineType + " → " + mt);
        }

        if (!String.Equals(pm, LauncherLogic.NormalizeModel(v.ProvisioningModel), StringComparison.OrdinalIgnoreCase))
        {
            PushState("busy", "正在切换计费模式…", v.ProvisioningModel + " → " + pm + "（保留原有停机保护）。", true, 1, 70);
            SetInstanceScheduling(config.zone, pm, v.MaxRunSeconds);
            config.provisioningModel = pm;
            config.hourlyCostUsd = LauncherLogic.EstimateHourlyUsd(config.machineType, pm, config.hourlyCostUsd);
            PersistConfigSilently();
            AddLog("ok", "已切换计费模式：" + v.ProvisioningModel + " → " + pm);
        }

        config.machineType = mt;
        config.provisioningModel = pm;
        config.hourlyCostUsd = LauncherLogic.EstimateHourlyUsd(mt, pm, config.hourlyCostUsd);
        PersistConfigSilently();
        Describe();

        if (startAfter) { StartVm(null); return; }
        PushState("stopped", "云服务器已停止", "已更新为 " + config.machineType + " · " + config.provisioningModel + "（预计 $" + config.hourlyCostUsd.ToString("0.00") + "/h）。", false, 0, 0);
        SendToUi(new Dictionary<string, object> { { "type", "toast" }, { "message", "已切换为 " + config.machineType + " · " + config.provisioningModel } });
    }

    void MigrateZone(string targetZone, bool autoPick)
    {
        PushState("busy", "1/3 检查迁移前提…", "确认原实例已关机，不会丢失磁盘数据。", true, 1, 10);
        var v = Describe();
        if (v.State != "TERMINATED")
        {
            PushState(tunnelConnected ? "connected" : "running", "请先停止虚拟机", "无损换区前必须确保实例处于已关机状态。", false, 0, 0);
            SendToUi(new Dictionary<string, object> { { "type", "showInfoModal" }, { "tone", "amber" }, { "title", "需要关机后才能换区" }, { "desc", "为确保磁盘数据完整，请先点击「停止虚拟机」，再执行无损换区。" } });
            return;
        }

        string oldZone = config.zone;
        string region = LauncherLogic.ExtractRegion(oldZone);
        List<string> candidates = (autoPick || String.IsNullOrWhiteSpace(targetZone))
            ? QueryCandidateZones(oldZone, v.MachineType, false)
            : new List<string> { targetZone.Trim() };

        candidates = candidates.Where(z => !String.Equals(z, oldZone, StringComparison.OrdinalIgnoreCase)).ToList();
        if (candidates.Count == 0)
            throw new InvalidOperationException("同区域 " + region + " 未找到其他支持 " + v.MachineType + " 的可用区。");

        string imgName = "tmp-move-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
        bool imgCreated = false;
        string chosenZone = null;

        try
        {
            AddLog("info", "开始无损换区：" + oldZone + " → 候选 [" + String.Join(", ", candidates) + "]");
            PushState("busy", "1/3 正在制作临时镜像…", "备份磁盘与 SSH 配置（约 1–3 分钟），请勿关闭窗口。", true, 1, 25);
            Gcloud("compute machine-images create " + imgName + " --project=" + config.projectId + " --source-instance=" + config.instanceName + " --source-instance-zone=" + oldZone + " --storage-location=" + region + " --quiet", 600000);
            imgCreated = true;
            AddLog("ok", "临时机器镜像已创建：" + imgName);

            for (int i = 0; i < candidates.Count; i++)
            {
                string tz = candidates[i];
                int pct = 45 + (int)Math.Round(((i + 1) / (double)candidates.Count) * 30.0);
                PushState("busy", "2/3 尝试在新可用区创建…", "正在尝试 " + tz + "（" + (i + 1) + "/" + candidates.Count + "），原实例仍安全保留。", true, 2, pct);
                try
                {
                    Gcloud(LauncherLogic.BuildCreateFromMachineImageArgs(config, tz, imgName, v.MachineType, v.ProvisioningModel, v.MaxRunSeconds), 300000);
                    chosenZone = tz;
                    AddLog("ok", "已在新可用区成功创建实例：" + tz);
                    break;
                }
                catch (Exception ex)
                {
                    if (LauncherLogic.IsStockoutError(ex.Message)) { AddLog("warn", "可用区 " + tz + " 也缺货，继续尝试下一个…"); continue; }
                    throw;
                }
            }

            if (chosenZone == null)
                throw new StockoutException("同区域所有候选可用区均暂时缺货（" + String.Join(", ", candidates) + "）。原实例已完好保留在 " + oldZone + "。");

            PushState("busy", "3/3 等待新实例就绪并清理旧盘…", "确认 " + chosenZone + " 已进入 RUNNING 后才释放旧区实例。", true, 3, 82);
            VmInfo newVm = null;
            var until = DateTime.UtcNow.AddSeconds(120);
            do
            {
                newVm = Describe(chosenZone, false);
                if (newVm.State == "RUNNING" && newVm.IP != null) break;
                Thread.Sleep(3000);
            } while (DateTime.UtcNow < until);

            if (newVm == null || newVm.State != "RUNNING" || newVm.IP == null)
                throw new InvalidOperationException("新可用区实例已创建但尚未取得 IP，已暂缓删除旧区实例以防数据丢失。请前往控制台确认。");

            try
            {
                Gcloud("compute instances delete " + config.instanceName + LauncherLogic.CommonArgs(config, oldZone), 180000);
                AddLog("ok", "已清理旧可用区原实例：" + oldZone);
            }
            catch (Exception delEx) { AddLog("warn", "新实例已就绪，但自动删除旧区实例失败，请手动检查 " + oldZone + "：" + LauncherLogic.TrimLog(delEx.Message)); }

            config.zone = chosenZone;
            config.machineType = v.MachineType;
            config.provisioningModel = LauncherLogic.NormalizeModel(v.ProvisioningModel);
            PersistConfigSilently();
            maxRunSeconds = v.MaxRunSeconds;
            runningSinceMs = newVm.LastStartUtc.HasValue ? LauncherLogic.ToUnixMs(newVm.LastStartUtc.Value) : LauncherLogic.ToUnixMs(DateTime.UtcNow);
            mayBeRunning = true;

            ConnectTunnelAndOpen(newVm.IP);
        }
        finally
        {
            if (imgCreated)
            {
                try
                {
                    Gcloud("compute machine-images delete " + imgName + " --project=" + config.projectId + " --quiet", 180000);
                    AddLog("ok", "已自动删除临时镜像：" + imgName);
                }
                catch (Exception imgEx) { AddLog("warn", "清理临时镜像失败（请手动删除以避免存储费）：" + imgName + " - " + LauncherLogic.TrimLog(imgEx.Message)); }
            }
        }
    }

    void StartVm(int? desiredHours)
    {
        if (String.IsNullOrWhiteSpace(config.sshKeyPath) || !File.Exists(config.sshKeyPath) ||
            String.IsNullOrWhiteSpace(config.knownHostsPath) || !File.Exists(config.knownHostsPath))
            throw new InvalidOperationException("请在「设置」页指定有效的 SSH 私钥与 known_hosts 文件路径。");

        PushState("busy", "1/3 检查虚拟机…", "确认现有云端实例状态，不创建新资源。", true, 1, 18);
        var v = Describe();
        if (v.State == "TERMINATED")
        {
            if (desiredHours.HasValue && desiredHours.Value * 3600 != v.MaxRunSeconds)
            {
                PushState("busy", "1/3 正在调整自动关机时长…", "设置本轮最长运行：" + FormatDurationLabel(desiredHours.Value * 3600) + "。", true, 1, 26);
                SetInstanceScheduling(config.zone, v.ProvisioningModel, desiredHours.Value * 3600);
                maxRunSeconds = desiredHours.Value * 3600;
                AddLog("ok", "已更新开机时长限制为：" + FormatDurationLabel(maxRunSeconds));
            }
            mayBeRunning = true;
            runningSinceMs = LauncherLogic.ToUnixMs(DateTime.UtcNow);
            AddLog("info", "正在启动 " + config.instanceName + "（" + config.zone + " · " + config.machineType + " · " + config.provisioningModel + "）…");
            PushState("busy", "1/3 正在开机…", "等待 Google Cloud 分配 GPU 实例，约需 30–60 秒。", true, 1, 36);
            try
            {
                Gcloud("compute instances start " + config.instanceName + LauncherLogic.CommonArgs(config), 300000);
            }
            catch (Exception ex)
            {
                mayBeRunning = false;
                runningSinceMs = null;
                if (LauncherLogic.IsStockoutError(ex.Message)) throw new StockoutException(ex.Message);
                throw;
            }
        }
        else if (v.State != "RUNNING" && v.State != "PROVISIONING" && v.State != "STAGING")
            throw new InvalidOperationException("当前状态为 " + v.State + "，请稍后再试。");

        PushState("busy", "2/3 获取动态 IP…", "正在等待虚拟机网络与 SSH 就绪。", true, 2, 62);
        var until = DateTime.UtcNow.AddSeconds(100);
        do
        {
            v = Describe();
            if (v.State == "RUNNING" && v.IP != null) break;
            Thread.Sleep(3000);
        } while (DateTime.UtcNow < until);

        if (v.State != "RUNNING" || v.IP == null)
            throw new InvalidOperationException("虚拟机尚未获得可用 IP，请点「刷新」或「停止虚拟机」。");

        ConnectTunnelAndOpen(v.IP);
    }

    void ConnectTunnelAndOpen(string ip)
    {
        var readyStats = LauncherLogic.FetchSystemStatsSync(config.UiUrl, 1600);
        if (readyStats.Connected) { FinishStarted(readyStats); return; }
        if (LauncherLogic.PortInUse(config.localPort))
            throw new InvalidOperationException("本机 " + config.localPort + " 端口被占用，请先关闭旧窗口或旧 SSH 连接。");

        PushState("busy", "3/3 建立私有隧道…", "加密通道已发起，正在等待 ComfyUI 服务响应。", true, 3, 84);
        var until = DateTime.UtcNow.AddSeconds(120);
        do
        {
            if (!IsTunnelAlive()) { StartTunnel(ip); Thread.Sleep(1800); }
            var st = LauncherLogic.FetchSystemStatsSync(config.UiUrl, 1800);
            if (st.Connected) { FinishStarted(st); return; }
            Thread.Sleep(2000);
        } while (DateTime.UtcNow < until);

        StopTunnelSafe();
        string err; lock (sshError) { err = LauncherLogic.TrimLog(sshError.ToString()); }
        throw new InvalidOperationException("连接超时，实例可能仍在运行。" + (err.Length > 0 ? " SSH: " + err : ""));
    }

    void FinishStarted(SystemStatsInfo stats)
    {
        mayBeRunning = true;
        tunnelConnected = true;
        if (!runningSinceMs.HasValue) runningSinceMs = LauncherLogic.ToUnixMs(DateTime.UtcNow);
        PushState("connected", "ComfyUI 已就绪", "浏览器已打开 · 用完记得回来点「停止虚拟机」。", false, 0, 100);
        SendToUi(new Dictionary<string, object>
        {
            { "type", "stats" },
            { "connected", true },
            { "gpuName", stats.GpuName ?? config.gpuLabel },
            { "vramTotalGb", Math.Round(stats.VramTotalGb, 2) },
            { "vramUsedGb", Math.Round(stats.VramUsedGb, 2) },
            { "ramTotalGb", Math.Round(stats.RamTotalGb, 2) },
            { "ramUsedGb", Math.Round(stats.RamUsedGb, 2) }
        });
        AddLog("ok", "私有 SSH 隧道已就绪，正在打开浏览器。");
        LaunchUrl(config.UiUrl);
    }

    void StopVm(bool exitAfter)
    {
        PushState("busy", "正在停止虚拟机…", "等待 Google Cloud 确认关机（TERMINATED），请稍候。", true, 0, 55);
        AddLog("info", "正在请求停止实例 " + config.instanceName + "（" + config.zone + "）…");
        var v = Describe();
        if (v.State != "TERMINATED")
            Gcloud("compute instances stop " + config.instanceName + LauncherLogic.CommonArgs(config), 300000);
        v = Describe();
        if (v.State != "TERMINATED")
            throw new InvalidOperationException("停止尚未确认，当前状态为 " + v.State + "，请点「刷新」。");

        StopTunnelSafe();
        mayBeRunning = false;
        tunnelConnected = false;
        runningSinceMs = null;
        PushState("stopped", "云服务器已停止", "已确认关机，不再产生 GPU/CPU 计算费用。", false, 0, 0);
        AddLog("ok", "Google Cloud 已确认实例 TERMINATED。");

        if (exitAfter)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(StartSmoothExit)); } catch { }
        }
    }
}
