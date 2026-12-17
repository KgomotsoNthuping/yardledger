namespace YardLedger.Api.Authentication;

public sealed class AuthSettings
{
    public const string Issuer = "YardLedger";
    public const string Audience = "YardLedger.Api";
    public string SigningKey { get; set; } = string.Empty;
}
