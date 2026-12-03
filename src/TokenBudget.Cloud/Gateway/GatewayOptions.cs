namespace TokenBudget.Cloud.Gateway;

/// <summary>Deployment-owned model and identity settings; never selected by a caller.</summary>
public sealed record GatewayOptions(Uri Endpoint, string Scope, string ManagedIdentityClientId, string Model, int MaxOutputTokens = 800)
{
    /// <summary>Require an explicit HTTPS endpoint and managed identity; no default public provider.</summary>
    public void Validate()
    {
        if (Endpoint is null || !Endpoint.IsAbsoluteUri || Endpoint.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(Endpoint.UserInfo) || !string.IsNullOrEmpty(Endpoint.Query) || !string.IsNullOrEmpty(Endpoint.Fragment) ||
            !Endpoint.AbsolutePath.EndsWith("/responses", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(Scope) || !Scope.EndsWith("/.default", StringComparison.Ordinal) ||
            !Guid.TryParse(ManagedIdentityClientId, out _) || string.IsNullOrWhiteSpace(Model) || Model.Length > 128 ||
            MaxOutputTokens is < 128 or > 2048)
        {
            throw new ArgumentException("Configure a valid HTTPS Responses endpoint, resource scope, user-assigned identity, model and output limit.");
        }
    }
}
