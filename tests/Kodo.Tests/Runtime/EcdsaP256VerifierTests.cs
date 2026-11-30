using System.Security.Cryptography;
using System.Text;
using Cdax.Kodo.Runtime;

namespace Cdax.Kodo.Tests.Runtime;

public sealed class EcdsaP256VerifierTests
{
    private static readonly byte[] _message = Encoding.UTF8.GetBytes("""{"slotId":"slot-a"}""");

    private static byte[] Sign(ECDsa key, byte[] message) =>
        key.SignData(message, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    [Fact]
    public void A_valid_signature_verifies_and_a_changed_message_does_not()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        EcdsaP256Sha256Verifier verifier = new();
        byte[] signature = Sign(key, _message);

        Assert.Equal("ecdsa-p256-sha256", verifier.Algorithm);
        Assert.True(verifier.Verify(_message, signature, key.ExportSubjectPublicKeyInfo()));
        Assert.False(verifier.Verify(Encoding.UTF8.GetBytes("other"), signature, key.ExportSubjectPublicKeyInfo()));
    }

    [Fact]
    public void Another_key_a_wrong_length_signature_and_garbage_are_false_never_a_throw()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using ECDsa other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        EcdsaP256Sha256Verifier verifier = new();
        byte[] signature = Sign(key, _message);

        Assert.False(verifier.Verify(_message, signature, other.ExportSubjectPublicKeyInfo()));
        Assert.False(verifier.Verify(_message, signature.AsSpan(0, 63), key.ExportSubjectPublicKeyInfo()));
        Assert.False(verifier.Verify(_message, key.SignData(_message, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence), key.ExportSubjectPublicKeyInfo()));
        Assert.False(verifier.Verify(_message, signature, [1, 2, 3]));
        Assert.False(verifier.Verify(_message, [], key.ExportSubjectPublicKeyInfo()));
    }

    [Fact]
    public void A_key_on_another_curve_is_refused()
    {
        using ECDsa p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        EcdsaP256Sha256Verifier verifier = new();

        Assert.False(verifier.Verify(_message, Sign(p384, _message).AsSpan(0, 64), p384.ExportSubjectPublicKeyInfo()));
    }

    [Fact]
    public void The_checker_selects_the_ecdsa_verifier_by_the_trusted_keys_algorithm()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        DateTimeOffset now = RuntimeTestSigning.Now;
        RuntimeTrustRoot trust = new([new TrustedKey("update-1", EcdsaP256Sha256Verifier.AlgorithmName, key.ExportSubjectPublicKeyInfo(), now.AddDays(-1), now.AddDays(1))]);
        RuntimeSignatureChecker checker = new(trust);
        string signature = Convert.ToBase64String(Sign(key, _message));

        Assert.Equal(RuntimeSignatureStatus.Valid, checker.Check(_message, "update-1", signature, now));
        Assert.NotEqual(RuntimeSignatureStatus.Valid, checker.Check(Encoding.UTF8.GetBytes("x"), "update-1", signature, now));
    }
}
