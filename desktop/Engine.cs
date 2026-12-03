using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Hosting;

namespace ClaudeSplit;

record EngineStatus(string Message, string? Revision, DateTimeOffset Time, int PacPort=18080, int ProxyPort=10809);
sealed class Engine : BackgroundService
{
    public static string Root => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tessera")
        : "/Library/Application Support/Tessera";
    public static string StatusFile => Path.Combine(Root, "status.json");
    private readonly string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly HttpClient api = new(new HttpClientHandler { UseProxy = false }) {
        BaseAddress = new Uri("http://127.0.0.1:24763/"), Timeout = TimeSpan.FromSeconds(4)
    };
    private Process? child;
    private int pacPort=18080, proxyPort=10809;

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        var profilePath = File.ReadAllText(Path.Combine(Root, "profile-path.txt")).Trim();
        var config = Path.Combine(Root, "private", "engine.json");
        var binary = Path.Combine(Root, OperatingSystem.IsWindows() ? "sing-box.exe" : "sing-box");
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        var guard = OperatingSystem.IsWindows() ? new WindowsGuard() : null;
        string? applied = null;
        string? pending = null;
        pacPort = Available(18080,18081);
        proxyPort = Available(10809,10810);
        var pac = PacServer.Serve(() => Profile.Read(profilePath),pacPort,proxyPort,token);
        try {
            while (!token.IsCancellationRequested) {
                try {
                    var profile = Profile.Read(profilePath);
                    if (OperatingSystem.IsWindows()) guard!.Sync(profile, profilePath);
                    if (pac.IsFaulted) throw new IOException("Порт PAC занят.");
                    if (!profile.Enabled) {
                        if (child is { HasExited: false }) { child.Kill(true); await child.WaitForExitAsync(token); }
                        child?.Dispose();
                        child = null;
                        pending = null;
                        Report("VPN выключен",profile.Revision);
                        await Task.Delay(2000,token);
                        continue;
                    }
                    if (child is null || child.HasExited || pending != profile.Revision) {
                        applied = null;
                        Profile.Write(config, Routing.Config(profile, secret, proxyPort), true);
                        using var check = Process.Start(new ProcessStartInfo(binary) {
                            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Root,
                            ArgumentList = { "check", "-c", config }
                        }) ?? throw new IOException();
                        await check.WaitForExitAsync(token);
                        if (check.ExitCode != 0) throw new FormatException();
                        if (child is { HasExited: false }) {
                            Report("Применяются новые правила", null);
                            child.Kill(true);
                            await child.WaitForExitAsync(token);
                        }
                        child?.Dispose();
                        var start = new ProcessStartInfo(binary) {
                            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Root,
                            ArgumentList = { "run", "-c", config }
                        };
                        child = Process.Start(start) ?? throw new IOException();
                        pending = profile.Revision;
                    }
                    using var ping = await api.GetAsync("version", token);
                    ping.EnsureSuccessStatusCode();
                    if (child.HasExited) throw new IOException();
                    File.Delete(config);
                    applied = pending;

                    Report(profile.Enabled ? "Правила маршрутизации применены" :
                        "Движок блокирует выбранные приложения и домены", applied);
                } catch (Exception ex) when (!token.IsCancellationRequested) {
                    Report(ex.Message == "Порт PAC занят." ? ex.Message : ex is FormatException ? "Профиль содержит ошибку" :
                        "Движок недоступен или не подтвердил правила", null);
                }
                await Task.Delay(2000, token);
            }
        } finally {
            if (child is { HasExited: false }) { child.Kill(true); await child.WaitForExitAsync(); }
            child?.Dispose();
            api.Dispose();
            File.Delete(config);
            Report("Служба остановлена", null);
        }
    }

    static int Available(int first,int backup) {
        using var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,first);
        try { listener.Start(); return first; }
        catch(System.Net.Sockets.SocketException) { return backup; }
    }

    void Report(string message, string? revision) => Profile.Write(StatusFile,
        JsonSerializer.Serialize(new EngineStatus(message, revision, DateTimeOffset.UtcNow,pacPort,proxyPort)));
}
