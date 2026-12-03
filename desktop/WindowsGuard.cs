using System.Net.NetworkInformation;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace ClaudeSplit;

// Persistent, per-program blocks on the currently visible non-tunnel interfaces.
// New interfaces and versioned Claude installation paths are reconciled periodically.
[SupportedOSPlatform("windows")]
internal sealed class WindowsGuard
{
    const string Prefix = "ClaudeSplit Desktop / ";
    private DateTime nextScan;
    private string? lastRevision;
    public void Sync(Profile profile, string profileFile)
    {
        if (nextScan > DateTime.UtcNow && lastRevision == profile.Revision) return;
        var interfaces = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.Name != "ClaudeSplitTun")
            .Select(n => n.Name).OrderBy(s => s).ToArray();
        if (interfaces.Length == 0) throw new IOException("Нет сетевых интерфейсов.");
        var apps = new HashSet<string>(profile.Apps.Where(path => {
            var name = Path.GetFileName(path);
            if (name.StartsWith("claude",StringComparison.OrdinalIgnoreCase)) return profile.ProtectClaude;
            if (name.Equals("ChatGPT.exe",StringComparison.OrdinalIgnoreCase)) return profile.ProtectChat;
            return true;
        }), StringComparer.OrdinalIgnoreCase);
        var local = Directory.GetParent(Path.GetDirectoryName(profileFile)!)!.FullName;
        var roots = new List<string> { Path.Combine(local, "AnthropicClaude"), Path.Combine(local, "Programs", "Claude") };
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        roots.Add(Path.Combine(programs, "Claude"));
        var packages = Path.Combine(programs, "WindowsApps");
        if (Directory.Exists(packages)) roots.AddRange(Directory.EnumerateDirectories(packages, "Claude_*"));
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 7,
            IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        if (profile.ProtectChat) {
            var chatRoots = new List<string> { Path.Combine(local,"Programs","ChatGPT") };
            if (Directory.Exists(packages))
                foreach (var pattern in new[]{"OpenAI.ChatGPT*","OpenAI.Codex_*"})
                    chatRoots.AddRange(Directory.EnumerateDirectories(packages,pattern));
            foreach (var root in chatRoots.Where(Directory.Exists))
                foreach (var exe in Directory.EnumerateFiles(root,"ChatGPT.exe",options)) apps.Add(exe);
        }
        if (profile.ProtectClaude)
        foreach (var root in roots.Where(Directory.Exists))
            foreach (var exe in Directory.EnumerateFiles(root, "*claude*.exe", options)) apps.Add(exe);

        dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true)!)!;
        dynamic rules = policy.Rules;
        var existing = new HashSet<string>();
        foreach (dynamic item in rules) {
            string name = item.Name;
            if (name.StartsWith(Prefix, StringComparison.Ordinal)) existing.Add(name);
        }
        foreach (var path in apps) {
            var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                path + "\n" + string.Join("\n", interfaces))));
            var name = Prefix + id;
            if (existing.Remove(name)) continue;
            dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", true)!)!;
            rule.Name = name;
            rule.ApplicationName = path;
            rule.Direction = 2; // NET_FW_RULE_DIR_OUT
            rule.Action = 0; // NET_FW_ACTION_BLOCK
            rule.Profiles = int.MaxValue;
            rule.Interfaces = interfaces.Cast<object>().ToArray();
            rule.Enabled = true;
            rules.Add(rule);
        }
        foreach (var obsolete in existing) rules.Remove(obsolete);
        lastRevision = profile.Revision;
        nextScan = DateTime.UtcNow.AddSeconds(15);
    }
}
