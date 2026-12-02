using Google.Apis.Auth.OAuth2;

namespace WingBuildHandbook.Infrastructure.Embeddings;

public static class GoogleAccessToken
{
    private const string CloudPlatformScope = "https://www.googleapis.com/auth/cloud-platform";

    /// <summary>Access-token provider backed by Application Default Credentials (gcloud auth application-default login).</summary>
    public static Func<CancellationToken, Task<string>> FromAdc()
    {
        var credential = new Lazy<Task<GoogleCredential>>(async () =>
            (await GoogleCredential.GetApplicationDefaultAsync()).CreateScoped(CloudPlatformScope));

        return async ct => await ((ITokenAccess)await credential.Value).GetAccessTokenForRequestAsync(cancellationToken: ct);
    }
}
