using System.Security.Cryptography;

namespace StarSeagulls.Publisher;

public static class Signing
{
    public static SignedEnvelope Sign(byte[] payload, string keyId, ECDsa key)
    {
        Builder.RequireText(keyId);
        if (key.KeySize != 256) throw new PublisherException("Clé ECDSA P-256 requise.");
        return new("ECDSA-P256-SHA256-P1363", keyId, Convert.ToBase64String(payload),
            Convert.ToBase64String(key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)));
    }
    public static byte[] Verify(SignedEnvelope envelope, string keyId, ECDsa trustedKey)
    {
        if (envelope.Algorithm != "ECDSA-P256-SHA256-P1363" || envelope.KeyId != keyId || trustedKey.KeySize != 256) throw new PublisherException("Algorithme ou identité de clé non approuvé.");
        var bytes = Convert.FromBase64String(envelope.Payload);
        if (!trustedKey.VerifyData(bytes, Convert.FromBase64String(envelope.Signature), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) throw new PublisherException("Signature invalide.");
        return bytes;
    }
}
