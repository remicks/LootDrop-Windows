using System;
using System.IO;
namespace LootDrop.Services;
public static class DesktopIconShortcut
{
    public static string? CurrentExecutable => OperatingSystem.IsWindows() &&
        string.Equals(Path.GetFileName(Environment.ProcessPath),"LootDrop.exe",StringComparison.OrdinalIgnoreCase) ? Environment.ProcessPath : null;
    public static string Create(string folder,string executable,AppIconChoice choice)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
        if(!AppIconCatalog.Choices.AnyChoice(choice))throw new InvalidDataException("Unsupported shortcut icon.");
        if(!Path.IsPathFullyQualified(executable) || !File.Exists(executable) || !string.Equals(Path.GetFileName(executable),"LootDrop.exe",StringComparison.OrdinalIgnoreCase))throw new IOException("Use the installed or portable LootDrop.exe.");
        if(!Directory.Exists(folder))throw new IOException("Shortcut folder missing.");
        var target=Path.Combine(folder,"LootDrop - "+choice.Label+".lnk");
        var temporary=Path.Combine(folder,"LootDrop-"+Guid.NewGuid().ToString("N")+".lnk");
        SafeLocalFiles.Check(folder,executable,target);
        if(File.Exists(target))throw new IOException("That themed shortcut already exists; it was not replaced.");
        try
        {
            // One ShellLink implementation for setup and themed shortcuts (Installation.Shortcut); save to a temporary name, then move so an existing file is never replaced.
            Shortcut.Create(temporary,executable,Path.GetDirectoryName(executable)!,"LootDrop by Degenerates Inc. — "+choice.Label,choice.ResourceIndex);
            SafeLocalFiles.Check(folder,target);File.Move(temporary,target,false);return target;
        }
        finally {if(File.Exists(temporary))File.Delete(temporary);}
    }
    private static bool AnyChoice(this System.Collections.Generic.IReadOnlyList<AppIconChoice> choices,AppIconChoice choice)
    {foreach(var known in choices)if(known.Key!="theme" && known==choice)return true;return false;}
}
