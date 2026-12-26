using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace BragaDesk.Infrastructure.Identity;

/// <summary>
/// Raw refresh tokens are 32 random bytes (base64url). The database stores a SHA-256 hash: the raw value is
/// high-entropy, so a fast unsalted hash is enough, and a stolen table can't be replayed.
/// </summary>
public static class RefreshTokenHasher
{
    public const int TokenBytes = 32;

    /// <summary>Length of <see cref="Hash"/>'s output (hex SHA-256).</summary>
    public const int HashLength = 64;

    public static string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(TokenBytes));

    public static string Hash(string rawToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(rawToken);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));
    }
}
