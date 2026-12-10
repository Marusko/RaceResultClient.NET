using System.Net;
using System.Text;

namespace RaceResultClient.Tests;

/// <summary>The token authentication go-webapi moved to in November 2026, against a stand-in server.</summary>
public class AuthTests
{
    /// <summary>Answers each request with the next canned reply and keeps what was asked.</summary>
    private sealed class FakeServer(params string[] replies) : HttpMessageHandler
    {
        private readonly Queue<string> _replies = new(replies);
        public List<(string Path, string? Authorization, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add((request.RequestUri!.AbsolutePath, request.Headers.Authorization?.ToString(), body));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(_replies.Count > 0 ? _replies.Dequeue() : "[]", Encoding.UTF8, "application/json")
            };
        }
    }

    private static string TokenJson(string access, string refresh, DateTime expiryUtc)
        => $$"""{"access_token":"{{access}}","token_type":"Bearer","refresh_token":"{{refresh}}","expiry":"{{expiryUtc:yyyy-MM-ddTHH:mm:ssZ}}"}""";

    [Fact]
    public async Task WithoutLoginTheDefaultSessionIsSent()
    {
        var server = new FakeServer("[]");
        using var client = new ApiClient("rr.test", useHttps: true, "test", server);

        await client.Local.GetEventListAsync();

        Assert.Equal("Bearer 0", server.Requests[0].Authorization);
    }

    [Fact]
    public async Task LoginGetsATokenAndSendsIt()
    {
        var server = new FakeServer(TokenJson("A1", "R1", DateTime.UtcNow.AddHours(1)), "[]");
        using var client = new ApiClient("rr.test", useHttps: true, "test", server);

        var token = await client.Public.LoginAsync(new LoginOptions { ApiKey = "key" });
        await client.Public.GetUserRightsAsync("123");

        Assert.Equal("/api/token/get", server.Requests[0].Path);
        Assert.Equal("apikey=key", server.Requests[0].Body);
        Assert.Equal("A1", token.AccessToken);
        Assert.True(client.Public.HasToken);
        Assert.Equal("Bearer A1", server.Requests[1].Authorization);
    }

    [Fact]
    public async Task AnExpiredTokenIsRefreshedFirst()
    {
        var server = new FakeServer(TokenJson("A2", "R2", DateTime.UtcNow.AddHours(1)), "[]");
        using var client = new ApiClient("rr.test", useHttps: true, "test", server)
        {
            Token = new OAuthToken { AccessToken = "A1", TokenType = "Bearer", RefreshToken = "R1", Expiry = DateTime.UtcNow.AddSeconds(5) }
        };

        await client.Public.GetUserRightsAsync("123");

        Assert.Equal("/api/token/refresh", server.Requests[0].Path);
        Assert.Equal("refresh_token=R1", server.Requests[0].Body);
        Assert.Null(server.Requests[0].Authorization);
        Assert.Equal("Bearer A2", server.Requests[1].Authorization);
        Assert.Equal("R2", client.Token!.RefreshToken);
    }

    [Fact]
    public void GoZeroTimeNeverExpires()
    {
        var token = new OAuthToken { AccessToken = "A", Expiry = new DateTime(1, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
        Assert.False(token.IsExpired(DateTime.UtcNow));
        Assert.True(token.IsValid());
    }

    [Fact]
    public async Task LogoutForgetsTheTokenWithoutCallingTheServer()
    {
        var server = new FakeServer();
        using var client = new ApiClient("rr.test", useHttps: true, "test", server)
        {
            Token = new OAuthToken { AccessToken = "A1" }
        };

        await client.Public.LogoutAsync();

        Assert.False(client.HasToken);
        Assert.Empty(server.Requests);
    }
}
