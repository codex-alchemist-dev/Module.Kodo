using System.Security.Cryptography;

namespace Cdax.Kodo.Runtime;

/// <summary>
/// One signature algorithm for runtime records, behind an interface so the algorithm can change without touching the verifiers.
/// Implementations never throw for bad input; a malformed key or signature is a false result.
/// </summary>
public interface IRuntimeSignatureVerifier
{
    /// <summary>The algorithm name that a <see cref="TrustedKey"/> uses to select this verifier.</summary>
    string Algorithm { get; }

    /// <summary>True only when <paramref name="signature"/> is a valid signature of <paramref name="message"/> under <paramref name="publicKey"/>.</summary>
    bool Verify(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> publicKey);
}

/// <summary>
/// RSASSA-PKCS1-v1_5 with SHA-256, the algorithm doc 37 names for signed release manifests. Keys must be at least 2048 bits.
/// PROPOSED: Ed25519 was the default if doc 37 were silent, but it does not name one.
/// </summary>
public sealed class RsaPkcs1Sha256Verifier : IRuntimeSignatureVerifier
{
    /// <summary>The name a trust root uses for this algorithm.</summary>
    public const string AlgorithmName = "rsa-pkcs1-sha256";

    /// <summary>The smallest RSA key this verifier accepts.</summary>
    public const int MinimumKeySizeBits = 2048;

    /// <inheritdoc />
    public string Algorithm => AlgorithmName;

    /// <inheritdoc />
    public bool Verify(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> publicKey)
    {
        try
        {
            using RSA rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(publicKey, out _);
            if (rsa.KeySize < MinimumKeySizeBits)
            {
                return false;
            }

            return rsa.VerifyData(message, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}

/// <summary>
/// ECDSA over NIST P-256 with SHA-256, the algorithm of Identity's built-in signing key (doc 14, PROPOSED). The public key is
/// SubjectPublicKeyInfo DER and the signature is IEEE P1363 (<c>r || s</c>, 64 bytes). Any other curve is rejected.
/// </summary>
public sealed class EcdsaP256Sha256Verifier : IRuntimeSignatureVerifier
{
    /// <summary>The name a trust root uses for this algorithm.</summary>
    public const string AlgorithmName = "ecdsa-p256-sha256";

    private const int _signatureLength = 64;

    /// <inheritdoc />
    public string Algorithm => AlgorithmName;

    /// <inheritdoc />
    public bool Verify(ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> publicKey)
    {
        if (signature.Length != _signatureLength)
        {
            return false;
        }

        try
        {
            using ECDsa ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(publicKey, out _);
            if (ecdsa.KeySize != 256 || ecdsa.ExportParameters(false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
            {
                return false;
            }

            return ecdsa.VerifyData(message, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
