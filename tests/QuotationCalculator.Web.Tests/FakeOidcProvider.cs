using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace QuotationCalculator.Web.Tests;

/// <summary>
/// A fake OpenID Connect provider for tests, in the style of Keycloak: discovery, a key set from a generated RSA key,
/// a token endpoint and signed tokens. The app reaches it through its back-channel handler, so there is no network.
/// </summary>
public sealed class FakeOidcProvider : HttpMessageHandler
{
    public const string Issuer = "http://auth.example.test/realms/suite";
    public const string ClientId = "quotation-calculator";
    public const string ClientSecret = "test-client-secret";
    public const string PublicUrl = "http://quotes.example.test";
    public const string AuthorizationEndpoint = Issuer + "/protocol/openid-connect/auth";
    public const string EndSessionEndpoint = Issuer + "/protocol/openid-connect/logout";

    private const string TokenEndpoint = Issuer + "/protocol/openid-connect/token";
    private const string JwksUri = Issuer + "/protocol/openid-connect/certs";

    private readonly RSA key = RSA.Create(2048);
    private readonly RSA unknownKey = RSA.Create(2048);
    private readonly ConcurrentDictionary<string, (string IdToken, string Challenge)> codes = new();
    private readonly ConcurrentDictionary<string, string> refreshTokens = new();
    private int issuedCount;
    private int refreshes;
    private int keyRequests;

    /// <summary>How many times the app has fetched the signing keys.</summary>
    public int KeyRequests => Volatile.Read(ref keyRequests);

    /// <summary>When true, every request fails as if the provider were down.</summary>
    public bool Unreachable { get; set; }

    /// <summary>The audience of the access tokens: by default the app and Price List Builder, where the person has roles.</summary>
    public string[] AccessAudiences { get; set; } = [ClientId, "price-list-builder"];

    /// <summary>Lifetime of the access tokens, in seconds.</summary>
    public int AccessTokenSeconds { get; set; } = 300;

    /// <summary>When true, the token endpoint refuses every refresh token (invalid_grant), as after the session ended.</summary>
    public bool RefuseRefresh { get; set; }

    /// <summary>How long a refresh takes, to let parallel calls meet.</summary>
    public TimeSpan RefreshDelay { get; set; }

    /// <summary>The number of successful refreshes.</summary>
    public int Refreshes => refreshes;

    /// <summary>The access tokens issued so far, the last one last.</summary>
    public ConcurrentQueue<string> AccessTokens { get; } = new();

    /// <summary>The settings that turn single sign-on on with this provider.</summary>
    public static Dictionary<string, string> Settings(bool localLogin) => new()
    {
        ["OIDC_ISSUER"] = Issuer,
        ["OIDC_CLIENT_SECRET"] = ClientSecret,
        ["OIDC_PROVIDER_NAME"] = "JSP-IT Business Suite",
        ["AUTH_LOCAL_LOGIN"] = localLogin ? "true" : "false",
        ["PUBLIC_URL"] = PublicUrl,
        ["SUITE_URL"] = "http://suite.example.test",
    };

    /// <summary>Typical claims of a person with roles for a client.</summary>
    public static Dictionary<string, object?> Person(string subject, string email, params string[] roles) => new()
    {
        ["sub"] = subject,
        ["email"] = email,
        ["email_verified"] = true,
        ["name"] = "Test " + subject,
        ["aud"] = ClientId,
        ["azp"] = ClientId,
        ["resource_access"] = new Dictionary<string, object> { [ClientId] = new Dictionary<string, object> { ["roles"] = roles } },
    };

    /// <summary>A token signed with the published key. Fills in iss, iat and exp when they are missing.</summary>
    public string Sign(Dictionary<string, object?> claims) => Sign(claims, key, "test-key");

    /// <summary>A token signed with a key that the provider does not publish.</summary>
    public string SignWithUnknownKey(Dictionary<string, object?> claims) => Sign(claims, unknownKey, "unknown-key");

    /// <summary>A token with the published key id but signed with another key.</summary>
    public string SignWithBadSignature(Dictionary<string, object?> claims) => Sign(claims, unknownKey, "test-key");

    /// <summary>Makes the token endpoint answer a new code with the ID token, once, for the given PKCE challenge.</summary>
    public string IssueCode(string idToken, string codeChallenge)
    {
        var code = Guid.NewGuid().ToString("N");
        codes[code] = (idToken, codeChallenge);
        return code;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Unreachable)
        {
            throw new HttpRequestException("The test provider is unreachable.");
        }

        var url = request.RequestUri!.GetLeftPart(UriPartial.Path);
        if (request.Method == HttpMethod.Get && url == Issuer + "/.well-known/openid-configuration")
        {
            return Json(new Dictionary<string, object>
            {
                ["issuer"] = Issuer,
                ["authorization_endpoint"] = AuthorizationEndpoint,
                ["token_endpoint"] = TokenEndpoint,
                ["jwks_uri"] = JwksUri,
                ["end_session_endpoint"] = EndSessionEndpoint,
                ["response_types_supported"] = new[] { "code" },
                ["subject_types_supported"] = new[] { "public" },
                ["id_token_signing_alg_values_supported"] = new[] { "RS256" },
                ["code_challenge_methods_supported"] = new[] { "S256" },
            });
        }

        if (request.Method == HttpMethod.Get && url == JwksUri)
        {
            Interlocked.Increment(ref keyRequests);
            var p = key.ExportParameters(false);
            return Json(new
            {
                keys = new[]
                {
                    new { kty = "RSA", use = "sig", alg = "RS256", kid = "test-key", n = Base64UrlEncoder.Encode(p.Modulus), e = Base64UrlEncoder.Encode(p.Exponent) },
                },
            });
        }

        if (request.Method == HttpMethod.Post && url == TokenEndpoint)
        {
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
            string Field(string name) => form.TryGetValue(name, out var v) ? v.ToString() : string.Empty;
            if (Field("grant_type") == "refresh_token")
            {
                await Task.Delay(RefreshDelay, cancellationToken);
                // Refresh tokens are single use, as with Keycloak's "revoke refresh token" setting.
                if (RefuseRefresh || Field("client_id") != ClientId || Field("client_secret") != ClientSecret
                    || !refreshTokens.TryRemove(Field("refresh_token"), out var subject))
                {
                    return Json(new { error = "invalid_grant" }, HttpStatusCode.BadRequest);
                }

                Interlocked.Increment(ref refreshes);
                return Json(Tokens(subject, idToken: null));
            }

            var known = codes.TryRemove(Field("code"), out var issued);
            var valid = known && Field("grant_type") == "authorization_code"
                && Field("client_id") == ClientId && Field("client_secret") == ClientSecret
                && Field("redirect_uri") == PublicUrl + "/auth/oidc/callback"
                && Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(Field("code_verifier")))) == issued.Challenge;
            if (!valid)
            {
                return Json(new { error = "invalid_grant" }, HttpStatusCode.BadRequest);
            }

            var sub = new JsonWebToken(issued.IdToken).Subject;
            return Json(Tokens(sub, issued.IdToken));
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            key.Dispose();
            unknownKey.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>A token response with a signed access token and a new single-use refresh token.</summary>
    private Dictionary<string, object> Tokens(string subject, string? idToken)
    {
        var n = Interlocked.Increment(ref issuedCount);
        var access = Sign(new Dictionary<string, object?>
        {
            ["sub"] = subject,
            ["aud"] = AccessAudiences,
            ["azp"] = ClientId,
            ["jti"] = "access-" + n,
            ["exp"] = DateTimeOffset.UtcNow.AddSeconds(AccessTokenSeconds).ToUnixTimeSeconds(),
        });
        var refresh = "refresh-" + n + "-" + Guid.NewGuid().ToString("N");
        refreshTokens[refresh] = subject;
        AccessTokens.Enqueue(access);
        var response = new Dictionary<string, object>
        {
            ["access_token"] = access,
            ["token_type"] = "Bearer",
            ["expires_in"] = AccessTokenSeconds,
            ["refresh_token"] = refresh,
            ["refresh_expires_in"] = 1800,
        };
        if (idToken is not null)
        {
            response["id_token"] = idToken;
        }

        return response;
    }

    private static string Sign(Dictionary<string, object?> claims, RSA rsa, string keyId)
    {
        var now = DateTimeOffset.UtcNow;
        var full = new Dictionary<string, object?>
        {
            ["iss"] = Issuer,
            ["iat"] = now.ToUnixTimeSeconds(),
            ["exp"] = now.AddMinutes(5).ToUnixTimeSeconds(),
        };
        foreach (var (name, value) in claims)
        {
            full[name] = value;
        }

        var credentials = new SigningCredentials(new RsaSecurityKey(rsa) { KeyId = keyId }, SecurityAlgorithms.RsaSha256);
        return new JsonWebTokenHandler().CreateToken(JsonSerializer.Serialize(full), credentials);
    }

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };
}
