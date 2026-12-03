using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Collections.ObjectModel;
using System.Text.Json;

namespace ClaudeSplit;

public partial class MainWindow : Window
{
    private Profile saved = Profile.Initial;
    private readonly ObservableCollection<string> apps = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    public MainWindow() {
        InitializeComponent();
        try {
            if (File.Exists(Profile.UserFile)) saved = Profile.Read(Profile.UserFile);
            else Profile.Write(Profile.UserFile, JsonSerializer.Serialize(saved, Profile.Json), true);
        } catch (Exception e) { Feedback.Text = "Ошибка чтения профиля: " + e.Message; }
        foreach (var app in saved.Apps) apps.Add(app);
        AppsList.ItemsSource = apps;
        ServerBox.Text = saved.Server;
        DomainBox.Text = string.Join(Environment.NewLine, saved.Domains);
        Refresh();
        timer.Tick += (_, _) => Refresh();
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }
    private void Refresh() {
        Toggle.Content = saved.Enabled ? "Выключить VPN" : "Включить VPN";
        try {
            var status = JsonSerializer.Deserialize<EngineStatus>(File.ReadAllText(Engine.StatusFile));
            if (status == null || DateTimeOffset.UtcNow - status.Time > TimeSpan.FromSeconds(12))
                State.Text = "Нет связи со службой · защита не подтверждена";
            else if (status.Revision is null) State.Text = status.Message;
            else State.Text = status.Revision == saved.Revision ? status.Message : "Ожидаю применения профиля…";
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
                if (path != null && !apps.Contains(path)) apps.Add(path);
            }
        } catch (Exception e) { Feedback.Text = e.Message; }
    }
    private void RemoveApp(object? sender, RoutedEventArgs args) {
        if (AppsList.SelectedItem is string path) apps.Remove(path);
    }
    private void SaveClick(object? sender, RoutedEventArgs args) => Save(saved.Enabled);
    private void ToggleClick(object? sender, RoutedEventArgs args) => Save(!saved.Enabled);
    private void Save(bool enabled) {
        try {
            var updated = new Profile(enabled, ServerBox.Text?.Trim() ?? "", apps.ToArray(),
                (DomainBox.Text ?? "").Split(['\n','\r',',',';'], StringSplitOptions.TrimEntries |
                StringSplitOptions.RemoveEmptyEntries)).Validate();
            Profile.Write(Profile.UserFile, JsonSerializer.Serialize(updated, Profile.Json), true);
            saved = updated;
            DomainBox.Text = string.Join(Environment.NewLine, saved.Domains);
            Feedback.Text = "Профиль сохранён";
            Refresh();
        } catch (Exception e) { Feedback.Text = e.Message; }
    }
}
