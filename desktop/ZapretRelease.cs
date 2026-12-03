using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace ClaudeSplit;

internal static class ZapretRelease
{
    public static string Root => Path.Combine(Profile.Folder,"zapret");
    public static string[] Presets() => Directory.Exists(Root)
        ? Directory.EnumerateFiles(Root,"general*.bat").Select(Path.GetFileName).OfType<string>().Order().ToArray() : [];
    public static async Task<string> Download() {
        using var web=new HttpClient { Timeout=TimeSpan.FromSeconds(60),MaxResponseContentBufferSize=32*1024*1024 };
        web.DefaultRequestHeaders.UserAgent.ParseAdd("Tessera/1.0");
                using var latest=await web.GetAsync("https://api.github.com/repos/Flowseal/zapret-discord-youtube/releases/latest");
        string tag, url, expected;
        if(latest.IsSuccessStatusCode) {
            using var release=JsonDocument.Parse(await latest.Content.ReadAsStringAsync());
            tag=release.RootElement.GetProperty("tag_name").GetString()!;
            var asset=release.RootElement.GetProperty("assets").EnumerateArray().First(a=>
                a.GetProperty("name").GetString()!.EndsWith(".zip",StringComparison.OrdinalIgnoreCase));
            url=asset.GetProperty("browser_download_url").GetString()!;
            expected=asset.GetProperty("digest").GetString()!;
        } else if((int)latest.StatusCode is 403 or 429 && !Directory.Exists(Root)) {
            tag="2.0.0";
            url="https://github.com/Flowseal/zapret-discord-youtube/releases/download/2.0.0/zapret-discord-youtube-2.0.0.zip";
            expected="sha256:d684dd566ff286a4c4fc5615e06455058859f01e98142e2853468a9509ac3d70";
        } else throw new IOException($"GitHub API вернул {(int)latest.StatusCode}.");
        if(!url.StartsWith("https://github.com/Flowseal/zapret-discord-youtube/releases/download/",StringComparison.OrdinalIgnoreCase))
            throw new IOException("Неожиданный адрес архива.");
        var bytes=await web.GetByteArrayAsync(url);
        var sha="sha256:"+Convert.ToHexString(SHA256.HashData(bytes));
        if(!sha.Equals(expected,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Контрольная сумма Flowseal не совпала.");
        var stage=Root+"-"+Guid.NewGuid().ToString("N");
        var previous=stage+"-previous";
        try {
            using var zip=new ZipArchive(new MemoryStream(bytes));
            if(zip.Entries.Sum(e=>e.Length)>128*1024*1024) throw new IOException("Релиз слишком большой.");
            Directory.CreateDirectory(stage);
            zip.ExtractToDirectory(stage);
            var preset=Directory.EnumerateFiles(stage,"general*.bat",SearchOption.AllDirectories).FirstOrDefault()
                ?? throw new IOException("В релизе отсутствуют пресеты.");
            var source=Path.GetDirectoryName(preset)!;
            var metadata=Directory.EnumerateFiles(source,"version.json",SearchOption.AllDirectories).FirstOrDefault();
            if(metadata!=null) using(JsonDocument.Parse(File.ReadAllBytes(metadata))) { }
            File.WriteAllText(Path.Combine(source,"release.txt"),tag);
            if(Directory.Exists(Root)) Directory.Move(Root,previous);
            try { Directory.Move(source,Root); }
            catch { if(Directory.Exists(previous)) Directory.Move(previous,Root); throw; }
            if(Directory.Exists(previous)) Directory.Delete(previous,true);
            return tag;
        } finally { if(Directory.Exists(stage)) Directory.Delete(stage,true); }
    }
    public static async Task<string> Check() {
        using var web=new HttpClient(new HttpClientHandler { UseProxy=false }) { Timeout=TimeSpan.FromSeconds(5) };
        async Task<string> Test(string name,string host) {
            try { using var response=await web.GetAsync(host,HttpCompletionOption.ResponseHeadersRead); return $"{name} HTTP {(int)response.StatusCode}"; }
            catch(HttpRequestException) { return $"{name} недоступен"; }
            catch(TaskCanceledException) { return $"{name} тайм-аут"; }
        }
        return string.Join(" · ",await Task.WhenAll(Test("YouTube","https://www.youtube.com/"),Test("Discord","https://discord.com/")));
    }
    public static void Stop(string root) {
        if(!Path.IsPathFullyQualified(root)||Path.GetFileName(root)!="zapret"||Path.GetFileName(Path.GetDirectoryName(root))!="Tessera")
            throw new IOException("Неизвестный каталог zapret.");
        var bin=Path.Combine(root,"bin")+Path.DirectorySeparatorChar;
        foreach(var name in new[]{"winws","winws2"})
            foreach(var process in System.Diagnostics.Process.GetProcessesByName(name)) using(process) {
                var path=process.MainModule?.FileName;
                if(path?.StartsWith(bin,StringComparison.OrdinalIgnoreCase)==true) {
                    process.Kill(true);
                    process.WaitForExit(4000);
                }
            }
    }
}
