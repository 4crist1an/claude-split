using System.Text.Json;

namespace ClaudeSplit;

internal static class Migration
{
    static string? Text(JsonElement json,string key) => json.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String
        ? value.GetString() : null;
    static bool Flag(JsonElement json,string key,bool fallback=false) => json.TryGetProperty(key,out var value)
        ? value.ValueKind==JsonValueKind.True : fallback;
    static string? Legacy => new[] {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"deepseek-harness","default-workspace","claude-vpn","proxy","config.json"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"claude-vpn","proxy","config.json")
    }.FirstOrDefault(File.Exists);

    static void AddNodes(JsonElement list,Catalog catalog) {
        if(list.ValueKind!=JsonValueKind.Array) return;
        foreach(var item in list.EnumerateArray()) {
            if(Text(item,"host") is not {Length:>0} host || !item.TryGetProperty("port",out var port) || !port.TryGetInt32(out int p)) continue;
            var kind=Text(item,"kind")??"vless";
            var user=Text(item,"user")??"";
            var password=Text(item,"pass")??"";
            var auth=kind=="vless"?Text(item,"id")+"@":user.Length>0
                ? Uri.EscapeDataString(user)+":"+Uri.EscapeDataString(password)+"@" : "";
            var query=new List<string>();
            foreach(var key in new[]{"flow","sni","pbk","sid","fp","type","security","path","hostHeader"})
                if(Text(item,key) is {Length:>0} val) query.Add((key=="hostHeader"?"host":key)+"="+Uri.EscapeDataString(val));
            var scheme=kind=="socks"?"socks5":kind;
            var address=$"{scheme}://{auth}{(host.Contains(':')&&!host.StartsWith('[')?"["+host+"]":host)}:{p}";
            if(query.Count>0&&scheme=="vless") address+="?"+string.Join("&",query);
            if(catalog.Nodes.Any(n=>n.Address==address)) continue;
            try { catalog.Nodes.Add(Catalog.Parse(address,"Из прежнего клиента",Text(item,"name"))); }
            catch(FormatException) { }
        }
    }
    public static Task<int> ImportCached(Catalog catalog) {
        if(Legacy is not { } path) return Task.FromResult(0);
        var nodes=Path.Combine(Path.GetDirectoryName(path)!,"nodes.json");
        if(!File.Exists(nodes)) return Task.FromResult(0);
        var before=catalog.Nodes.Count;
        using var doc=JsonDocument.Parse(File.ReadAllBytes(nodes));
        AddNodes(doc.RootElement,catalog);
        catalog.Save();
        return Task.FromResult(catalog.Nodes.Count-before);
    }
    public static async Task<Profile> Import(string file,Profile profile,Catalog catalog) {
        var dir=Path.Combine(Profile.Folder,"migration");
        var marker=Path.Combine(dir,"config.dpapi");
        if(File.Exists(marker)) throw new FormatException("Прежний профиль уже перенесён.");
        if(!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var raw=File.ReadAllText(file);
        using var doc=JsonDocument.Parse(raw);
        var old=doc.RootElement;
        var sites=new List<string>(profile.Domains);
        if(old.TryGetProperty("sites",out var value)&&value.ValueKind==JsonValueKind.Array)
            foreach(var site in value.EnumerateArray())
                try { sites.Add(Profile.Domain(site.GetString()??"")); } catch(ArgumentException) { } catch(FormatException) { }
        if(Flag(old,"codex")) sites.AddRange(["openai.com","chatgpt.com","oaistatic.com","oaiusercontent.com","chatgpt.livekit.cloud"]);
        if(old.TryGetProperty("subscriptions",out var subs)&&subs.ValueKind==JsonValueKind.Array)
            foreach(var item in subs.EnumerateArray()) {
                var url=Text(item,"url");
                if(Uri.TryCreate(url,UriKind.Absolute,out var parsed)&&parsed.Scheme is "http" or "https"&&!catalog.Subscriptions.Any(s=>s.Url==url))
                    catalog.Subscriptions.Add(new(catalog.UniqueName(Text(item,"name")??parsed.Host),url!));
            }
        if(old.TryGetProperty("manual",out var manual)) AddNodes(manual,catalog);
        await ImportCached(catalog);
        var selected=Text(old,"selectedNode");
        var node=catalog.Nodes.FirstOrDefault(n=>{
            var uri=new Uri(n.Address);
            return selected==$"{uri.Host}:{uri.Port}"||selected==n.Name;
        });
        var imported=(profile with { Domains=sites.Distinct().ToArray(), ProtectClaude=Flag(old,"killSwitch",profile.ProtectClaude),
            CliProxy=Flag(old,"codex"), MediaThroughVpn=Text(old,"mode")=="vpn-all", Server=node?.Address??profile.Server }).Validate();
        if(Text(old,"zapretPreset") is {Length:>0} preset) Profile.Write(Path.Combine(Profile.Folder,"preset.txt"),Path.GetFileName(preset),true);
        catalog.Save();
        Profile.Write(marker,SecretStore.Seal(raw),true);
        return imported;
    }
}
