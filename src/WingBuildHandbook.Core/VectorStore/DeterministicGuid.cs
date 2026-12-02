using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace WingBuildHandbook.Core.VectorStore;

/// <summary>RFC 4122 name-based UUID (version 5, SHA-1) in a fixed project namespace. Same input → same id.</summary>
public static class DeterministicGuid
{
    private static readonly Guid Namespace = new("6f1c2a7e-3b7d-4c0a-9e2b-5d4e3c2b1a09");

    [SuppressMessage("Security", "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "RFC 4122 mandates SHA-1 for version 5 UUIDs; the hash derives an id, it protects nothing.")]
    public static Guid FromString(string name)
    {
        var namespaceBytes = Namespace.ToByteArray();
        SwapByteOrder(namespaceBytes);
        var nameBytes = Encoding.UTF8.GetBytes(name);

        var hash = SHA1.HashData([.. namespaceBytes, .. nameBytes]);
        var result = hash[..16];
        result[6] = (byte)((result[6] & 0x0F) | 0x50); // version 5
        result[8] = (byte)((result[8] & 0x3F) | 0x80); // RFC 4122 variant
        SwapByteOrder(result);
        return new Guid(result);
    }

    // Guid.ToByteArray() is little-endian for the first three fields; RFC byte order is big-endian.
    private static void SwapByteOrder(byte[] guid)
    {
        Array.Reverse(guid, 0, 4);
        Array.Reverse(guid, 4, 2);
        Array.Reverse(guid, 6, 2);
    }
}
