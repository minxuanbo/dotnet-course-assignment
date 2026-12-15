
using System.Text.Json;

internal sealed class AuthSecrets
{
    public string ConnectionString { get; init; } = "";
    public Dictionary<string, string> Passwords { get; init; } = [];

    public static AuthSecrets Read(string path, bool allowStandardInput = false)
    {
        try
        {
            var json = allowStandardInput && path == "-" ? Console.In.ReadToEnd() : File.ReadAllText(path);
            var secrets = JsonSerializer.Deserialize<AuthSecrets>(json);
            if (string.IsNullOrWhiteSpace(secrets?.ConnectionString))
                throw new InvalidOperationException("秘密文件缺少 ConnectionString。");
            return secrets;
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("秘密文件的 JSON 格式无效。");
        }
    }
}
