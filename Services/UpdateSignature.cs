using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace LootDrop.Services;

/// <summary>
/// Signed update checksums (0.8.3). Each release's LootDrop-v2-&lt;version&gt;-SHA256SUMS.txt is signed offline on the
/// maintainer's PC with an ECDSA P-256 key that never goes to GitHub (see Sign-Release.ps1), and the signature is
/// published next to it with ".sig" added. Downloads and installs refuse a release whose checksum list doesn't verify
/// against <see cref="PublicKey"/>, so taking over the GitHub account or a release isn't enough to push an update.
/// The signed text names the repository and the release tag, so a signature can't be reused for another release.
/// </summary>
public static class UpdateSignature
{
    public const int MaximumBytes = 1024, MaximumSumsBytes = 65536;
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEp9W4gyJhrcn81Av+Rc5sm5WKYKeF7kouaapxu0XpBpb9sLyaSK1kS9e90/d0wasrE8ShqRtoLVX/Dlqn9lw7Hg==";

    public static string SumsName(string tag) => "LootDrop-v2-" + tag.TrimStart('v') + "-SHA256SUMS.txt";
    public static string SignatureName(string tag) => SumsName(tag) + ".sig";

    // Stable cryptographic namespace, independent of which approved repository hosts the bytes.
    private const string SigningNamespace = "remicks/LootDrop-Windows";

    /// <summary>Must match Get-Payload in Sign-Release.ps1.</summary>
    public static byte[] Payload(string tag, byte[] sums) =>
        Encoding.UTF8.GetBytes(SigningNamespace + " update signature v1\n" + tag + "\n").Concat(sums).ToArray();

    public static bool Verify(string tag, byte[] sums, string signature, string publicKey = PublicKey)
    {
        if (string.IsNullOrWhiteSpace(signature) || signature.Length > MaximumBytes || sums.Length > MaximumSumsBytes) return false;
        byte[] raw;
        try { raw = Convert.FromBase64String(signature.Trim()); }
        catch (FormatException) { return false; }
        if (raw.Length != 64) return false;
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
        return key.KeySize == 256 && key.VerifyData(Payload(tag, sums), raw, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }
}
