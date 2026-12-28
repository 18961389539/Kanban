using System.IO;
using System.Security.Cryptography;
using System.Text;
using LicenseManager.Localization;

namespace LicenseManager.Crypto;

/// <summary>
/// 正式授权的非对称签名密钥边界。
/// MainAPP 只包含公钥；签发端私钥保存在签发机的当前用户目录，不随发布包分发。
/// </summary>
public static class LicenseSigningKey
{
    private const string PrivateKeyFileName = "license-signing-key.pem";

    // SubjectPublicKeyInfo 编码的 P-256 公钥。公钥可以公开，私钥绝不写入客户端。
    private const string PublicKeyBase64 =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEQSmmWlNpsQ2UnVi90cKUvAOmdAy1CbynqbmzorrwwrMwsAKMVIo0pPODqNJducHfszlv9nvovp+N4EXJTULmnQ==";

    /// <summary>P-256 IEEE P1363 签名长度（r 和 s 各 32 字节）。</summary>
    public const int SignatureSize = 64;

    /// <summary>创建仅包含内置公钥的验签器。</summary>
    public static ECDsa CreateVerifier()
    {
        var verifier = ECDsa.Create();
        try
        {
            verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKeyBase64), out _);
            return verifier;
        }
        catch
        {
            verifier.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 从签发机当前用户的 AppData 加载私钥。
    /// 私钥只用于 LicenseIssuer，不应复制到 MainAPP 或发布包。
    /// </summary>
    public static ECDsa LoadSigner()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Kanban",
            PrivateKeyFileName);

        if (!File.Exists(path))
        {
            throw new InvalidOperationException(LicStrings.SigningKeyMissing(path));
        }

        var signer = ECDsa.Create();
        try
        {
            signer.ImportFromPem(File.ReadAllText(path, Encoding.ASCII));

            var expectedPublicKey = Convert.FromBase64String(PublicKeyBase64);
            var actualPublicKey = signer.ExportSubjectPublicKeyInfo();
            if (!CryptographicOperations.FixedTimeEquals(actualPublicKey, expectedPublicKey))
            {
                throw new InvalidOperationException(LicStrings.SigningKeyMismatch);
            }

            return signer;
        }
        catch (Exception ex)
        {
            signer.Dispose();
            throw new InvalidOperationException(LicStrings.SigningKeyLoadFailed(path), ex);
        }
    }
}