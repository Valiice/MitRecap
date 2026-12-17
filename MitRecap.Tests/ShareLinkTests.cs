using MitRecap.Core;
using Xunit;
using static MitRecap.Tests.TestData;

namespace MitRecap.Tests;

public class ShareLinkTests
{
    private static string Code()
    {
        var log = new RecapLog { DutyName = "Some Duty" };
        log.StartSession(Start);
        log.Touch(1, "Tank Name", "WAR", 21, JobRole.Tank, 90);
        return RecapShare.Encode(log, NoGame);
    }

    [Fact]
    public void ASealedDutyOpensWithItsKey()
    {
        var code = Code();
        var link = ShareLink.Seal(code)!;

        Assert.Equal(code, ShareLink.Open(link.Box, link.Key));
        Assert.Equal(22, link.Key.Length);
        Assert.Equal(ShareLink.IdOf(link.Key), link.Id);
        Assert.NotEqual(link.Key, link.Id);
    }

    [Fact]
    public void TheSameDutyGivesTheSameLink()
    {
        var code = Code();

        Assert.Equal(ShareLink.Seal(code)!.Key, ShareLink.Seal(code)!.Key);
    }

    [Fact]
    public void ATamperedBoxOrWrongKeyOpensNothing()
    {
        var link = ShareLink.Seal(Code())!;
        var tampered = (byte[])link.Box.Clone();
        tampered[0] ^= 1;

        Assert.Null(ShareLink.Open(tampered, link.Key));
        Assert.Null(ShareLink.Open(link.Box, "AAAAAAAAAAAAAAAAAAAAAA"));
    }

    [Fact]
    public void TheNamesAreNotReadableInTheBox()
    {
        var link = ShareLink.Seal(Code())!;

        Assert.DoesNotContain("Tank Name", System.Text.Encoding.Latin1.GetString(link.Box));
        Assert.Null(ShareLink.Seal("not a code"));
    }

    [Fact]
    public void AForgedDutyUnderSomeoneElsesKeyIsRefused()
    {
        var real = ShareLink.Seal(Code())!;
        var forged = RecapShare.Unpack(RecapShare.Encode(new RecapLog { DutyName = "Fake" }, NoGame))!;
        var box = new byte[forged.Length + 16];
        using (var aes = new System.Security.Cryptography.AesGcm(System.Buffers.Text.Base64Url.DecodeFromChars(real.Key), 16))
        {
            aes.Encrypt(new byte[12], forged, box.AsSpan(0, forged.Length), box.AsSpan(forged.Length));
        }

        Assert.Null(ShareLink.Open(box, real.Key));
    }

    [Theory]
    [InlineData("https://mitrecap.example.workers.dev/#AbCdEfGhIjKlMnOpQrSt-_", "AbCdEfGhIjKlMnOpQrSt-_")]
    [InlineData("  AbCdEfGhIjKlMnOpQrSt-_ ", "AbCdEfGhIjKlMnOpQrSt-_")]
    [InlineData("https://valiice.github.io/MitRecap/#MITRECAP2:H4sIAAAA", null)]
    [InlineData("AbCdEfGhIjKlMnOpQrSt-_x", null)]
    [InlineData("AbCdEfGhIjKlMnOpQrSt/=", null)]
    public void KeyIsFoundOnlyInARealLink(string text, string? key) => Assert.Equal(key, ShareLink.KeyFrom(text));
}
