// SPDX-License-Identifier: GPL-3.0-or-later
// Launch integration only: uses the original, unmodified MIT VISE 0.4.0
// xinput proxy/core and plugins. No replacement runner or native hooks here.
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Classy.Launcher;

sealed class ViseLaunch : IDisposable
{
    readonly FileStream gate;
    readonly string config, journal;
    readonly byte[]? original;
    string generatedHash="";
    bool disposed;
    ViseLaunch(string host)
    {
        gate=new FileStream(Path.Combine(host,".classy-vise-session.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        config=Path.Combine(host,"vise.ini");journal=Path.Combine(host,".classy-vise-session.json");
        try {
        // Recover only our fixed-name configuration after an interrupted launcher.
        if(File.Exists(journal)) {
            using var old=JsonDocument.Parse(File.ReadAllText(journal));
            var value=old.RootElement.GetProperty("Original");
            string expected=old.RootElement.TryGetProperty("GeneratedHash",out var h)?h.GetString()??"":"";
            if(File.Exists(config)&&Hash(config)!=expected) {
                if(value.ValueKind!=JsonValueKind.Null)File.WriteAllBytes(config+".before-classy-"+Guid.NewGuid().ToString("N"),Convert.FromBase64String(value.GetString()!));
            }else if(value.ValueKind==JsonValueKind.Null)File.Delete(config);
            else File.WriteAllBytes(config,Convert.FromBase64String(value.GetString()!));
            File.Delete(journal);
        }
        original=File.Exists(config)?File.ReadAllBytes(config):null;
        }catch {gate.Dispose();throw;}
    }
    static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    public static string ResolveBundle(string directory)
    {
        if(string.IsNullOrWhiteSpace(directory))throw new IOException("Choose your VISE 0.4.0 bundle in System > VISE.");
        string root=Path.GetFullPath(directory);
        if(!File.Exists(Path.Combine(root,"vise-bundle.json")))root=Path.Combine(root,Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar)));
        if(!File.Exists(Path.Combine(root,"vise-bundle.json")))throw new IOException("Select the extracted VISE runner bundle containing vise-bundle.json.");
        using var manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"vise-bundle.json")));
        if(manifest.RootElement.GetProperty("version").GetString()!="0.4.0" || manifest.RootElement.GetProperty("entry_proxy").GetString()!="xinput1_4.dll")throw new IOException("This integration requires the Windows x64 VISE 0.4.0 runner bundle.");
        foreach(string name in new[]{"xinput1_4.dll","vise_core.dll"}) {
            string file=Path.Combine(root,name);
            if(!File.Exists(file))throw new IOException("Missing VISE runtime: "+name);
            string sums=Path.Combine(root,"SHA256SUMS.txt");
            if(File.Exists(sums))foreach(string line in File.ReadLines(sums)) {
                string[] parts=line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
                if(parts.Length>=2&&parts[^1].TrimStart('*','.','/','\\').Equals(name,StringComparison.OrdinalIgnoreCase)&&!Hash(file).Equals(parts[0],StringComparison.OrdinalIgnoreCase))throw new IOException("VISE bundle checksum mismatch: "+name);
            }
        }
        return root;
    }
    static void CopyTree(string from,string to,bool menu,bool plugins=false)
    {
        if(!Directory.Exists(from))return;
        Directory.CreateDirectory(to);
        foreach(string entry in Directory.EnumerateFileSystemEntries(from)) {
            if((File.GetAttributes(entry)&FileAttributes.ReparsePoint)!=0)throw new IOException("VISE bundle symbolic links are not supported.");
            string name=Path.GetFileName(entry),target=Path.Combine(to,name);
            if(Directory.Exists(entry)){CopyTree(entry,target,menu,plugins);continue;}
            // Preserve each runtime's existing native/TrueKeys input and avoid
            // loading ViceMenu at all for a regular VISE-only Play session.
            if(plugins&&(name.Equals("vise-mnk.asi",StringComparison.OrdinalIgnoreCase)||(!menu&&name.Equals("vise-menu.asi",StringComparison.OrdinalIgnoreCase))))continue;
            if(!File.Exists(target))File.Copy(entry,target);
        }
    }
    public static ViseLaunch? Configure(ProcessStartInfo plan,string runtimeExe,bool enabled,bool menu,bool trainer,string directory)
    {
        if(enabled&&trainer)throw new IOException("VISE and VIctoryTrainer use competing resource hooks. Uncheck Launch with VISE to use VIctoryTrainer.");
        if(menu&&!enabled)throw new IOException("Enable Launch with VISE before using Play with ViceMenu.");
        plan.Environment["VISE_XINPUT_NO_BOOTSTRAP"]="1";
        plan.Environment["VISE_DISABLE_BOOTSTRAP"]="1";
        plan.Environment["CLASSY_VISE_ENABLED"]=enabled?"1":"0";
        string host=Path.GetDirectoryName(Path.GetFullPath(runtimeExe))!;
        if(!Directory.Exists(host))throw new IOException("Runtime directory is missing.");
        foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(runtimeExe))) {
            try{if(p.MainModule?.FileName?.Equals(Path.GetFullPath(runtimeExe),StringComparison.OrdinalIgnoreCase)==true)throw new IOException("Close the game before changing VISE launch mode.");}
            finally{p.Dispose();}
        }
        if(!enabled) {
            if(File.Exists(Path.Combine(host,".classy-vise-session.json")))using(var recover=new ViseLaunch(host)){}
            return null;
        }
        string root=ResolveBundle(directory);
        string sourceCore=Path.Combine(root,"vise_core.dll"),sourceProxy=Path.Combine(root,"xinput1_4.dll");
        foreach(string filename in new[]{"xinput1_4.dll","vise_core.dll"}) {
            string target=Path.Combine(host,filename),source=Path.Combine(root,filename);
            if(File.Exists(target)&&Hash(target)!=Hash(source))throw new IOException("A different "+filename+" is installed beside this runtime. Use a separate test installation to preserve it.");
        }
        // These are the two files the upstream runner guide places beside the
        // executable. Both runtime executables stay byte-for-byte untouched.
        foreach(string name in new[]{"xinput1_4.dll","vise_core.dll"})if(!File.Exists(Path.Combine(host,name)))File.Copy(Path.Combine(root,name),Path.Combine(host,name));
        // Changing the configured bundle (or its scripts/plugins) must never
        // silently reuse an earlier bundle's staged files.
        using var fingerprint=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        fingerprint.AppendData(Encoding.UTF8.GetBytes(root.ToLowerInvariant()));
        fingerprint.AppendData(File.ReadAllBytes(sourceCore));
        foreach(string folder in new[]{"profiles","scripts","plugins"})if(Directory.Exists(Path.Combine(root,folder)))
            foreach(string file in Directory.EnumerateFiles(Path.Combine(root,folder),"*",SearchOption.AllDirectories).OrderBy(p=>p,StringComparer.OrdinalIgnoreCase)) {
                if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException("VISE bundle links are not supported.");
                fingerprint.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(root,file)));fingerprint.AppendData(SHA256.HashData(File.ReadAllBytes(file)));
            }
        string id=Convert.ToHexString(fingerprint.GetHashAndReset())[..12].ToLowerInvariant()+(menu?"-menu":"-base");
        string relative="classy-vise/"+id,stage=Path.Combine(host,relative);
        CopyTree(Path.Combine(root,"profiles"),Path.Combine(stage,"profiles"),menu);
        CopyTree(Path.Combine(root,"scripts"),Path.Combine(stage,"scripts"),menu);
        CopyTree(Path.Combine(root,"plugins"),Path.Combine(stage,"plugins"),menu,true);
        if(menu&&!File.Exists(Path.Combine(stage,"plugins","vise-menu.asi")))throw new IOException("The configured bundle is missing ViceMenu (plugins/vise-menu.asi).");
        ViseLaunch? lease=null;
        try {
            lease=new ViseLaunch(host);
            string text=lease.original is null?(File.Exists(Path.Combine(root,"vise.ini"))?File.ReadAllText(Path.Combine(root,"vise.ini")):"[vise]\n"):Encoding.UTF8.GetString(lease.original);
            var ini=new LarpIni(text);
            ini.Set("vise","profiles_dir",relative+"/profiles");ini.Set("vise","plugins_dir",relative+"/plugins");ini.Set("vise","scripts_dir",relative+"/scripts");
            if(menu)ini.Set("vise","enable_overlay","true");
            lease.generatedHash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ini.Text)));
            File.WriteAllText(lease.journal,JsonSerializer.Serialize(new{Original=lease.original is null?null:Convert.ToBase64String(lease.original),GeneratedHash=lease.generatedHash}));
            ini.Save(lease.config);lease.generatedHash=Hash(lease.config);
            plan.Environment["VISE_XINPUT_NO_BOOTSTRAP"]="0";plan.Environment["VISE_DISABLE_BOOTSTRAP"]="0";
            plan.Environment["SHVI_NO_MODS_START"]="1";
            plan.Environment.Remove("SHVI_RUNNER_START");
            plan.Environment.Remove("SHVI_LOAD_DLLS");plan.Environment.Remove("LARP_LOAD_DLLS");plan.Environment.Remove("VICTORY_LOAD_DLLS");
            return lease;
        }catch{lease?.Dispose();throw;}
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        try {
            if(File.Exists(config)&&generatedHash!=""&&Hash(config)!=generatedHash) {
                // Keep live user edits; retain the prior bytes separately too.
                if(original is not null)File.WriteAllBytes(config+".before-classy-"+Guid.NewGuid().ToString("N"),original);
            }else if(original is null)File.Delete(config);else File.WriteAllBytes(config,original);
            File.Delete(journal);
        }catch(IOException e){Trace.WriteLine("VISE configuration recovery retained: "+e.Message);}
        finally{gate.Dispose();}
    }
}
