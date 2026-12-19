using System.Security.Cryptography;
using System.Text;
using CristoreServicesManagement.Application;

namespace CristoreServicesManagement.Infrastructure.SqlServer;

/// <summary>
/// Desktop-compatible protection of dbo.tblsmssettings.apikey: the same algorithm as desktop Security/AesEncryptionService
/// (AES-256-CBC, PKCS7, ASCII key and IV, Base64 output) so the desktop can still read keys saved from the web.
/// The key and IV are supplied from server secrets (DesktopCompatibility:SmsCipherKey / SmsCipherIv), never from source code.
/// Encrypt only: the web never decrypts or returns a stored key.
/// </summary>
public sealed class DesktopSecretProtector : IDesktopSecretProtector
{
    private readonly byte[]? key;
    private readonly byte[]? iv;

    public DesktopSecretProtector(string? cipherKey, string? cipherIv)
    {
        if (string.IsNullOrEmpty(cipherKey) || string.IsNullOrEmpty(cipherIv)) return;
        var k = Encoding.ASCII.GetBytes(cipherKey); var i = Encoding.ASCII.GetBytes(cipherIv);
        if (k.Length != 32 || i.Length != 16) throw new InvalidOperationException("DesktopCompatibility cipher key must be 32 ASCII characters and the IV 16.");
        (key, iv) = (k, i);
    }

    public bool Configured => key is not null;

    public string Protect(string plainText)
    {
        if (key is null || iv is null) throw new InvalidOperationException("The desktop-compatible SMS key cipher is not configured on the server.");
        using var aes = Aes.Create();
        aes.Key = key;
        return Convert.ToBase64String(aes.EncryptCbc(Encoding.ASCII.GetBytes(plainText), iv, PaddingMode.PKCS7));
    }
}
