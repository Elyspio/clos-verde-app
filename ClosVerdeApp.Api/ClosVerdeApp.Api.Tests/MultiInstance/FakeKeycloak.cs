using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ClosVerdeApp.Api.Tests.MultiInstance;

/// <summary>Minimal OIDC authority: publishes its signing key and issues the access tokens the API expects.</summary>
public sealed class FakeKeycloak : IAsyncDisposable
{
	public const string ClientId = "cv_test-front";

	private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "test-key" };
	private WebApplication? _app;

	public string Authority { get; private set; } = null!;

	public async Task StartAsync()
	{
		var builder = WebApplication.CreateSlimBuilder();
		builder.Logging.ClearProviders();
		builder.WebHost.UseUrls("http://127.0.0.1:0");
		_app = builder.Build();

		_app.MapGet("/.well-known/openid-configuration", () => Results.Json(new { issuer = Authority, jwks_uri = $"{Authority}/jwks" }));
		_app.MapGet("/jwks", () =>
		{
			var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(_key.Rsa.ExportParameters(false)) { KeyId = _key.KeyId });
			return Results.Json(new { keys = new[] { new { kty = jwk.Kty, kid = jwk.Kid, n = jwk.N, e = jwk.E, use = "sig", alg = "RS256" } } });
		});

		await _app.StartAsync();
		Authority = _app.Urls.Single();
	}

	public string CreateToken(Guid userId, string name, params string[] roles) =>
		new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
		{
			Issuer = Authority,
			Expires = DateTime.UtcNow.AddHours(1),
			Claims = new Dictionary<string, object>
			{
				["sub"] = userId.ToString(),
				["name"] = name,
				["azp"] = ClientId,
				["realm_access"] = new Dictionary<string, object> { ["roles"] = roles },
			},
			SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
		});

	public async ValueTask DisposeAsync()
	{
		if (_app is not null) await _app.DisposeAsync();
		_key.Rsa.Dispose();
	}
}
