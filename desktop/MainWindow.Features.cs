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
        SelectPage(0);
        SelectSettings(SettingsNetwork,new RoutedEventArgs());
        if(File.Exists(AccentFile) && int.TryParse(File.ReadAllText(AccentFile),out int index) && index>=0 && index<Accents.Length)
            AccentPicker.SelectedIndex=index;
        else AccentPicker.SelectedIndex=0;
        appearanceLoaded=true;
        KeyDown+=(_,e)=>{
            if(e.Key==Avalonia.Input.Key.F5) InspectGuard(null,new RoutedEventArgs());
            if(e.KeyModifiers==(Avalonia.Input.KeyModifiers.Control|Avalonia.Input.KeyModifiers.Shift)
                &&e.Key==Avalonia.Input.Key.V&&Toggle.IsVisible) ToggleClick(null,new RoutedEventArgs());
            if(e.KeyModifiers==Avalonia.Input.KeyModifiers.Control && e.Key is >= Avalonia.Input.Key.D1 and <= Avalonia.Input.Key.D4) {
                SelectPage(e.Key switch {
                    Avalonia.Input.Key.D1=>0,Avalonia.Input.Key.D2=>4,Avalonia.Input.Key.D3=>5,_=>3
                });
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
        Wizard.IsVisible=!Installer.Registered && !File.Exists(Path.Combine(Profile.Folder,"wizard-complete"));
    }
    private readonly Dictionary<string,string> latencies = new(StringComparer.Ordinal);
    private ConnectionRow[] connectionRows = [];
    private IEnumerable<ConnectionRow> ServerRows => connectionRows.SelectMany(group => group.Children ?? []);

    private void ReloadNodes() {
        var selected=NodeList.SelectedItem as ConnectionRow;
        ConnectionRow Row(Node node) {
            var row=new ConnectionRow(node.Name,node);
            if(latencies.TryGetValue(node.Address,out var ping)) row.Latency=ping;
            return row;
        }
        var groups=new List<ConnectionRow>();
        foreach(var sub in catalog.Subscriptions) {
            var rows=catalog.Nodes.Where(n=>n.Group==sub.Name && !Catalog.IsNotice(n.Name)).Select(Row).ToArray();
            groups.Add(new ConnectionRow(sub.Name,subscription:sub,children:rows));
        }
        var manual=catalog.Nodes.Where(n=>catalog.Subscriptions.All(s=>s.Name!=n.Group) && !Catalog.IsNotice(n.Name))
            .DistinctBy(n=>n.Address).ToArray();
        foreach(var group in manual.GroupBy(n=>n.Group!="Вручную" && new Uri(n.Address).Scheme=="vless" ? "Перенесённые серверы" : new Uri(n.Address).Scheme=="vless" ? "Ручные VLESS" : "Прокси"))
            groups.Add(new ConnectionRow(group.Key,children:group.Select(Row).ToArray()));
        connectionRows=groups.ToArray();
        NodeList.ItemsSource=connectionRows;
        NodeList.SelectedItem=selected?.Subscription is { } subSelected
            ? connectionRows.FirstOrDefault(row=>row.Subscription==subSelected)
            : ServerRows.FirstOrDefault(row=>row.Node?.Address==(selected?.Node?.Address??saved.Server));
        ConnectionSelection(null,null);
    }

    private void ConnectionSelection(object? sender, SelectionChangedEventArgs? e) {
        var row=NodeList.SelectedItem as ConnectionRow;
        ChooseNode.IsVisible=row?.IsNode==true;
        RemoveNode.IsVisible=row?.Node is { } node && catalog.Subscriptions.All(s=>s.Name!=node.Group);
        RefreshSub.IsVisible=RemoveSub.IsVisible=row?.Subscription!=null;
    }

    private Button[] NavButtons => [NavVpn,NavApps,NavDomains,NavSettings,NavGuard,NavZapret,NavCheck];
    private void Navigate(object? sender,RoutedEventArgs e) {
        if(sender is Button button) SelectPage(Array.IndexOf(NavButtons,button));
    }
    private void SelectPage(int index) {
        if(index<0) return;
        Control[] pages=[PageVpn,PageApps,PageDomains,PageSettings,PageGuard,ZapretTab,PageCheck];
        for(int i=0;i<pages.Length;i++) pages[i].IsVisible=i==index && (i!=5 || OperatingSystem.IsWindows());
        var buttons=NavButtons;
        for(int i=0;i<buttons.Length;i++) MarkSelected(buttons[i],i==index);
    }

    private void SelectSettings(object? sender,RoutedEventArgs e) {
        Button[] buttons=[SettingsNetwork,SettingsAppearance,SettingsData];
        Border[] pages=[SettingsNetworkPage,SettingsAppearancePage,SettingsDataPage];
        for(int i=0;i<buttons.Length;i++) {
            bool selected=buttons[i]==sender;
            MarkSelected(buttons[i],selected);
            pages[i].IsVisible=selected;
        }
    }
    private static void MarkSelected(Button button,bool selected) {
        button.Classes.Set("selected",selected);
        Avalonia.Automation.AutomationProperties.SetItemStatus(button,selected?"Выбрано":"");
    }
    private static readonly string[][] Accents = [
        ["#F06B9B","#FC8FB4","#3C1A2C"], ["#B99AEF","#D1B6FF","#30233E"],
        ["#E5A469","#F4BB82","#39281F"], ["#6DD0BD","#91E5D4","#1D3535"]
    ];
    private bool appearanceLoaded;
    private static string AccentFile => Path.Combine(Profile.Folder,"accent.txt");
    private void AccentChanged(object? sender,SelectionChangedEventArgs e) {
        var index=AccentPicker.SelectedIndex;
        if(index<0||index>=Accents.Length) return;
        string[] colors=Accents[index];
        Resources["TesseraAccent"]=Avalonia.Media.Brush.Parse(colors[0]);
        Resources["TesseraAccentLight"]=Avalonia.Media.Brush.Parse(colors[1]);
        Resources["TesseraAccentTint"]=Avalonia.Media.Brush.Parse(colors[2]);
        var accent=Avalonia.Media.Color.Parse(colors[0]);
        Avalonia.Media.IBrush Shade(double mix) => new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(
            (byte)(18+(accent.R-18)*mix), (byte)(11+(accent.G-11)*mix), (byte)(20+(accent.B-20)*mix)));
        Resources["TesseraAction"]=Shade(.22);
        Resources["TesseraActionHover"]=Shade(.30);
        Resources["TesseraActionPressed"]=Shade(.40);
        Resources["TesseraActionBorder"]=Shade(.38);
        Tiles.SetAccent(accent);
        if(appearanceLoaded) Profile.Write(AccentFile,index.ToString(),true);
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
        if(ConnectionType.SelectedIndex==0) {
            if(uri.Scheme is not ("https" or "http")) throw new FormatException("Для подписки нужна ссылка HTTP или HTTPS.");
            var sub=new Subscription(catalog.UniqueName(ConnectionName.Text?.Trim() is {Length:>0} n ? n : uri.Host),address);
            var nodes=await Catalog.Fetch(sub);
            catalog.Subscriptions.Add(sub);
            catalog.Nodes.AddRange(nodes);
            NodesStatus.Text=$"{nodes.Length} узлов добавлено.";
        } else {
            if(ConnectionType.SelectedIndex==1 ? uri.Scheme is not ("http" or "socks5") : uri.Scheme!="vless")
                throw new FormatException("Ссылка не соответствует выбранному типу.");
            catalog.Nodes.Add(Catalog.Parse(address,"Вручную",ConnectionName.Text?.Trim()));
            NodesStatus.Text="Сервер добавлен.";
        }
        catalog.Save();
        ConnectionInput.Text="";
        ConnectionName.Text="";
        ReloadNodes();
    });
    private void UseNode(object? sender,RoutedEventArgs e) {
        if(NodeList.SelectedItem is not ConnectionRow {Node:{ } node}) return;
        Save(saved with {Server=node.Address},false);
        if(saved.Server==node.Address) NodesStatus.Text=$"Выбран {node.Name}.";
    }

    private async void DeleteConnection(object? sender,RoutedEventArgs e) => await WithNodes(()=>{
        if(NodeList.SelectedItem is not ConnectionRow {Node:{ } node} || catalog.Subscriptions.Any(s=>s.Name==node.Group))
            return Task.CompletedTask;
        catalog.Nodes.Remove(node);
        ResetRemovedSelection([node]);
        catalog.Save();
        ReloadNodes();
        NodesStatus.Text="Сервер удалён.";
        return Task.CompletedTask;
    });

    private async void DeleteSubscription(object? sender,RoutedEventArgs e) => await WithNodes(()=>{
        if(NodeList.SelectedItem is not ConnectionRow {Subscription:{ } sub}) return Task.CompletedTask;
        var removed=catalog.Nodes.Where(n=>n.Group==sub.Name).ToArray();
        catalog.Subscriptions.Remove(sub);
        catalog.Nodes.RemoveAll(n=>n.Group==sub.Name);
        ResetRemovedSelection(removed);
        catalog.Save();
        ReloadNodes();
        NodesStatus.Text="Подписка и её серверы удалены.";
        return Task.CompletedTask;
    });

    private void ResetRemovedSelection(IEnumerable<Node> removed) {
        if(removed.Any(n=>n.Address==saved.Server) && catalog.Nodes.All(n=>n.Address!=saved.Server))
            Save(saved with {Enabled=false,Server=Profile.Initial.Server},false);
    }

    private async void RefreshSubscriptions(object? sender,RoutedEventArgs e) => await WithNodes(async ()=>{
        if(NodeList.SelectedItem is not ConnectionRow {Subscription:{ } sub}) return;
        var nodes=await Catalog.Fetch(sub);
        catalog.Nodes.RemoveAll(n=>n.Group==sub.Name);
        catalog.Nodes.AddRange(nodes);
        catalog.Save();
        ReloadNodes();
        NodesStatus.Text=$"Подписка обновлена · {nodes.Length} узлов.";
    });

    private async void PingNode(object? sender,RoutedEventArgs e) => await WithNodes(async ()=>{
        var rows=ServerRows.ToArray();
        if(rows.Length==0) { NodesStatus.Text="Добавь сервер, чтобы проверить задержку."; return; }
        PingAllButton.IsEnabled=false;
        try {
            foreach(var row in rows) row.Latency="Проверяю…";
            await Parallel.ForEachAsync(rows,new ParallelOptions{MaxDegreeOfParallelism=12},async (row,_)=>{
                string result;
                try { result=$"{await Catalog.Ping(row.Node!)} мс"; }
                catch(OperationCanceledException) { result="Тайм-аут"; }
                catch(System.Net.Sockets.SocketException) { result="Недоступен"; }
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(()=>{
                    row.Latency=result;
                    latencies[row.Node!.Address]=result;
                });
            });
            NodesStatus.Text=$"Проверено серверов · {rows.Length}.";
        } finally { PingAllButton.IsEnabled=true; }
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
        var yes=new Button { Content="Удалить Tessera",Background=Avalonia.Media.Brush.Parse("#7A304C"),Foreground=Avalonia.Media.Brushes.White,Padding=new Avalonia.Thickness(14,9),CornerRadius=new Avalonia.CornerRadius(9) };
        var no=new Button { Content="Отмена",Background=Avalonia.Media.Brush.Parse("#32293A"),Foreground=Avalonia.Media.Brushes.White,Padding=new Avalonia.Thickness(14,9),CornerRadius=new Avalonia.CornerRadius(9) };
        var dialog=new Window { Title="Удаление Tessera",Background=Avalonia.Media.Brush.Parse("#201925"),Foreground=Avalonia.Media.Brushes.White, Width=440,Height=160,CanResize=false,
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
