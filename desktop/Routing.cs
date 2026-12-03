using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ClaudeSplit;

internal static class Routing
{
    public static object Upstream(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Host.Length == 0 ||
            uri.Port is < 1 or > 65535 || uri.AbsolutePath is not ("" or "/"))
            throw new FormatException("Нужна ссылка SOCKS5 или VLESS с портом.");
        var upstream = new Dictionary<string, object> {
            ["tag"] = "vpn", ["server"] = uri.IdnHost.Trim('[', ']'), ["server_port"] = uri.Port
        };
        if (uri.Scheme == "socks5") {
            upstream["type"] = "socks";
            upstream["version"] = "5";
            if (uri.UserInfo.Length > 0) {
                var auth = uri.UserInfo.Split(':', 2);
                upstream["username"] = Uri.UnescapeDataString(auth[0]);
                if (auth.Length == 2) upstream["password"] = Uri.UnescapeDataString(auth[1]);
            }
        } else if (uri.Scheme == "vless" && Guid.TryParse(uri.UserInfo, out var uuid)) {
            var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
            if (q["type"] is not (null or "" or "tcp" or "raw") ||
                q["security"] is not (null or "" or "none" or "reality" or "tls") ||
                q["encryption"] is not (null or "" or "none"))
                throw new FormatException("Поддерживаются VLESS TCP, TLS и Reality.");
            upstream["type"] = "vless";
            upstream["uuid"] = uuid;
            if (!string.IsNullOrEmpty(q["flow"])) upstream["flow"] = q["flow"]!;
            if (q["security"] is "reality" or "tls") {
                var tls = new Dictionary<string, object> { ["enabled"] = true, ["server_name"] = q["sni"] ?? uri.Host };
                if (q["security"] == "reality") {
                    if (string.IsNullOrEmpty(q["pbk"])) throw new FormatException("В ссылке Reality отсутствует pbk.");
                    tls["reality"] = new { enabled = true, public_key = q["pbk"], short_id = q["sid"] ?? "" };
                    tls["utls"] = new { enabled = true, fingerprint = q["fp"] ?? "chrome" };
                }
                upstream["tls"] = tls;
            }
        } else throw new FormatException("Поддерживаются SOCKS5 и VLESS TCP.");
        return upstream;
    }

    public static string Config(Profile profile, string secret)
    {
        var rules = new List<object> {
            new { process_name = OperatingSystem.IsWindows() ? "xray.exe" : "xray", outbound = "direct" },
            new { action = "sniff" }, new { protocol = "dns", action = "hijack-dns" }
        };
        void Add(string key, string[] values) {
            if (values.Length == 0) return;
            var rule = new Dictionary<string, object> { [key] = values };
            if (profile.Enabled) rule["outbound"] = "vpn";
            else rule["action"] = "reject";
            rules.Add(rule);
        }
        // RE2 accepts escaped metacharacters, but not .NET's escaped spaces.
        string Pattern(string path) => (OperatingSystem.IsWindows() ? "(?i)^" : "^") +
            Regex.Replace(path, @"[\\.^$|?*+(){}\[\]]", m => "\\" + m.Value) +
            (OperatingSystem.IsWindows() ? "$" : "/");
        Add("process_path_regex", profile.Apps.Select(Pattern).ToArray());
        if (OperatingSystem.IsWindows()) Add("process_name", ["Claude.exe", "claude.exe"]);
        else Add("process_path_regex", [@"/Claude\.app/Contents/"]);
        if (OperatingSystem.IsWindows() && profile.ProtectChat) Add("process_name", ["ChatGPT.exe"]);
        Add("domain_suffix", profile.Domains);
        var dnsRules = new List<object>();
        if (profile.Domains.Length > 0)
            dnsRules.Add(new { domain_suffix = profile.Domains, query_type = new[] { "A", "AAAA" }, server = "mapped" });
        return JsonSerializer.Serialize(new {
            log = new { level = "warn" },
            dns = new { servers = new object[] {
                new { type = "udp", tag = "resolver", server = "1.1.1.1" },
                new { type = "fakeip", tag = "mapped", inet4_range = "198.18.0.0/15", inet6_range = "fc00::/18" }
            }, rules = dnsRules, final = "resolver" },
            inbounds = new[] { new { type = "tun", tag = "split", interface_name = OperatingSystem.IsWindows() ? "ClaudeSplitTun" : "", address = new[] { "172.28.113.1/30", "fdac:51a7::1/126" },
                auto_route = true, strict_route = true, stack = "mixed" } },
            outbounds = new object[] { Upstream(profile.Server), new { type = "direct", tag = "direct" } },
            route = new { auto_detect_interface = true, default_domain_resolver = "resolver", rules, final = "direct" },
            experimental = new { clash_api = new { external_controller = "127.0.0.1:24763", secret } }
        }, Profile.Json);
    }
}
