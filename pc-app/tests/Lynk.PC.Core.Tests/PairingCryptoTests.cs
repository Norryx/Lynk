using System.Text;
using Lynk.PC.Core;

namespace Lynk.PC.Core.Tests;

public class PairingCryptoTests
{
    // Fixed vector from host-api.openapi.yaml. The Kotlin implementation tests the same values.
    private static readonly byte[] Fp = Convert.FromHexString("2e880d182d8edef4e90347f346c0e3f0c32629a3210d857bdef20c2326901ff5");
    private static readonly byte[] PcNonce = Convert.FromHexString("000102030405060708090a0b0c0d0e0f");
    private static readonly byte[] TvNonce = Convert.FromHexString("101112131415161718191a1b1c1d1e1f");

    [Fact]
    public void Code_matches_the_contract_test_vector()
        => Assert.Equal("955978", PairingCrypto.ComputeCode(Fp, PcNonce, TvNonce));

    [Fact]
    public void Commit_and_claim_hash_match_the_contract_test_vector()
    {
        Assert.Equal("fc2e2c73072bfa2bda03ff9307472debd3cc8105028a8a9e235e35ba8d2e37f4", PairingCrypto.Sha256Hex(TvNonce));
        var secret = Convert.FromHexString("202122232425262728292a2b2c2d2e2f303132333435363738393a3b3c3d3e3f");
        Assert.Equal("72dbb7336c76780023f83da4c355f2eeea85733b13d3477697917790c1229084", PairingCrypto.Sha256Hex(secret));
    }

    [Fact]
    public void Fingerprint_vector_is_sha256_of_the_test_certificate_label()
        => Assert.Equal("2e880d182d8edef4e90347f346c0e3f0c32629a3210d857bdef20c2326901ff5",
            PairingCrypto.Sha256Hex(Encoding.ASCII.GetBytes("lynk-test-certificate")));

    [Fact]
    public void A_different_certificate_yields_a_different_code()
    {
        var attacker = new byte[32]; attacker[0] = 1;
        Assert.NotEqual(PairingCrypto.ComputeCode(Fp, PcNonce, TvNonce), PairingCrypto.ComputeCode(attacker, PcNonce, TvNonce));
    }

    [Fact]
    public void Code_is_always_six_digits()
    {
        for (var i = 0; i < 200; i++)
        {
            var nonce = new byte[16]; nonce[0] = (byte)i;
            Assert.Matches(@"^\d{6}$", PairingCrypto.ComputeCode(Fp, nonce, TvNonce));
        }
    }

    [Theory]
    [InlineData("zz", 1, false)]
    [InlineData("AB", 1, false)] // upper case is not accepted
    [InlineData("ab", 2, false)]
    [InlineData("ab", 1, true)]
    [InlineData(null, 1, false)]
    public void TryParseHex_is_strict(string? value, int bytes, bool expected)
        => Assert.Equal(expected, PairingCrypto.TryParseHex(value, bytes, out _));

    [Fact]
    public void ComputeCode_rejects_wrong_lengths()
        => Assert.Throws<ArgumentException>(() => PairingCrypto.ComputeCode(new byte[31], PcNonce, TvNonce));
}
