using System.Diagnostics;
using System.Runtime.Versioning;
using System.ServiceProcess;
using Microsoft.Win32;

namespace ClaudeSplit;

[SupportedOSPlatform("windows")]
internal static class Removal
{
    public static async Task RemoveAsync() {
        var executable=Environment.ProcessPath??throw new IOException("Исполняемый файл не найден.");
        var temp=Path.Combine(Path.GetTempPath(),"Tessera-uninstall-"+Guid.NewGuid().ToString("N")+".exe");
        File.Copy(executable,temp);
        try {
            using var worker=Process.Start(new ProcessStartInfo(temp) {
                UseShellExecute=true,Verb="runas",ArgumentList={"--uninstall"} }) ?? throw new IOException();
            await worker.WaitForExitAsync();
            if(worker.ExitCode!=0) throw new IOException("Службу или файлы Tessera удалить не удалось.");
            PacServer.Apply(Profile.Initial with {Enabled=false},false);
            using var key=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            key.DeleteValue("Tessera",false);
            File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Tessera.lnk"));
            if(Directory.Exists(Profile.Folder)) {
                var removed=Profile.Folder+"-removed-"+Guid.NewGuid().ToString("N");
                Directory.Move(Profile.Folder,removed);
                Directory.Delete(removed,true);
            }
        } finally { File.Delete(temp); }
    }

    public static void Elevated() {
        var registered=ServiceController.GetServices();
        var service=registered.FirstOrDefault(s=>s.ServiceName=="TesseraRouting");
        try {
            if(service!=null) {
                if(service.Status!=ServiceControllerStatus.Stopped) {
                    service.Stop();
                    service.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(15));
                }
                using var sc=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"sc.exe")) {
                    UseShellExecute=false,CreateNoWindow=true,ArgumentList={"delete","TesseraRouting"} })!;
                sc.WaitForExit();
                if(sc.ExitCode!=0) throw new IOException("Не удалось удалить службу.");
            }
        } finally { foreach(var item in registered) item.Dispose(); }
        dynamic policy=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2",true)!)!;
        var rules=new HashSet<string>();
        foreach(dynamic rule in policy.Rules) {
            string name=rule.Name;
            if(name.StartsWith("TesseraGuard / ",StringComparison.Ordinal)) rules.Add(name);
        }
        foreach(var name in rules) policy.Rules.Remove(name);
        // An instance running from Program Files must exit before Windows can remove its executable.
        if(Directory.Exists(Engine.Root)) {
            try { Directory.Delete(Engine.Root,true); }
            catch(IOException) {
                foreach(var path in Directory.EnumerateFiles(Engine.Root,"*",SearchOption.AllDirectories))
                    if(!MoveFileEx(path,null,4)) throw new IOException("Не удалось запланировать удаление файла.");
                foreach(var path in Directory.EnumerateDirectories(Engine.Root,"*",SearchOption.AllDirectories).OrderByDescending(s=>s.Length))
                    if(!MoveFileEx(path,null,4)) throw new IOException("Не удалось запланировать удаление папки.");
                if(!MoveFileEx(Engine.Root,null,4)) throw new IOException("Не удалось запланировать удаление Tessera.");
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool MoveFileEx(string source,string? target,int flags);
}
