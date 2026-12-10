using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;


namespace RaceResultClient;

/// <summary>
/// Core HTTP client for the RaceResult Web API.
/// Handles authentication, request building, and error propagation.
/// </summary>
public sealed class ApiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private string _sessionId = "0";

    /// <summary>
    /// Optional factory for custom exceptions. Receives the error message and HTTP status code.
    /// </summary>
    public Func<string, int, Exception>? ErrorFactory { get; set; }

    public ApiClient(string server, bool useHttps = true, string userAgent = "webapi/1.0")
        : this(server, useHttps, userAgent, handler: null)
    {
    }

    /// <summary>
    /// A client whose requests go through the caller's handler: one that decides where it may connect
    /// (an address a user typed, checked again when the connection is made), a proxy, a test double.
    /// The handler is disposed with this client.
    /// </summary>
    public ApiClient(string server, bool useHttps, string userAgent, HttpMessageHandler? handler)
    {
        var scheme = useHttps ? "https" : "http";
        _baseUrl = $"{scheme}://{server}";

        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: true);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        _http.Timeout = DefaultTimeout;
    }

    // ── Timeout ──────────────────────────────────────────────────────────────

    /// <summary>The request timeout a new client starts with, as in go-webapi.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The timeout for every following request. Set it before the first request:
    /// <see cref="HttpClient"/> refuses the change once a request has been sent.
    /// </summary>
    public TimeSpan Timeout
    {
        get => _http.Timeout;
        set => _http.Timeout = value;
    }

    // ── Authentication ───────────────────────────────────────────────────────

    /// <summary>How much earlier than its expiry a token counts as expired (go-webapi's <c>expiryDelta</c>).</summary>
    internal static readonly TimeSpan TokenExpiryDelta = TimeSpan.FromSeconds(10);

    private OAuthToken? _token;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    /// <summary>
    /// The token every request is authorized with, once <see cref="PublicEndpoints.LoginAsync"/> got one
    /// from <c>token/get</c>; refreshed with <c>token/refresh</c> when it expires. Assign one to resume a
    /// token obtained elsewhere (stored from an earlier login, say); <c>null</c> forgets it.
    /// </summary>
    public OAuthToken? Token
    {
        get => _token;
        set => _token = value;
    }

    /// <summary>Whether a token is held (go-webapi's <c>HasToken</c>).</summary>
    public bool HasToken => _token is not null;

    /// <summary>
    /// The session ID sent as the bearer token while no <see cref="Token"/> is held. A RACE RESULT server
    /// at the venue needs no login and takes the default, <c>"0"</c>. Assign one to use a session of the
    /// older <c>public/login</c>, which RaceResult retires online at the end of 2026.
    /// </summary>
    public string SessionId
    {
        get => _sessionId;
        set => _sessionId = string.IsNullOrEmpty(value) ? "0" : value;
    }

    /// <summary>
    /// The current token, refreshed first if it has expired (go-webapi's <c>GetToken</c>).
    /// Throws <see cref="InvalidOperationException"/> when no token is held.
    /// </summary>
    internal async Task<OAuthToken> GetTokenAsync(CancellationToken ct)
    {
        await _tokenLock.WaitAsync(ct);
        try
        {
            var token = _token ?? throw new InvalidOperationException("Not logged in: no token is held.");
            if (!token.IsExpired(DateTime.UtcNow))
                return token;

            // The refresh token is the credential here: the request goes without an Authorization header.
            var form = new FormUrlEncodedContent([new("refresh_token", token.RefreshToken)]);
            using var request = new HttpRequestMessage(HttpMethod.Post, BuildUrl(null, "token/refresh", null)) { Content = form };
            var bytes = await SendAsync(request, authorize: false, ct);
            return _token = Deserialize<OAuthToken>(bytes);
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private async Task<AuthenticationHeaderValue> AuthorizationAsync(CancellationToken ct)
    {
        if (_token is null)
            return new AuthenticationHeaderValue("Bearer", _sessionId);

        var token = await GetTokenAsync(ct);
        var type = string.IsNullOrEmpty(token.TokenType) ? "Bearer" : token.TokenType;
        return new AuthenticationHeaderValue(type, token.AccessToken);
    }

    // ── Endpoint group factories ─────────────────────────────────────────────

    public PublicEndpoints Public => new(this);
    public GeneralEndpoints General => new(this);
    public LocalServerEndpoints Local => new(this);

    public EventApiClient ForEvent(string eventId) => new(eventId, this);

    // ── HTTP primitives ───────────────────────────────────────────────────────

    internal async Task<byte[]> GetBytesAsync(string? eventId, string cmd,
        QueryParams? query = null, CancellationToken ct = default)
    {
        var url = BuildUrl(eventId, cmd, query);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        return await SendAsync(request, ct);
    }

    internal async Task<T> GetAsync<T>(string? eventId, string cmd,
        QueryParams? query = null, CancellationToken ct = default)
    {
        var bytes = await GetBytesAsync(eventId, cmd, query, ct);
        return Deserialize<T>(bytes);
    }

    internal async Task<byte[]> PostBytesAsync(string? eventId, string cmd,
        QueryParams? query, object? body, string contentType = "application/json",
        CancellationToken ct = default)
    {
        var url = BuildUrl(eventId, cmd, query);
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Content = BuildContent(body, contentType);
        return await SendAsync(request, ct);
    }

    internal async Task<T> PostAsync<T>(string? eventId, string cmd,
        QueryParams? query, object? body, string contentType = "application/json",
        CancellationToken ct = default)
    {
        var bytes = await PostBytesAsync(eventId, cmd, query, body, contentType, ct);
        return Deserialize<T>(bytes);
    }

    // fire-and-forget variants (discard response body)
    internal Task GetVoidAsync(string? eventId, string cmd,
        QueryParams? query = null, CancellationToken ct = default)
        => GetBytesAsync(eventId, cmd, query, ct);

    internal Task PostVoidAsync(string? eventId, string cmd,
        QueryParams? query, object? body, string contentType = "application/json",
        CancellationToken ct = default)
        => PostBytesAsync(eventId, cmd, query, body, contentType, ct);

    // ── Internals ─────────────────────────────────────────────────────────────

    private Task<byte[]> SendAsync(HttpRequestMessage request, CancellationToken ct)
        => SendAsync(request, authorize: true, ct);

    private async Task<byte[]> SendAsync(HttpRequestMessage request, bool authorize, CancellationToken ct)
    {
        if (authorize)
            request.Headers.Authorization = await AuthorizationAsync(ct);

        using var response = await _http.SendAsync(request, ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);

        if (response.StatusCode == HttpStatusCode.OK)
            return bytes;

        // Try to extract a structured error message from the JSON body
        var message = TryParseErrorMessage(bytes) ?? response.ReasonPhrase ?? "Unknown error";
        throw Error(message, (int)response.StatusCode);
    }

    /// <summary>The exception for an error: the caller's <see cref="ErrorFactory"/>, else an <see cref="ApiException"/>.</summary>
    internal Exception Error(string message, int statusCode)
        => ErrorFactory?.Invoke(message, statusCode) ?? new ApiException(message, statusCode);

    private static string? TryParseErrorMessage(byte[] bytes)
    {
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            if (doc.RootElement.TryGetProperty("Error", out var errorProp))
                return errorProp.GetString();
        }
        catch { /* fall through */ }
        return bytes.Length > 0 ? Encoding.UTF8.GetString(bytes) : null;
    }

    private string BuildUrl(string? eventId, string cmd, QueryParams? query)
    {
        var sb = new StringBuilder(_baseUrl);
        if (!string.IsNullOrEmpty(eventId))
            sb.Append("/_").Append(eventId);
        sb.Append("/api/").Append(cmd);
        if (query is { Count: > 0 })
            sb.Append('?').Append(query.ToQueryString());
        return sb.ToString();
    }

    private static HttpContent? BuildContent(object? body, string contentType)
    {
        if (body is null) return null;

        return body switch
        {
            byte[] bytes => new ByteArrayContent(bytes) { Headers = { ContentType = MediaTypeHeaderValue.Parse(contentType) } },
            string s => new StringContent(s, Encoding.UTF8, contentType),
            HttpContent hc => hc,
            _ => new StringContent(JsonSerializer.Serialize(body, JsonOptions.Default), Encoding.UTF8, "application/json")
        };
    }

    private static T Deserialize<T>(byte[] bytes)
    {
        // Plain string shortcut (avoids having to unwrap a JSON string)
        if (typeof(T) == typeof(string))
            return (T)(object)Encoding.UTF8.GetString(bytes);

        var value = JsonSerializer.Deserialize<T>(bytes, JsonOptions.Default);
        if (value is not null) return value;

        if (typeof(T).IsArray)
            return (T)(object)Array.CreateInstance(typeof(T).GetElementType()!, 0);

        throw new JsonException($"Deserialization returned null for type {typeof(T).Name}");
    }

    public void Dispose()
    {
        _http.Dispose();
        _tokenLock.Dispose();
    }
}