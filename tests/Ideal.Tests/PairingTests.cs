using Ideal.Security;
using Xunit;

namespace Ideal.Tests;

public sealed class PairingTests
{
    [Fact]
    public void Code_is_accepted_once_then_reused_is_refused()
    {
        var code = PairingCode.Generate();

        Assert.Equal(PairingResult.Accepted, code.TryClaim(code.Code));
        Assert.Equal(PairingResult.Reused, code.TryClaim(code.Code));
    }

    [Fact]
    public void Code_accepts_lowercase_and_spaces()
    {
        var code = PairingCode.Generate();
        var messy = " " + code.Code.ToLowerInvariant().Replace(" ", "") + " ";
        Assert.Equal(PairingResult.Accepted, code.TryClaim(messy));
    }

    [Fact]
    public void Expired_code_is_refused()
    {
        var code = PairingCode.Generate(TimeSpan.FromMilliseconds(-1));
        Assert.Equal(PairingResult.Expired, code.TryClaim(code.Code));
    }

    [Fact]
    public void Brute_force_is_locked_out()
    {
        var code = PairingCode.Generate();
        for (var i = 0; i < PairingCode.MaxAttempts - 1; i++)
            Assert.Equal(PairingResult.Invalid, code.TryClaim("AAAAA BBBBB"));

        Assert.Equal(PairingResult.LockedOut, code.TryClaim("AAAAA BBBBB"));
        // Even the correct code is refused after lockout.
        Assert.Equal(PairingResult.LockedOut, code.TryClaim(code.Code));
    }
}
