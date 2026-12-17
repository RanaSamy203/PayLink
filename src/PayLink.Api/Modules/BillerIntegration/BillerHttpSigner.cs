using System.Security.Cryptography;
using System.Text;

namespace PayLink.Api.Modules.BillerIntegration;

public static class BillerHttpSigner
{
    public static string Sign(string secret, string body)
    {
        var bytes = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
