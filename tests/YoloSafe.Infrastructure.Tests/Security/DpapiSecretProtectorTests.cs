using YoloSafe.Infrastructure.Security;
using Xunit;

namespace YoloSafe.Infrastructure.Tests.Security;

public sealed class DpapiSecretProtectorTests
{
    [Fact]
    public void ProtectAndUnprotect_RoundTripForCurrentWindowsUser_WithoutPlaintextInCiphertext()
    {
        const string plaintext = "rtsp-password-DO-NOT-LOG";
        var protector = new DpapiSecretProtector();

        var protectedValue = protector.Protect(plaintext);

        Assert.NotEqual(plaintext, protectedValue);
        Assert.DoesNotContain(plaintext, protectedValue, StringComparison.Ordinal);
        Assert.Equal(plaintext, protector.Unprotect(protectedValue));
    }

    [Fact]
    public void Protect_RejectsBlankPlaintext()
    {
        var protector = new DpapiSecretProtector();

        Assert.Throws<ArgumentException>(() => protector.Protect(" "));
    }
}
