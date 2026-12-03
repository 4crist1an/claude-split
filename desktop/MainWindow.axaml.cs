using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Collections.ObjectModel;
using System.Text.Json;

namespace ClaudeSplit;

public sealed record AppEntry(string Path) { public string Name => System.IO.Path.GetFileNameWithoutExtension(Path); }

public partial class MainWindow : Window
{
    private Profile saved = Profile.Initial;
    private string? pacRevision;
    private readonly ObservableCollection<AppEntry> apps = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    public MainWindow() {
        InitializeComponent();
        try {
            if (File.Exists(Profile.UserFile)) saved = Profile.Read(Profile.UserFile);
            else { var previous = Path.Combine(Path.GetDirectoryName(Profile.Folder)!,"ClaudeSplitDesktop","profile.json"); if (File.Exists(previous)) saved = Profile.Read(previous); SecretStore.Save(saved); }
        } catch (Exception e) { Feedback.Text = "Ошибка чтения профиля: " + e.Message; }
        foreach (var app in saved.Apps) apps.Add(new(app));
        AppsList.ItemsSource = apps;
        ServerBox.Text = saved.Server;
        LoadDomains();
        Refresh();
        ProtectionNote.Text = OperatingSystem.IsMacOS()
            ? "На Mac блокировка действует, пока работает служба. При её перезапуске возможен прямой выход."
            : "Служба создаёт правила брандмауэра для обнаруженных файлов Claude и выбранных приложений.";
        DomainBox.TextChanged += (_, _) => UpdateDraft();
        ServerBox.TextChanged += (_, _) => UpdateDraft();
        apps.CollectionChanged += (_, _) => UpdateDraft();
        Lookup.TextChanged += (_, _) => UpdatePreview();
        UpdateDraft();
        foreach (var (box, _) in Presets()) box.IsCheckedChanged += (_, _) => UpdateDraft();
        Startup.IsVisible = ZapretTab.IsVisible = OperatingSystem.IsWindows();
        if (OperatingSystem.IsWindows()) {
            Startup.IsChecked = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)?.GetValue("Tessera") != null;
            Startup.IsEnabled = Installer.Registered || Installer.Packaged;
        }
        GuardOptions.IsVisible = OperatingSystem.IsWindows();
        ClaudeGuard.IsChecked = saved.ProtectClaude;
        ChatGuard.IsChecked = saved.ProtectChat;
        ClaudeGuard.IsCheckedChanged += (_,_) => UpdateDraft();
        ChatGuard.IsCheckedChanged += (_,_) => UpdateDraft();
        if (OperatingSystem.IsWindows()) InspectGuard(null,new RoutedEventArgs());
        UpdateDraft();
        timer.Tick += (_, _) => Refresh();
        timer.Start(); InitFeatures();
        Closed += (_, _) => timer.Stop();
    }
    private async void InstallClick(object? sender, RoutedEventArgs args) {
        InstallButton.IsEnabled = false;
        try {
            await Installer.InstallAsync();
            if (OperatingSystem.IsWindows()) Startup.IsChecked = true;
            Feedback.Text = "Служба установлена";
        } catch (Exception e) { Feedback.Text = e.Message; }
        finally { InstallButton.IsEnabled = true; Refresh(); }
    }

    private void Refresh() {
        if (OperatingSystem.IsWindows()) {
            Startup.IsEnabled = Installer.Registered || Installer.Packaged;
            bool running = false;
            foreach (var name in new[] { "winws", "winws2" })
                foreach (var process in System.Diagnostics.Process.GetProcessesByName(name)) { running = true; process.Dispose(); }
            ZapStatus.Text = running ? "Процесс zapret работает" : "Процесс zapret остановлен";
        }
        InstallButton.IsVisible = Installer.Packaged && !Installer.Registered;
        Toggle.IsVisible = !InstallButton.IsVisible;
        HealthDot.Fill = Avalonia.Media.Brush.Parse("#FF5C5C");
        ConnectionTitle.Text = "Состояние неизвестно";
        var server = new Uri(saved.Server);
        Endpoint.Text = $"{server.Scheme.ToUpperInvariant()}   ·   {server.Host}:{server.Port}";
        Toggle.Content = saved.Enabled ? "Выключить VPN" : "Включить VPN";
        if (OperatingSystem.IsWindows() && !saved.Enabled && pacRevision != saved.Revision) {
            try { PacServer.Apply(saved,false); pacRevision=saved.Revision; } catch (UnauthorizedAccessException) { }
        }
        if (InstallButton.IsVisible) {
            ConnectionTitle.Text = "Первый запуск";
            State.Text = "Установите сетевую службу, чтобы включить маршрутизацию.";
            return;
        }
        try {
            var status = JsonSerializer.Deserialize<EngineStatus>(File.ReadAllText(Engine.StatusFile));
            if (status == null || DateTimeOffset.UtcNow - status.Time > TimeSpan.FromSeconds(12))
                State.Text = "Нет связи со службой · защита не подтверждена";
            else if (status.Revision is null) State.Text = status.Message;
            else if (status.Revision != saved.Revision) {
                ConnectionTitle.Text = "Применение правил";
                State.Text = "Служба загружает сохранённый профиль";
            } else {
                HealthDot.Fill = Avalonia.Media.Brush.Parse(saved.Enabled ? "#46E39B" : "#FFC857");
                var pacKey=$"{saved.Revision}/{status.PacPort}/{status.ProxyPort}";
                if (OperatingSystem.IsWindows() && saved.Enabled && pacRevision!=pacKey) {
                    PacServer.Apply(saved,true,status.PacPort,status.ProxyPort); pacRevision=pacKey;
                }
                ConnectionTitle.Text = saved.Enabled ? "Маршрутизация через VPN" : "VPN выключен";
                State.Text = status.Message;
            }
        } catch (IOException) { State.Text = "Служба недоступна · защита не подтверждена"; }
          catch (Exception) { State.Text = "Не удалось прочитать состояние службы"; }
    }
    private async void PickApp(object? sender, RoutedEventArgs args) {
        try {
            var files = await StorageProvider.OpenFilePickerAsync(new() {
                Title = "Выберите приложение", AllowMultiple = true,
                FileTypeFilter = [ OperatingSystem.IsMacOS() ?
                    new("Приложения Mac") { AppleUniformTypeIdentifiers = ["com.apple.application-bundle"] } :
                    new("Программы Windows") { Patterns = ["*.exe"] } ]
            });
            foreach (var file in files) {
                var path = file.TryGetLocalPath()?.TrimEnd(Path.DirectorySeparatorChar);
                if (path != null && !apps.Contains(new AppEntry(path))) apps.Add(new(path));
            }
        } catch (Exception e) { Feedback.Text = e.Message; }
    }
    private void RemoveApp(object? sender, RoutedEventArgs args) {
        if (AppsList.SelectedItem is AppEntry entry) apps.Remove(entry);
    }
    private void AppSelectionChanged(object? sender, SelectionChangedEventArgs args) =>
        RemoveButton.IsEnabled = AppsList.SelectedItem is AppEntry;

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private (CheckBox Box,string[] Domains)[] Presets() => [
        (ClaudeSites, ["claude.ai","anthropic.com"]),
        (ChatSites, ["chatgpt.com","openai.com","oaistatic.com","oaiusercontent.com","chatgpt.livekit.cloud"]),
        (GeminiSites, ["gemini.google.com","generativelanguage.googleapis.com"])];

    private void LoadDomains() {
        var remaining = saved.Domains.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (box, domains) in Presets()) {
            box.IsChecked = domains.All(remaining.Contains);
            if (box.IsChecked == true) remaining.ExceptWith(domains);
        }
        DomainBox.Text = string.Join(Environment.NewLine,remaining);
    }

    private void StartupClick(object? sender, RoutedEventArgs args) {
        if (!OperatingSystem.IsWindows()) return;
        try {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            var executable = Installer.Registered ? Path.Combine(Engine.Root,"app","Tessera.exe") : Environment.ProcessPath;
            if (Startup.IsChecked == true) key.SetValue("Tessera", $"\"{executable}\" --tray");
            else key.DeleteValue("Tessera",false);
        } catch (Exception e) { Startup.IsChecked = Startup.IsChecked != true; Feedback.Text = e.Message; }
    }

    private async void ZapClick(object? sender, RoutedEventArgs args) {
        if (!OperatingSystem.IsWindows()) return;
        if(sender==StartZap && ZapPreset.SelectedItem is string preset) {
            try {
                if(new[]{"winws","winws2"}.Any(name=>{
                    var running=System.Diagnostics.Process.GetProcessesByName(name);
                    foreach(var process in running) process.Dispose();
                    return running.Length!=0;
                })) { ZapDetails.Text="Сначала остановите активный zapret."; return; }
                var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe")) {
                    WorkingDirectory=ZapretRelease.Root,UseShellExecute=true,Verb="runas",
                    ArgumentList={"/d","/c",preset}
                };
                using var starter=System.Diagnostics.Process.Start(start);
                Profile.Write(Path.Combine(Profile.Folder,"preset.txt"),preset,true);
                ZapDetails.Text="Команда запуска отправлена. Проверьте статус процесса и доступ.";
            } catch(Exception ex) { ZapDetails.Text=ex.Message; }
            return;
        }
        if(sender==StopZap && ZapPreset.SelectedItem is string) {
            try {
                using var helper=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) {
                    UseShellExecute=true,Verb="runas",ArgumentList={"--stop-flowseal",ZapretRelease.Root}
                })!;
                await helper.WaitForExitAsync();
                ZapDetails.Text=helper.ExitCode==0?"Команда остановки завершена.":"Не удалось остановить zapret.";
            } catch(Exception ex) { ZapDetails.Text=ex.Message; }
            return;
        }
        var task = sender == StartZap ? "ClaudeVPN-Zapret-Start" : "ClaudeVPN-Zapret-Stop";
        try {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory,"schtasks.exe")) {
                UseShellExecute=false, CreateNoWindow=true, ArgumentList={"/Run","/TN",task}
            })!;
            await process.WaitForExitAsync();
            Feedback.Text = process.ExitCode == 0 ? "Команда передана zapret" : $"Не удалось запустить задачу {task}";
        } catch (Exception e) { Feedback.Text=e.Message; }
    }

    private async void InspectGuard(object? sender, RoutedEventArgs args) {
        if (!OperatingSystem.IsWindows()) { GuardResult.Text = "Проверка доступна в Windows."; return; }
        GuardResult.Text = "Проверяю правила…";
        try {
            GuardResult.Text = await Task.Run(() => {
                if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
                dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2",true)!)!;
                int count = 0, chat = 0;
                foreach (dynamic rule in policy.Rules)
                    if (((string)rule.Name).StartsWith("TesseraGuard / ") && rule.Enabled && rule.Direction == 2 && rule.Action == 0) {
                        string file = Path.GetFileName((string?)rule.ApplicationName ?? "");
                        if (file.Contains("claude",StringComparison.OrdinalIgnoreCase)) count++;
                        if (file.Equals("ChatGPT.exe",StringComparison.OrdinalIgnoreCase)) chat++;
                    }
                int profiles = policy.CurrentProfileTypes;
                bool active = new[]{1,2,4}.Where(p => (profiles & p)!=0).All(p => (bool)policy.FirewallEnabled[p]);
                return $"Брандмауэр активных профилей: {(active ? "включён" : "выключен")}. Правил блокировки Claude: {count}, ChatGPT: {chat}. Это проверка настроек, без тестового соединения.";
            });
        } catch (Exception e) { GuardResult.Text=e.Message; }
    }

    private Profile Draft() => new(saved.Enabled, ServerBox.Text?.Trim() ?? "",
        apps.Select(a => a.Path).ToArray(), (DomainBox.Text ?? "").Split(
        ['\n','\r',',',';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Concat(Presets().Where(p => p.Box.IsChecked == true).SelectMany(p => p.Domains)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()) { ProtectClaude = ClaudeGuard.IsChecked == true, ProtectChat = ChatGuard.IsChecked == true, MediaThroughVpn = MediaMode.IsChecked == true, CliProxy = CliProxy.IsChecked == true };

    private void UpdateDraft() {
        var draft = Draft();
        SaveButton.IsEnabled = draft.MediaThroughVpn != saved.MediaThroughVpn || draft.CliProxy != saved.CliProxy || draft.ProtectClaude != saved.ProtectClaude || draft.ProtectChat != saved.ProtectChat || draft.Server != saved.Server || !draft.Domains.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(saved.Domains)
            || !draft.Apps.SequenceEqual(saved.Apps);
        Feedback.Text = SaveButton.IsEnabled ? "Есть несохранённые изменения" : "Изменения сохранены";
    }

    private void UpdatePreview() {
        var input = Lookup.Text?.Trim() ?? "";
        PreviewPanel.IsVisible = input.Length > 0;
        if (!PreviewPanel.IsVisible) return;
        try {
            if (Uri.TryCreate(input, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
                input = url.IdnHost;
            var host = Profile.Domain(input);
            var match = PacServer.Domains(saved).Where(d => host == d || host.EndsWith("." + d, StringComparison.Ordinal))
                .OrderByDescending(d => d.Length).FirstOrDefault();
            PreviewTitle.Text = match == null ? "Напрямую" : saved.Enabled ? "Через VPN" : "Блокировка при работающей службе";
            PreviewDetail.Text = match == null ? "Для этого домена нет отдельного правила." : $"Совпало правило для {match}";
        } catch (Exception e) when (e is FormatException or ArgumentException) {
            PreviewTitle.Text = "Проверьте адрес";
            PreviewDetail.Text = "Введите домен или полную ссылку HTTP(S).";
        }
    }

    private void SaveClick(object? sender, RoutedEventArgs args) => Save(Draft(), true);
    private void ToggleClick(object? sender, RoutedEventArgs args) => Save(saved with { Enabled = !saved.Enabled }, false);
    private void Save(Profile candidate, bool normalizeEditor) {
        try {
            var updated = candidate.Validate();
            SecretStore.Save(updated);
            saved = updated;
            if (normalizeEditor) LoadDomains();
            UpdateDraft();
            UpdatePreview();
            Refresh();
        } catch (Exception e) { Feedback.Text = e.Message; }
    }
}
