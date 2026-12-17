using System.Buffers.Text;
using System.Security.Cryptography;

namespace MitRecap.Core;

// The key travels after the #, which browsers never send, so the server cannot read a duty.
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

        var key = KeyOf(plain);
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

        var secret = Base64Url.DecodeFromChars(valid);
        var plain = new byte[box.Length - TagBytes];
        try
        {
            using var aes = new AesGcm(secret, TagBytes);
            aes.Decrypt(Nonce, box.AsSpan(0, plain.Length), box.AsSpan(plain.Length), plain);
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }

        // Anyone holding a public link can encrypt a forged duty with it once the real one expires, but only the real duty hashes to its key.
        return CryptographicOperations.FixedTimeEquals(KeyOf(plain), secret) ? RecapShare.Pack(plain) : null;
    }

    private static byte[] KeyOf(byte[] plain) => SHA256.HashData(plain).AsSpan(0, KeyBytes).ToArray();

    public static string? IdOf(string key) =>
        KeyFrom(key) is { } valid ? Base64Url.EncodeToString(SHA256.HashData(Base64Url.DecodeFromChars(valid)).AsSpan(0, KeyBytes)) : null;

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
