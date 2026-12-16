using System.IO.Compression;
using System.Reflection;
using System.Runtime.Versioning;
using LootDrop.Services;

[SupportedOSPlatform("windows")]
internal static class QuietUpdateChecks
{
    internal static void Run(Action<bool,string> check, string root)
    {
        var target = Path.Combine(root, "Registered LootDrop");
        var expected = new Version(1,0,2);
        var next = new Version(1,0,3);
        string[] args = ["--quiet-update-only", "--expected-install-dir", target, "--expected-installed-version", "1.0.2"];
        check(QuietUpdateOnly.Requested(args) && QuietUpdateOnly.TryParse(args, out var parsed, out var ver) &&
            parsed == target && ver == expected, "Quiet command parses exact path/version");
        check(!QuietUpdateOnly.Requested(["--silent", "--relaunch"]) &&
            QuietUpdateOnly.Requested(["--expected-installed-version", "1.0.2"]) &&
            !QuietUpdateOnly.TryParse(["--quiet-update-only", "--silent"], out _, out _) &&
            !QuietUpdateOnly.TryParse([.. args, "--relaunch"], out _, out _), "Legacy switches stay separate; malformed quiet mode refuses");
        check(!QuietUpdateOnly.TryParse(["--quiet-update-only","--expected-install-dir","relative","--expected-installed-version","1.0.2"], out _, out _) &&
            !QuietUpdateOnly.TryParse(["--quiet-update-only","--expected-install-dir",target,"--expected-installed-version","1.0.2-beta"], out _, out _), "Relative paths and unstable versions refuse");

        var replace = typeof(QuietUpdateOnly).GetMethod("Replace", BindingFlags.Static | BindingFlags.NonPublic)!;
        var exe = Path.Combine(target, Installation.ExeName);
        var manifest = Path.Combine(target, Installation.ManifestName);
        bool busy = false, registered = true, failCommit = false, changeAfterStaging = false;
        int commits = 0, payloadReads = 0;
        Func<bool> registeredCheck = () => registered;
        Func<string, Version?> version = f => Version.TryParse(File.ReadAllText(f), out var version) ? version : null;
        Func<bool> busyCheck = () => busy;
        Action commit = () => { if(failCommit) throw new IOException("fixture metadata failure"); commits++; };
        Func<Stream?> package = () =>
        {
            if(changeAfterStaging) registered = false;
            payloadReads++;
            var bytes = new MemoryStream();
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
            using (var entry = new StreamWriter(zip.CreateEntry("LootDrop.exe").Open()))
                entry.Write("1.0.3");
            bytes.Position = 0; return bytes;
        };
        int Run(Version? requested = null, Action<string,string,string?>? swap = null) => (int)replace.Invoke(null, [target, requested ?? expected, next, package, registeredCheck, version, busyCheck, commit, swap])!;
        check(Run() == 1603 && !Directory.Exists(target) && payloadReads == 0, "Quiet update never creates or repairs missing install");
        Directory.CreateDirectory(target);
        File.WriteAllText(exe, "1.0.2");
        File.WriteAllText(manifest, "[\"LootDrop.exe\"]");
        var peer = Path.Combine(target, "user-marker.txt");
        File.WriteAllText(peer, "keep");
        registered = false;
        check(Run() == 1603 && payloadReads == 0, "No registration refuses before staging");
        registered = true;
        check(Run(new Version(1,0,1)) == 1603 && payloadReads == 0, "Wrong installed version refuses before staging");
        busy = true;
        check(Run() == 1618 && payloadReads == 0, "Busy running copy refuses before staging");
        busy = false;
        changeAfterStaging = true;
        check(Run() == 1603 && File.ReadAllText(exe) == "1.0.2" && commits == 0, "Registration rechecked after staging and before mutation");
        changeAfterStaging = false; registered = true;
        failCommit = true;
        check(Run() == 1603 && File.ReadAllText(exe) == "1.0.2" && commits == 0, "Metadata failure rolls back native replacement");
        failCommit = false;
        int partial = Run(swap: (_, destination, backup) =>
        {
            File.Move(destination, backup!);
            throw new IOException("Simulated partial native replacement with backup but no destination");
        });
        check(partial == 1603 && File.ReadAllText(exe) == "1.0.2", "Partial ReplaceFile failure restores the verified original even before the swap returns");
        check(Run() == 0 && File.ReadAllText(exe) == "1.0.3" && File.ReadAllText(peer) == "keep" && commits == 1 &&
              !Directory.EnumerateFiles(target, ".quiet-update-*").Any(), "Successful native replacement verifies version and preserves unrelated files");
        check(Run() == 1603 && commits == 1, "Stale expected version cannot overwrite verified update");
    }
}
