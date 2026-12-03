using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Security.AccessControl;
using System.Text;
using System.Text.Json;

namespace ClaudeSplit;

internal static class SecretStore
{
    public static Profile Read(Stream stream) {
        using var doc=JsonDocument.Parse(stream);
        var profile=doc.RootElement.Deserialize<Profile>() ?? throw new FormatException("Пустой профиль.");
        if (OperatingSystem.IsWindows() && doc.RootElement.TryGetProperty("secret",out var secret)) {
            using var identity=WindowsIdentity.GetCurrent();
            var value=identity.IsSystem ? Open(secret.GetProperty("service").GetString()!,DataProtectionScope.LocalMachine)
                : Open(secret.GetProperty("user").GetString()!,DataProtectionScope.CurrentUser);
            return profile with { Server=value };
        }
        return profile;
    }
    public static void Save(Profile profile) {
        if (!OperatingSystem.IsWindows()) {
            Profile.Write(Profile.UserFile,JsonSerializer.Serialize(profile,Profile.Json),true);
            return;
        }
        LockDirectory();
        var properties=JsonSerializer.SerializeToNode(profile with { Server="" })!.AsObject();
        properties["secret"]=JsonSerializer.SerializeToNode(new {
            user=Seal(profile.Server,DataProtectionScope.CurrentUser),
            service=Seal(profile.Server,DataProtectionScope.LocalMachine)
        });
        Profile.Write(Profile.UserFile,properties.ToJsonString(Profile.Json),true);
    }

    [SupportedOSPlatform("windows")]
    public static void LockDirectory() {
        var directory=Directory.CreateDirectory(Profile.Folder);
        using var identity=WindowsIdentity.GetCurrent();
        var security=new DirectorySecurity();
        security.SetAccessRuleProtection(true,false);
        foreach (var sid in new[] {identity.User!,new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null)})
            security.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        directory.SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    public static string Seal(string text,DataProtectionScope scope=DataProtectionScope.CurrentUser) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(text),null,scope));
    [SupportedOSPlatform("windows")]
    public static string Open(string text,DataProtectionScope scope=DataProtectionScope.CurrentUser) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text),null,scope));
}
