using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using System.IO.Compression;
using System.Text.Json;

namespace ClaudeSplit;

public partial class MainWindow
{
    private Catalog catalog = new([],[]);
    private bool busy;
    private static string MotionFile => Path.Combine(Profile.Folder,"reduce-motion");

    private void InitFeatures() {
        try { catalog=Catalog.Load(); } catch (Exception) { NodesStatus.Text="Не удалось открыть локальный каталог."; }
        Tiles.Attach(this);
        KeyDown+=(_,e)=>{
            if(e.Key==Avalonia.Input.Key.F5) InspectGuard(null,new RoutedEventArgs());
            if(e.KeyModifiers==(Avalonia.Input.KeyModifiers.Control|Avalonia.Input.KeyModifiers.Shift)
                &&e.Key==Avalonia.Input.Key.V&&Toggle.IsVisible) ToggleClick(null,new RoutedEventArgs());
            if(e.KeyModifiers==Avalonia.Input.KeyModifiers.Control && e.Key is >= Avalonia.Input.Key.D1 and <= Avalonia.Input.Key.D4) {
                Pages.SelectedIndex=e.Key switch {
                    Avalonia.Input.Key.D1=>0,Avalonia.Input.Key.D2=>4,Avalonia.Input.Key.D3=>5,_=>3
                };
                e.Handled=true;
            }
        };
        ReduceMotion.IsChecked=File.Exists(MotionFile);
        Tiles.SetAnimation(ReduceMotion.IsChecked!=true);
        MediaMode.IsChecked=saved.MediaThroughVpn;
        CliProxy.IsChecked=saved.CliProxy;
        MediaMode.IsCheckedChanged+=(_,_)=>UpdateDraft();
        CliProxy.IsCheckedChanged+=(_,_)=>UpdateDraft();
        ReloadNodes();
        ReloadZapret();
        if(!File.Exists(Path.Combine(Profile.Folder,"wizard-complete"))) Wizard.IsVisible=true;
    }
    private void ReloadNodes() {
        var selected=NodeList.SelectedItem as Node;
        NodeList.ItemsSource=catalog.Nodes.OrderBy(n=>n.Group!="Вручную").ThenBy(n=>n.Group).ToArray();
        NodeList.SelectedItem=catalog.Nodes.FirstOrDefault(n=>n.Address==(selected?.Address??saved.Server));
        SubscriptionList.ItemsSource=catalog.Subscriptions.Select(s=>s.Name).ToArray();
        if(SubscriptionList.ItemCount>0) SubscriptionList.SelectedIndex=0;
    }
    private async Task WithNodes(Func<Task> action) {
        if(busy) return;
        busy=true;
        NodesStatus.Text="Выполняется…";
        try { await action(); }
        catch(HttpRequestException) { NodesStatus.Text="Не удалось получить ответ от сервера подписки."; }
        catch(TaskCanceledException) { NodesStatus.Text="Истекло время ожидания."; }
        catch(FormatException e) { NodesStatus.Text=e.Message; }
        catch(Exception) { NodesStatus.Text="Операция не завершена. Проверьте адрес и доступ к файлам приложения."; }
        finally { busy=false; }
    }
    private async void AddConnection(object? sender,RoutedEventArgs e) => await WithNodes(async ()=>{
        var address=ConnectionInput.Text?.Trim()??"";
        if(!Uri.TryCreate(address,UriKind.Absolute,out var uri)) throw new FormatException("Введите полную ссылку.");
        if(uri.Scheme=="https" || (uri.Scheme=="http" && uri.AbsolutePath!="/")) {
            var sub=new Subscription(catalog.UniqueName(ConnectionName.Text?.Trim() is {Length:>0} n ? n : uri.Host),address);
            var nodes=await Catalog.Fetch(sub);
            catalog.Subscriptions.Add(sub);
            catalog.Nodes.AddRange(nodes);
            NodesStatus.Text=$"{nodes.Length} узлов добавлено.";
        } else {
            catalog.Nodes.Add(Catalog.Parse(address,"Вручную",ConnectionName.Text?.Trim()));
            NodesStatus.Text="Сервер добавлен.";
        }
        catalog.Save();
        ConnectionInput.Text="";
        ConnectionName.Text="";
        ReloadNodes();
    });
    private void UseNode(object? sender,RoutedEventArgs e) {
        if(NodeList.SelectedItem is not Node node) { NodesStatus.Text="Выберите узел."; return; }
        Save(saved with {Server=node.Address},false);
        ServerBox.Text=saved.Server;
        NodesStatus.Text=$"Выбран {node.Name}.";
    }
    private void DeleteConnection(object? sender,RoutedEventArgs e) {
        if(NodeList.SelectedItem is not Node {Group:"Вручную"} node) { NodesStatus.Text="Удалить отдельно можно ручной сервер."; return; }
        catalog.Nodes.Remove(node);
        catalog.Save();
        ReloadNodes();
        NodesStatus.Text="Сервер удалён из списка.";
    }
    private void DeleteSubscription(object? sender,RoutedEventArgs e) {
        if(SubscriptionList.SelectedItem is not string name) return;
        catalog.Subscriptions.RemoveAll(s=>s.Name==name);
        catalog.Nodes.RemoveAll(n=>n.Group==name);
        catalog.Save();
        ReloadNodes();
        NodesStatus.Text="Подписка удалена.";
    }
    private async void RefreshSubscriptions(object? sender,RoutedEventArgs e) => await WithNodes(async ()=>{
        if(SubscriptionList.SelectedItem is not string name) { NodesStatus.Text="Выберите подписку."; return; }
        var sub=catalog.Subscriptions.First(s=>s.Name==name);
        var nodes=await Catalog.Fetch(sub);
        catalog.Nodes.RemoveAll(n=>n.Group==name);
        catalog.Nodes.AddRange(nodes);
        catalog.Save();
        ReloadNodes();
        NodesStatus.Text=$"Получено {nodes.Length} узлов.";
    });
    private async void PingNode(object? sender,RoutedEventArgs e) => await WithNodes(async ()=>{
        if(NodeList.SelectedItem is not Node node) { NodesStatus.Text="Выберите узел."; return; }
        try { NodesStatus.Text=$"{node.Name} · TCP {await Catalog.Ping(node)} мс"; }
        catch(System.Net.Sockets.SocketException) { NodesStatus.Text="TCP-порт недоступен."; }
    });
    private async void ImportManta(object? sender,RoutedEventArgs e) => await WithNodes(async ()=>{
        var count=catalog.ImportManta();
        var total=await Migration.ImportCached(catalog);
        ReloadNodes();
        NodesStatus.Text=$"Новых подписок Manta Ray: {count}. Доступных локальных узлов: {total}.";
    });
    private async void ImportLegacy(object? sender,RoutedEventArgs e) => await WithNodes(async ()=>{
        var files=await StorageProvider.OpenFilePickerAsync(new() {Title="Выберите прежний proxy/config.json",
            FileTypeFilter=[new("JSON"){Patterns=["*.json"]}]});
        if(files.FirstOrDefault()?.TryGetLocalPath() is not string file) { NodesStatus.Text="Импорт отменён."; return; }
        var imported=await Migration.Import(file,saved,catalog);
        Save(imported,true);
        ClaudeGuard.IsChecked=saved.ProtectClaude;
        CliProxy.IsChecked=saved.CliProxy;
        MediaMode.IsChecked=saved.MediaThroughVpn;
        ReloadNodes();
        NodesStatus.Text="Профиль перенесён. Резервная копия зашифрована.";
    });
    private void MotionChanged(object? sender,RoutedEventArgs e) {
        if(ReduceMotion.IsChecked==true) Profile.Write(MotionFile,"1",true);
        else File.Delete(MotionFile);
        Tiles.SetAnimation(ReduceMotion.IsChecked!=true);
    }
    private static readonly string[] Steps = [
        "На этом компьютере служба запускает локальный прокси и управляет защитой. Windows запросит права при установке.",
        "Добавьте подписку или SOCKS5, HTTP либо VLESS во вкладке VPN. Выберите узел и проверьте TCP.",
        "Закройте Claude перед включением защиты. Затем установите службу в верхней панели."
    ];
    private int step;
    private void NextStep(object? sender,RoutedEventArgs e) {
        if(++step>=Steps.Length) { Profile.Write(Path.Combine(Profile.Folder,"wizard-complete"),"1",true); Wizard.IsVisible=false; return; }
        WizardTitle.Text=$"Настройка · {step+1} из 3";
        WizardText.Text=Steps[step];
        if(step==2) WizardNext.Content="Готово";
    }
    private void ReloadZapret() {
        var old=ZapPreset.SelectedItem as string;
        var options=ZapretRelease.Presets();
        ZapPreset.ItemsSource=options;
        var chosen=old??(File.Exists(Path.Combine(Profile.Folder,"preset.txt"))?File.ReadAllText(Path.Combine(Profile.Folder,"preset.txt")):null);
        ZapPreset.SelectedItem=options.FirstOrDefault(x=>x==chosen)??options.FirstOrDefault(x=>x=="general (ALT).bat")??options.FirstOrDefault();
    }
    private async void UpdateZapret(object? sender,RoutedEventArgs e) {
        UpdateZap.IsEnabled=false;
        try { ZapDetails.Text="Загрузка Flowseal…"; ZapDetails.Text=$"Установлен пакет Flowseal {await ZapretRelease.Download()}"; ReloadZapret(); }
        catch(Exception) { ZapDetails.Text="Не удалось обновить Flowseal. Проверьте доступ к GitHub и остановите запущенный пресет."; }
        finally {UpdateZap.IsEnabled=true;}
    }
    private async void CheckZapret(object? sender,RoutedEventArgs e) {
        ZapDetails.Text="Проверяю YouTube и Discord…";
        ZapDetails.Text=await ZapretRelease.Check();
    }
    private async void Diagnostics(object? sender,RoutedEventArgs e) {
        var target=await StorageProvider.SaveFilePickerAsync(new() { SuggestedFileName="Tessera-diagnostics",
            DefaultExtension="zip",FileTypeChoices=[new("ZIP"){Patterns=["*.zip"]}] });
        if(target==null) return;
        await using var stream=await target.OpenWriteAsync();
        if(stream.CanSeek) stream.SetLength(0);
        using var zip=new ZipArchive(stream,ZipArchiveMode.Create,true);
        void Add(string name,string data) {
            using var writer=new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(data);
        }
        Add("versions.txt",$"{Environment.OSVersion}\n.NET {Environment.Version}\nsing-box 1.12.12\nFlowseal "+
            (File.Exists(Path.Combine(ZapretRelease.Root,"release.txt"))?File.ReadAllText(Path.Combine(ZapretRelease.Root,"release.txt")):"—"));
        Add("profile.json",JsonSerializer.Serialize(new {saved.Enabled,saved.ProtectClaude,saved.ProtectChat,
            saved.MediaThroughVpn,saved.CliProxy,Domains=saved.Domains.Length,Apps=saved.Apps.Length},Profile.Json));
        Add("status.txt",State.Text+"\n"+GuardResult.Text+"\n"+ZapStatus.Text);
        Feedback.Text="Диагностика сохранена.";
    }
    private async void UninstallClick(object? sender,RoutedEventArgs e) {
        if(!OperatingSystem.IsWindows()) return;
        var yes=new Button { Content="Удалить Tessera" };
        var no=new Button { Content="Отмена" };
        var dialog=new Window { Title="Удаление Tessera", Width=440,Height=160,CanResize=false,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Content=new StackPanel { Margin=new Avalonia.Thickness(16),Spacing=12,Children={
                new TextBlock { Text="Служба, правила защиты и локальные настройки будут удалены.",
                    TextWrapping=Avalonia.Media.TextWrapping.Wrap },
                new StackPanel { Orientation=Avalonia.Layout.Orientation.Horizontal,Spacing=10,Children={yes,no} }
            }}};
        yes.Click+=(_,_)=>dialog.Close(true);
        no.Click+=(_,_)=>dialog.Close(false);
        if(!await dialog.ShowDialog<bool>(this)) return;
        try {
            if(!OperatingSystem.IsWindows()) return;
            await Removal.RemoveAsync();
            if(Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime app)
                app.Shutdown();
        } catch(Exception ex) { Feedback.Text=ex.Message; }
    }
}
