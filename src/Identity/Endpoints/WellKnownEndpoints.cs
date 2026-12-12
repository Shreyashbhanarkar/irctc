using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using RailBook.BuildingBlocks.Auth;
using RailBook.Identity.Tokens;

namespace RailBook.Identity.Endpoints;

/// <summary>
/// Minimal OpenID discovery + JWKS so other services' JwtBearer handlers can
/// fetch the public signing keys. Internal: the gateway does not route these.
/// </summary>
public static class WellKnownEndpoints
{
    public static IEndpointRouteBuilder MapWellKnownEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/.well-known/openid-configuration", (HttpContext http, IOptions<AuthOptions> auth) =>
        {
            var baseUrl = $"{http.Request.Scheme}://{http.Request.Host}";
            return Results.Ok(new Dictionary<string, object>
            {
                ["issuer"] = auth.Value.Issuer,
                ["jwks_uri"] = $"{baseUrl}/.well-known/jwks.json",
                ["id_token_signing_alg_values_supported"] = new[] { SecurityAlgorithms.RsaSha256 },
            });
        }).ExcludeFromDescription();

        app.MapGet("/.well-known/jwks.json", (SigningKeyStore store) =>
        {
            var keys = store.ValidationKeys.Select(k =>
            {
                var p = k.Rsa.ExportParameters(includePrivateParameters: false);
                return new Dictionary<string, string>
                {
                    ["kty"] = "RSA",
                    ["use"] = "sig",
                    ["alg"] = SecurityAlgorithms.RsaSha256,
                    ["kid"] = k.KeyId,
                    ["n"] = Base64UrlEncoder.Encode(p.Modulus),
                    ["e"] = Base64UrlEncoder.Encode(p.Exponent),
                };
            });
            return Results.Ok(new { keys });
        }).ExcludeFromDescription();

        return app;
    }
}
