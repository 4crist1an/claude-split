using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

internal static class RoutingTest
{
    static TcpListener Listen() {
        var listener = new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        return listener;
    }
    static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;
    static Process Start(string exe, params string[] args) {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return Process.Start(info)!;
    }
    static async Task Check(string exe, params string[] args) {
        using var proc = Start(exe,args);
        await proc.WaitForExitAsync();
        if (proc.ExitCode != 0) throw new IOException("Проверка завершилась ошибкой.");
    }
    static async Task<TcpClient> Request(int port, string host) {
        var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback,port);
        await tcp.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"GET http://{host}/ HTTP/1.1\r\nHost: {host}\r\nConnection: close\r\n\r\n"));
        return tcp;
    }
    public static async Task Run(string desktop,string engine) {
        using var upstream = Listen();
        using var direct = Listen();
        var dir = Directory.CreateTempSubdirectory();
        try {
            var app = OperatingSystem.IsWindows() ? @"C:\Example\App With Spaces.exe" : "/Applications/App With Spaces.app";
            foreach (var enabled in new[] { true,false }) {
                var source = Path.Combine(dir.FullName,"profile.json");
                var config = Path.Combine(dir.FullName,"config.json");
                File.WriteAllText(source,JsonSerializer.Serialize(new { Enabled=enabled,Server=$"socks5://127.0.0.1:{Port(upstream)}",
                    Apps=new[]{app}, Domains=new[]{"Selected.Test","*.selected.test","пример.рф"} }));
                await Check(desktop,"--check-profile",source,config);
                await Check(engine,"check","-c",config);
                var json = JsonNode.Parse(File.ReadAllText(config))!.AsObject();
                var rules = json["route"]!["rules"]!.AsArray();
                var pattern = rules.First(r => r?["process_path_regex"] != null)!["process_path_regex"]![0]!.GetValue<string>();
                if (!Regex.IsMatch(OperatingSystem.IsWindows() ? app : app + "/Contents/MacOS/App",pattern) ||
                    Regex.IsMatch(app + ".old",pattern)) throw new IOException("Правило приложения.");
                var domains = rules.First(r => r?["domain_suffix"] != null)!["domain_suffix"]!.AsArray();
                if (domains.Count != 2 || !domains.Any(d => (string?)d == "xn--e1afmkfd.xn--p1ai")) throw new IOException("Правило IDN.");
                int port;
                using (var reserved = Listen()) port = Port(reserved);
                json["inbounds"] = new JsonArray(new JsonObject { ["type"]="mixed",["listen"]="127.0.0.1",["listen_port"]=port });
                json.Remove("experimental");
                json["dns"]!["servers"]![0]!["server"]="127.0.0.1";
                File.WriteAllText(config,json.ToJsonString());
                using var child = Start(engine,"run","-c",config);
                try {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    while (true) {
                        using var probe = new TcpClient();
                        try { await probe.ConnectAsync(IPAddress.Loopback,port,timeout.Token); break; }
                        catch (SocketException) { await Task.Delay(50,timeout.Token); }
                    }
                    using (var request = await Request(port,"127.0.0.1:" + Port(direct)))
                    using (var accepted = await direct.AcceptTcpClientAsync(timeout.Token)) { }
                    using var selected = await Request(port,"sub.selected.test");
                    if (enabled) {
                        using var connection = await upstream.AcceptTcpClientAsync(timeout.Token);
                        var first = new byte[1];
                        await connection.GetStream().ReadExactlyAsync(first,timeout.Token);
                        if (first[0] != 5) throw new IOException("Нет SOCKS5.");
                    } else {
                        using var reader = new StreamReader(selected.GetStream());
                        string response = "";
                        try { response = await reader.ReadToEndAsync(timeout.Token); }
                        catch (IOException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionReset }) { }
                        if (Regex.IsMatch(response,@"^HTTP/\S+ 2") || upstream.Pending() || direct.Pending())
                            throw new IOException("Заблокированный запрос вышел в сеть.");
                    }
                } finally { if (!child.HasExited) { child.Kill(); await child.WaitForExitAsync(); } }
            }
            Console.WriteLine("PASS: config, app path, IDN, suffix, SOCKS5, direct, reject.");
        } finally { dir.Delete(true); }
    }
}
