using System.Security.Cryptography;
using System.Text;
using GrampsWeb.Mcp.Config;

namespace GrampsWeb.Mcp.Auth;

internal sealed class ApiKeyValidator
{
    private readonly byte[][] _keyHashes;

    public ApiKeyValidator(McpAuthConfig config)
    {
        _keyHashes = config.ApiKeys
            .Select(key => SHA256.HashData(Encoding.UTF8.GetBytes(key)))
            .ToArray();
    }

    /// <summary>
    /// The 1-based position of the configured key that <paramref name="presented"/> matches, or 0 when it matches
    /// none. Every key is compared, so the time taken does not tell which one matched.
    /// </summary>
    public int Match(string presented)
    {
        if (string.IsNullOrEmpty(presented))
        {
            return 0;
        }

        var presentedHash = SHA256.HashData(Encoding.UTF8.GetBytes(presented));
        var match = 0;
        for (var i = 0; i < _keyHashes.Length; i++)
        {
            if (CryptographicOperations.FixedTimeEquals(presentedHash, _keyHashes[i]) && match == 0)
            {
                match = i + 1;
            }
        }

        return match;
    }
}
