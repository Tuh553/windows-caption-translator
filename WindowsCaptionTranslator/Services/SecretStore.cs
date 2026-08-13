using System.Security.Cryptography;
using System.Text;

namespace WindowsCaptionTranslator.Services;

public sealed class SecretStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("WindowsCaptionTranslator:v1");

    public SecretStore(string rootDirectory)
    {
        RootDirectory = rootDirectory;
    }

    public string RootDirectory { get; }

    public string SecretPath => Path.Combine(RootDirectory, "secrets.dat");

    public string? LoadApiKey()
    {
        if (!File.Exists(SecretPath))
        {
            return null;
        }

        var protectedBytes = File.ReadAllBytes(SecretPath);
        var plainBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(plainBytes);
    }

    public void SaveApiKey(string? apiKey)
    {
        Directory.CreateDirectory(RootDirectory);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            if (File.Exists(SecretPath))
            {
                File.Delete(SecretPath);
            }

            return;
        }

        var plainBytes = Encoding.UTF8.GetBytes(apiKey.Trim());
        try
        {
            var protectedBytes = ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);
            var temporaryPath = SecretPath + ".tmp";
            File.WriteAllBytes(temporaryPath, protectedBytes);
            File.Move(temporaryPath, SecretPath, true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }
}
