using System.Text.Json;

namespace RaceResultClient;

// ── Public endpoints (login, event management, user rights) ───────────────────

/// <summary>
/// Endpoint group for server-level operations: authentication, event lifecycle, user rights.
/// </summary>
public sealed class PublicEndpoints(ApiClient client)
{
    /// <summary>
    /// Logs in with credentials, an API key or an RR user token: gets a token from <c>token/get</c>
    /// (RaceResult's authentication since November 2026) that every following request is authorized with,
    /// refreshed when it expires. The token is returned, and kept in <see cref="ApiClient.Token"/>.
    /// </summary>
    public async Task<OAuthToken> LoginAsync(LoginOptions options, CancellationToken ct = default)
    {
        client.Token = null; // a token held from before is neither sent nor refreshed for the login
        var form = new FormUrlEncodedContent(BuildLoginForm(options));
        var token = await client.PostAsync<OAuthToken>(null, "token/get",
            query: null, body: form,
            contentType: "application/x-www-form-urlencoded", ct);
        client.Token = token;
        return token;
    }

    /// <summary>
    /// The current token, refreshed with <c>token/refresh</c> first if it has expired (go-webapi's
    /// <c>GetToken</c>). Throws <see cref="InvalidOperationException"/> when not logged in.
    /// </summary>
    public Task<OAuthToken> GetTokenAsync(CancellationToken ct = default) => client.GetTokenAsync(ct);

    /// <summary>Whether a token is held (go-webapi's <c>HasToken</c>).</summary>
    public bool HasToken => client.HasToken;

    /// <summary>
    /// Forgets the token. A token has no session on the server to end (go-webapi dropped its <c>Logout</c>);
    /// only a session of the older <c>public/login</c> set in <see cref="ApiClient.SessionId"/> is ended
    /// with <c>public/logout</c>, as RaceResult's own JS client does.
    /// </summary>
    public async Task LogoutAsync(CancellationToken ct = default)
    {
        client.Token = null;
        if (client.SessionId == "0") return;
        await client.GetVoidAsync(null, "public/logout", ct: ct);
        client.SessionId = "0";
    }

    /// <summary>Returns a paged list of events for a given year and optional name filter.</summary>
    public Task<EventListItem[]> GetEventListAsync(int year, int limit = 20, string filter = "",
        CancellationToken ct = default)
        => client.GetAsync<EventListItem[]>(null, "public/eventlist",
            new QueryParams()
                .Add("year", year)
                .Add("filter", filter)
                .Add("limit", limit)
                .Add("addsettings", "EventName,EventDate,EventDate2,EventLocation,EventCountry,EventType,RegActive,TestMode,NotActivated,EventLogo"),
            ct);

    /// <summary>Returns a paged list of events in the past and optional name filter.</summary>
    public Task<EventListItem[]> GetPastEventListAsync(int limit = 20, string filter = "",
        CancellationToken ct = default)
        => client.GetAsync<EventListItem[]>(null, "public/eventlist",
            new QueryParams()
                .Add("dateTo", DateTime.Now.ToString("yyyy-MM-dd"))
                .Add("filter", filter)
                .Add("limit", limit)
                .Add("addsettings", "EventName,EventDate,EventDate2,EventLocation,EventCountry,EventType,RegActive,TestMode,NotActivated,EventLogo"),
            ct);

    /// <summary>Returns a paged list of events in the future and optional name filter.</summary>
    public Task<EventListItem[]> GetNextEventListAsync(int limit = 20, string filter = "",
        CancellationToken ct = default)
        => client.GetAsync<EventListItem[]>(null, "public/eventlist",
            new QueryParams()
                .Add("dateFrom", DateTime.Now.ToString("yyyy-MM-dd"))
                .Add("filter", filter)
                .Add("limit", limit)
                .Add("addsettings", "EventName,EventDate,EventDate2,EventLocation,EventCountry,EventType,RegActive,TestMode,NotActivated,EventLogo"),
            ct);

    /// <summary>
    /// Creates a new event (online server only) and returns an <see cref="EventApiClient"/> for it.
    /// <paramref name="copyMode"/> is go-webapi's <c>copyMode</c> (what to take over from
    /// <paramref name="copyOf"/>); it comes last here so that existing positional calls keep their meaning.
    /// </summary>
    public async Task<EventApiClient> CreateEventAsync(string name, DateTime date,
        int country = 0, int copyOf = 0, int templateId = 0, int mode = 0, int laps = 0,
        int copyMode = 0, CancellationToken ct = default)
    {
        var q = new QueryParams()
            .Add("name", name)
            .Add("date", date)
            .Add("country", country)
            .Add("copyOf", copyOf)
            .Add("copymode", copyMode)
            .Add("templateID", templateId)
            .Add("mode", mode)
            .Add("laps", laps);

        var eventId = await client.GetAsync<string>(null, "public/createevent", q, ct);
        return client.ForEvent(eventId);
    }

    /// <summary>Permanently deletes an event. Use with care.</summary>
    public Task DeleteEventAsync(string eventId, CancellationToken ct = default)
        => client.GetVoidAsync(null, "public/deleteevent",
            new QueryParams().Add("eventID", eventId), ct);

    /// <summary>Returns the currently authenticated user's info.</summary>
    public Task<UserInfo> GetUserInfoAsync(CancellationToken ct = default)
        => client.GetAsync<UserInfo>(null, "public/userinfo", ct: ct);

    /// <summary>The years the user has events in (RaceResult's own JS client; not in go-webapi).</summary>
    public Task<int[]> GetEventListYearsAsync(CancellationToken ct = default)
        => client.GetAsync<int[]>(null, "public/eventlist/years", ct: ct);

    /// <summary>The logged-in user's id (customer number) (RaceResult's own JS client; not in go-webapi).</summary>
    public Task<int> GetUserIdAsync(CancellationToken ct = default)
        => client.GetAsync<int>(null, "public/userid", ct: ct);

    /// <summary>Exchanges a session of the older <c>public/login</c> (<see cref="ApiClient.SessionId"/>) for a token.</summary>
    public Task<OAuthToken> TokenFromSessionAsync(CancellationToken ct = default)
        => client.GetAsync<OAuthToken>(null, "public/tokenfromsession", ct: ct);

    /// <summary>Lists users with access rights for an event.</summary>
    public Task<UserRight[]> GetUserRightsAsync(string eventId, CancellationToken ct = default)
        => client.GetAsync<UserRight[]>(null, "userrights/get",
            new QueryParams().Add("eventID", eventId), ct);

    /// <summary>Grants or updates access rights for a user on an event.</summary>
    public Task SaveUserRightsAsync(string eventId, string user, string rights,
        CancellationToken ct = default)
        => client.GetVoidAsync(null, "userrights/save",
            new QueryParams().Add("eventID", eventId).Add("user", user).Add("rights", rights), ct);

    /// <summary>Revokes access rights for a user on an event.</summary>
    public Task DeleteUserRightsAsync(string eventId, int userId, CancellationToken ct = default)
        => client.GetVoidAsync(null, "userrights/delete",
            new QueryParams().Add("eventID", eventId).Add("userID", userId), ct);

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static IEnumerable<KeyValuePair<string, string>> BuildLoginForm(LoginOptions o)
    {
        if (!string.IsNullOrEmpty(o.ApiKey))
            yield return new("apikey", o.ApiKey);
        if (!string.IsNullOrEmpty(o.User))
        {
            yield return new("user", o.User);
            yield return new("pw", o.Password ?? "");
        }
        if (!string.IsNullOrEmpty(o.SignInAs))
            yield return new("signinas", o.SignInAs);
        if (!string.IsNullOrEmpty(o.Totp))
            yield return new("totp", o.Totp);
        if (!string.IsNullOrEmpty(o.RrUserToken))
            yield return new("rruser_token", o.RrUserToken);
    }
}

// ── Local server endpoints (a RACE RESULT server at the venue) ────────────────

/// <summary>
/// Endpoint group of a RACE RESULT server running at the venue (not the cloud). It answers without a
/// login — its own start page lists the events with <c>local/eventlist</c>, while
/// <c>public/eventlist</c> asks it for a token it cannot make ("this server cannot create tokens").
/// Event endpoints (<see cref="ApiClient.ForEvent"/>) work there as usual, with the default session.
/// </summary>
public sealed class LocalServerEndpoints(ApiClient client)
{
    /// <summary>Every event on the server (the start page's list).</summary>
    public Task<LocalEventListItem[]> GetEventListAsync(CancellationToken ct = default)
        => client.GetAsync<LocalEventListItem[]>(null, "local/eventlist", ct: ct);
}

// ── General endpoints (fonts, version, translation) ──────────────────────────

/// <summary>
/// Endpoint group for server-wide utility endpoints.
/// </summary>
public sealed class GeneralEndpoints(ApiClient client)
{
    /// <summary>Returns a list of font names supported by the server.</summary>
    public Task<string[]> GetFontsAsync(CancellationToken ct = default)
        => client.GetAsync<string[]>(null, "fonts", ct: ct);

    /// <summary>Returns the web server application version string.</summary>
    public Task<string> GetAppVersionAsync(CancellationToken ct = default)
        => client.GetAsync<string>(null, "appversion", ct: ct);

    /// <summary>
    /// Translates a batch of field names or expressions.
    /// </summary>
    /// <param name="items">Items to translate.</param>
    /// <param name="fromEnglish">If true, translates from English to <paramref name="lang"/>; otherwise reverse.</param>
    /// <param name="lang">Target (or source) language code.</param>
    /// <param name="ct">Cancellation token</param>
    public Task<string[]> TranslateAsync(IEnumerable<string> items, bool fromEnglish,
        string lang, CancellationToken ct = default)
        => client.PostAsync<string[]>(null, "translate2",
            new QueryParams().Add("fromEnglish", fromEnglish).Add("lang", lang),
            items.ToArray(), ct: ct);

    /// <summary>Retrieves a single translation text item by name and language.</summary>
    public Task<string> GetLangItemAsync(string name, string lang, CancellationToken ct = default)
        => client.GetAsync<string>(null, "getlangitem",
            new QueryParams().Add("name", name).Add("lang", lang), ct);

    // RaceResult's own JS client (not in go-webapi):

    /// <summary>Every country RaceResult knows: its ISO number and its name in its own language.</summary>
    public async Task<(int IsoNo, string Name)[]> GetCountriesAsync(CancellationToken ct = default)
        => (await client.GetAsync<JsonElement[][]>(null, "information/countries", ct: ct))
            .Select(r => (r[0].GetInt32(), r[1].GetString() ?? "")).ToArray();

    /// <summary>A country found by its name, code or number.</summary>
    public Task<CountryInfo> GetCountryAsync(string find, CancellationToken ct = default)
        => client.GetAsync<CountryInfo>(null, "information/country", new QueryParams().Add("find", find), ct);

    /// <summary>RaceResult's user interface texts in a language (e.g. <c>"de"</c>).</summary>
    public Task<Translation[]> GetTranslationsAsync(string language, CancellationToken ct = default)
        => client.GetAsync<Translation[]>(null, "gettranslations", new QueryParams().Add("language", language), ct);
}