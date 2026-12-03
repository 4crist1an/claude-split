using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Controls;
using Avalonia.Platform;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ClaudeSplit;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--install-service", var profile]) {
            try { Installer.InstallService(profile).GetAwaiter().GetResult(); }
            catch (Exception e) { Console.Error.WriteLine(e.Message); Environment.ExitCode = 1; }
        } else if (args is ["--service"]) {
            var builder = Host.CreateApplicationBuilder();
            builder.Services.AddWindowsService(o => o.ServiceName = "ClaudeSplit");
            builder.Services.AddHostedService<Engine>();
            using var host = builder.Build();
            host.Run();
        } else if (args is ["--check-profile", var input, var output]) {
            Profile.Write(output, Routing.Config(Profile.Read(input), "offline-validation"), true);
        } else {
            AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
        }
    }
}

sealed class App : Application
{
    public override void Initialize() {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
    }
    public override void OnFrameworkInitializationCompleted() {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime) {
            lifetime.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            using var iconStream = AssetLoader.Open(new Uri("avares://ClaudeSplit/icon.png"));
            var icon = new WindowIcon(iconStream);
            var window = new MainWindow { Icon = icon };
            void Open() { window.Show(); window.WindowState = WindowState.Normal; window.Activate(); }
            var open = new NativeMenuItem("Открыть Claude Split");
            open.Click += (_, _) => Open();
            var quit = new NativeMenuItem("Выйти из интерфейса");
            bool exiting = false;
            quit.Click += (_, _) => { exiting = true; lifetime.Shutdown(); };
            window.Closing += (_, e) => {
                if (!exiting && e.CloseReason == WindowCloseReason.WindowClosing) {
                    e.Cancel = true;
                    window.Hide();
                }
            };
            var tray = new TrayIcon { Icon = icon, ToolTipText = "Claude Split",
                Menu = new NativeMenu { Items = { open, quit } }, IsVisible = true };
            tray.Clicked += (_, _) => Open();
            TrayIcon.SetIcons(this, new TrayIcons { tray });
            if (lifetime.Args?.Contains("--tray") != true) lifetime.MainWindow = window;
            lifetime.Exit += (_, _) => tray.Dispose();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
