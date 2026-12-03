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
            throw new FormatException("Нужна ссылка SOCKS5, HTTP или VLESS с портом.");
        var upstream = new Dictionary<string, object> {
            ["tag"] = "vpn", ["server"] = uri.IdnHost.Trim('[', ']'), ["server_port"] = uri.Port
        };
        if (uri.Scheme is "socks5" or "http") {
            upstream["type"] = uri.Scheme == "http" ? "http" : "socks";
            if (uri.Scheme == "socks5") upstream["version"] = "5";
            if (uri.UserInfo.Length > 0) {
                var auth = uri.UserInfo.Split(':', 2);
                upstream["username"] = Uri.UnescapeDataString(auth[0]);
                if (auth.Length == 2) upstream["password"] = Uri.UnescapeDataString(auth[1]);
            }
        } else if (uri.Scheme == "vless" && Guid.TryParse(uri.UserInfo, out var uuid)) {
            var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
            if (q["type"] is not (null or "" or "tcp" or "raw" or "ws") || q["headerType"] == "http" ||
                q["security"] is not (null or "" or "none" or "reality" or "tls") ||
                q["encryption"] is not (null or "" or "none"))
                throw new FormatException("Поддерживаются VLESS TCP, WS, TLS и Reality.");
            upstream["type"] = "vless";
            upstream["uuid"] = uuid;
            if (q["type"] == "ws") {
                var transport = new Dictionary<string,object> { ["type"]="ws", ["path"]=q["path"] ?? "/" };
                if (!string.IsNullOrEmpty(q["host"])) transport["headers"] = new Dictionary<string,string> { ["Host"]=q["host"]! };
                upstream["transport"] = transport;
            }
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
        } else throw new FormatException("Поддерживаются SOCKS5, HTTP и VLESS.");
        return upstream;
    }

    public static string Config(Profile profile,string secret,int port=10809,bool controller=true)
    {
        return JsonSerializer.Serialize(new {
            log = new { level = "warn" },
            dns = new { servers = new[] { new { type="udp", tag="resolver", server="1.1.1.1" } } },
            inbounds = new[] { new { type="mixed", tag="mixed", listen="127.0.0.1", listen_port=port, set_system_proxy=false } },
            outbounds = new[] { Upstream(profile.Server) },
            route = new { default_domain_resolver = "resolver", final = "vpn" },
            experimental = controller ? new { clash_api = new { external_controller="127.0.0.1:24763",secret } } : null
        }, Profile.Json);
    }
}