using System.Buffers.Text;
using System.Security.Cryptography;

namespace MitRecap.Core;

// A short link is the key after the #, which browsers never send. The server stores only what that key encrypts,
// under an id derived from the key, so it cannot read a duty or find the link that opens one.
public static class ShareLink
{
    public const int MaxBoxBytes = 1_900_000;

    private const int KeyBytes = 16;
    private const int KeyChars = 22;
    private const int TagBytes = 16;

    // Each key comes from its own duty and encrypts only that duty, so one fixed nonce is safe.
    private static readonly byte[] Nonce = new byte[12];

    public sealed record Sealed(string Key, string Id, byte[] Box);

    public static Sealed? Seal(string code)
    {
        if (RecapShare.Unpack(code) is not { } plain)
        {
            return null;
        }

        // The key comes from the duty itself, so sharing the same duty twice gives the same link and stores nothing new.
        var key = SHA256.HashData(plain).AsSpan(0, KeyBytes).ToArray();
        var box = new byte[plain.Length + TagBytes];
        using (var aes = new AesGcm(key, TagBytes))
        {
            aes.Encrypt(Nonce, plain, box.AsSpan(0, plain.Length), box.AsSpan(plain.Length));
        }

        var keyText = Base64Url.EncodeToString(key);
        return new Sealed(keyText, IdOf(keyText)!, box);
    }

    public static string? Open(byte[] box, string key)
    {
        if (box.Length < TagBytes || KeyFrom(key) is not { } valid)
        {
            return null;
        }

        var plain = new byte[box.Length - TagBytes];
        try
        {
            using var aes = new AesGcm(Base64Url.DecodeFromChars(valid), TagBytes);
            aes.Decrypt(Nonce, box.AsSpan(0, plain.Length), box.AsSpan(plain.Length), plain);
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }

        return RecapShare.Pack(plain);
    }

    public static string? IdOf(string key) =>
        KeyFrom(key) is { } valid ? Base64Url.EncodeToString(SHA256.HashData(Base64Url.DecodeFromChars(valid)).AsSpan(0, KeyBytes)) : null;

    // Takes a whole link or just the key; anything else, such as a full share code, is not a short link.
    public static string? KeyFrom(string text)
    {
        var key = text.Trim();
        var hash = key.LastIndexOf('#');
        if (hash >= 0)
        {
            key = key[(hash + 1)..];
        }

        return key.Length == KeyChars && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? key : null;
    }
}
