using System;
using System.Collections.Generic;

namespace LootDrop.Services;

/// <summary>
/// LootDrop Setup's command line. Shared with LootDrop, whose in-app updater starts setup with <see cref="UpdateArguments"/>.
/// The Inno Setup switches LootDrop 0.8.3 and earlier pass to a downloaded setup (/SILENT, /RELAUNCH=1 and friends) still work,
/// so older installs can update to this setup in one step.
/// </summary>
public sealed record SetupOptions(bool Silent, bool Relaunch, string? Folder, string? UiTestFolder, string? Payload)
{
    /// <summary>What the in-app updater passes: install over this copy without questions, then reopen LootDrop.</summary>
    public static IReadOnlyList<string> UpdateArguments { get; } = Array.AsReadOnly(new[] { "--silent", "--relaunch" });

    public static SetupOptions Parse(IReadOnlyList<string> args)
    {
        bool silent = false, relaunch = false; string? folder = null, uiTest = null, payload = null;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            string? Next() => i + 1 < args.Count ? args[++i] : null;
            if (arg.Equals("--silent", StringComparison.OrdinalIgnoreCase) || arg.Equals("/SILENT", StringComparison.OrdinalIgnoreCase) || arg.Equals("/VERYSILENT", StringComparison.OrdinalIgnoreCase)) silent = true;
            else if (arg.Equals("--relaunch", StringComparison.OrdinalIgnoreCase) || arg.Equals("/RELAUNCH=1", StringComparison.OrdinalIgnoreCase)) relaunch = true;
            else if (arg.Equals("--dir", StringComparison.OrdinalIgnoreCase)) folder = Next();
            else if (arg.StartsWith("/DIR=", StringComparison.OrdinalIgnoreCase)) folder = arg[5..].Trim('"');
            else if (arg.Equals("--ui-test", StringComparison.OrdinalIgnoreCase)) uiTest = Next();
            else if (arg.Equals("--payload", StringComparison.OrdinalIgnoreCase)) payload = Next();
            // Other Inno switches (/SUPPRESSMSGBOXES, /NORESTART, /CLOSEAPPLICATIONS, /SP-, /NOCANCEL) need nothing here:
            // setup never restarts Windows, never shows prompts when silent, and waits for LootDrop to close by itself.
        }
        return new(silent, relaunch, string.IsNullOrWhiteSpace(folder) ? null : folder, string.IsNullOrWhiteSpace(uiTest) ? null : uiTest, string.IsNullOrWhiteSpace(payload) ? null : payload);
    }
}
