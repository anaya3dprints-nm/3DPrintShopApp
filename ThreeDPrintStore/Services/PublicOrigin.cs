namespace ThreeDPrintStore.Services;

public static class PublicOrigin
{
    public static string? Get(IConfiguration configuration, IWebHostEnvironment environment)
    {
        // Check if running in GitHub Codespaces and construct the forwarding URL
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CODESPACES")) &&
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CODESPACE_NAME")) &&
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GITHUB_CODESPACES_PORT_FORWARDING_DOMAIN")))
        {
            var codespaceName = Environment.GetEnvironmentVariable("CODESPACE_NAME")!;
            var domain = Environment.GetEnvironmentVariable("GITHUB_CODESPACES_PORT_FORWARDING_DOMAIN")!;
            var port = configuration["Store:Port"] ?? "5143";
            var codespaceUrl = $"https://{codespaceName}-{port}.{domain}";
            
            if (Uri.TryCreate(codespaceUrl, UriKind.Absolute, out var uri))
                return uri.GetLeftPart(UriPartial.Authority);
        }
        
        // Fall back to configured PublicOrigin
        var value = configuration["Store:PublicOrigin"];
        if (!Uri.TryCreate(value, UriKind.Absolute, out var configUri) ||
            !string.IsNullOrEmpty(configUri.UserInfo) || configUri.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(configUri.Query) || !string.IsNullOrEmpty(configUri.Fragment) ||
            !(configUri.Scheme == Uri.UriSchemeHttps ||
              (environment.IsDevelopment() && configUri.Scheme == Uri.UriSchemeHttp && configUri.IsLoopback)))
            return null;
        return configUri.GetLeftPart(UriPartial.Authority);
    }
}
