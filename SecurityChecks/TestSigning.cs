using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Threading;
using LootDrop.Services;

/// <summary>
/// A throwaway P-256 key that only exists while the checks run. Synthetic releases are signed with it the same way
/// Sign-Release.ps1 signs real ones; the services under test are told to trust it instead of the real release key.
/// </summary>
internal static class TestSigning
{
    private static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public static readonly string PublicKey = Convert.ToBase64String(Key.ExportSubjectPublicKeyInfo());
    private static readonly ConcurrentDictionary<string, (byte[] Sums, string Signature)> Published = new();

    public static string Sign(string tag, byte[] sums, ECDsa? key = null) =>
        Convert.ToBase64String((key ?? Key).SignData(UpdateSignature.Payload(tag, sums), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

    public static byte[] SumsFor(params (string Name, string Sha256)[] files) =>
        Encoding.UTF8.GetBytes(string.Concat(files.Select(f => f.Sha256 + "  " + f.Name + "\n")));

    /// <summary>Makes the signed checksum list for a synthetic release available, and returns its two asset records.</summary>
    public static object[] Assets(string tag, byte[] sums, string? signature = null)
    {
        Published[tag] = (sums, signature ?? Sign(tag, sums));
        string Url(string name) => "https://github.com/" + UpdateService.Repository + "/releases/download/" + tag + "/" + name;
        object Asset(string name, int size) => new { name, state = "uploaded", size, digest = "", browser_download_url = Url(name) };
        return new[] { Asset(UpdateSignature.SumsName(tag), sums.Length), Asset(UpdateSignature.SignatureName(tag), 88) };
    }

    /// <summary>Answers requests for a published checksum list or signature; null for anything else.</summary>
    public static HttpResponseMessage? Respond(HttpRequestMessage request)
    {
        var parts = request.RequestUri!.AbsolutePath.Split('/');
        if (parts.Length < 2 || !Published.TryGetValue(parts[^2], out var release)) return null;
        if (parts[^1] == UpdateSignature.SumsName(parts[^2])) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(release.Sums) };
        if (parts[^1] == UpdateSignature.SignatureName(parts[^2])) return new(HttpStatusCode.OK) { Content = new StringContent(release.Signature) };
        return null;
    }

    public static UpdateService Service(HttpClient client) => new(client) { SigningKey = PublicKey };

    /// <summary>Runs async UI work to completion from the checks' UI thread without deadlocking it.</summary>
    public static void Wait(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!task.IsCompleted)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("UI work did not finish within 60 seconds.");
            Dispatcher.UIThread.RunJobs(); Thread.Sleep(5);
        }
        task.GetAwaiter().GetResult();
    }
}
