namespace TaskMap.Web.Security;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string SecretKey { get; set; } = string.Empty;
    public string Issuer { get; set; } = "TaskMap.Web";
    public string Audience { get; set; } = "TaskMap.Api";
    public int ExpirationMinutes { get; set; } = 60;
}
