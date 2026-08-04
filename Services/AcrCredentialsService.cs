namespace AnimeShazam.Services;

public record AcrCredentials(string Host, string AccessKey, string AccessSecret);

public class AcrCredentialsService
{
    public const string DefaultHost = "https://identify-eu-west-1.acrcloud.com";

    private const string HostStorageKey   = "acr_host";
    private const string AccessKeyStorageKey    = "acr_access_key";
    private const string AccessSecretStorageKey = "acr_access_secret";

    public async Task<AcrCredentials?> GetAsync()
    {
        var host   = await SecureStorage.GetAsync(HostStorageKey);
        var key    = await SecureStorage.GetAsync(AccessKeyStorageKey);
        var secret = await SecureStorage.GetAsync(AccessSecretStorageKey);

        return string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(secret)
            ? null
            : new AcrCredentials(string.IsNullOrWhiteSpace(host) ? DefaultHost : host, key, secret);
    }

    public async Task<(string Host, string AccessKey, string AccessSecret)> GetRawAsync()
    {
        var host   = await SecureStorage.GetAsync(HostStorageKey) ?? DefaultHost;
        var key    = await SecureStorage.GetAsync(AccessKeyStorageKey) ?? string.Empty;
        var secret = await SecureStorage.GetAsync(AccessSecretStorageKey) ?? string.Empty;
        return (host, key, secret);
    }

    public async Task SaveAsync(string host, string accessKey, string accessSecret)
    {
        await SecureStorage.SetAsync(HostStorageKey, string.IsNullOrWhiteSpace(host) ? DefaultHost : host.Trim());
        await SecureStorage.SetAsync(AccessKeyStorageKey, accessKey.Trim());
        await SecureStorage.SetAsync(AccessSecretStorageKey, accessSecret.Trim());
    }
}
