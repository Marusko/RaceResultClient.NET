using System.Net;
using System.Text;
using System.Text.Json;

namespace RaceResultClient.Tests;

/// <summary>
/// The event list as different servers write it: one value of an unexpected JSON type must not make the
/// whole list (and with it a caller's login) fail.
/// </summary>
public class EventListTests
{
    private sealed class OneAnswer(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
    }

    private static async Task<EventListItem[]> PublicList(string json)
    {
        using var client = new ApiClient("rr.test", useHttps: true, "test", new OneAnswer(json));
        return await client.Public.GetNextEventListAsync();
    }

    private static EventListItem Item(string field, string value)
        => JsonSerializer.Deserialize<EventListItem>($$"""{"ID":"1","{{field}}":{{value}}}""", JsonOptions.Default)!;

    /// <summary>The online server's answer of December 2026 (all values made up): a field twice, and new ones.</summary>
    [Fact]
    public async Task ReadsTheOnlineServersList()
    {
        var events = await PublicList("""
            [{"ID":"1001","UserID":7,"UserName":"timer","FileName":"1001.ses","FilePath":"","CheckedOut":false,
              "Participants":20,"NotActivated":7,"EventName":"Príklad behu® A","EventDate":"2030-01-04",
              "EventType":25,"EventLogo":"my\\súbor.png","EventType":25,"TestMode":true,"ModJobIDSettings":555}]
            """);

        var e = Assert.Single(events);
        Assert.Equal("1001", e.Id);
        Assert.Equal("1001.ses", e.FileName);
        Assert.Equal(20, e.Participants);
        Assert.Equal(7, e.NotActivated);
        Assert.Equal("2030-01-04", e.EventDate.ToString());
        Assert.Equal(25, (int)e.EventType);
        Assert.Equal("my\\súbor.png", e.EventLogo);
        Assert.True(e.TestMode);
        Assert.False(e.RegActive);
        Assert.Equal(555, e.ModJobIdSettings);
    }

    /// <summary>
    /// The online server's answer to this library's own request, December 2026 (all values made up):
    /// <c>RegActive</c> is <c>""</c> and an event of one day has <c>EventDate2</c> 0001-01-01.
    /// </summary>
    [Fact]
    public async Task ReadsTheAnswerToItsOwnRequest()
    {
        var events = await PublicList("""
            [{"ID":"1001","UserID":7,"UserName":"timer","FileName":"1001.ses","FilePath":"","CheckedOut":false,"Participants":10,
              "NotActivated":0,"EventName":"Príklad behu B","EventDate":"2030-01-01","EventDate2":"0001-01-01","EventLocation":"Mestečko",
              "EventCountry":703,"EventType":0,"RegActive":"","TestMode":false,"EventLogo":""},
             {"ID":"1002","UserID":7,"UserName":"timer","FileName":"1002.ses","FilePath":"","CheckedOut":false,"Participants":11,
              "NotActivated":1,"EventName":"Test\n","EventDate":"2030-01-03","EventDate2":"2030-01-04","EventLocation":"",
              "EventCountry":703,"EventType":25,"RegActive":"","TestMode":true,"EventLogo":"my\\\\logo.png"}]
            """);

        Assert.Equal(2, events.Length);
        Assert.All(events, e => Assert.False(e.RegActive));
        Assert.All(events, e => Assert.Equal(703, e.EventCountry));
        Assert.False(events[0].EventDate2.IsSet);
        Assert.Equal("Mestečko", events[0].EventLocation);
        Assert.Equal("2030-01-04", events[1].EventDate2.ToString());
        Assert.Equal(25, (int)events[1].EventType);
        Assert.Equal(1, events[1].NotActivated);
        Assert.True(events[1].TestMode);
    }

    /// <summary>What broke: <c>RegActive</c> as text. Every setting the list adds may be empty text.</summary>
    [Fact]
    public async Task ReadsSettingsSentAsText()
    {
        var events = await PublicList("""
            [{"ID":"1","CheckedOut":false,"EventName":"A","EventDate":"2030-01-01","EventDate2":"","EventLocation":"",
              "EventCountry":"","EventType":"","RegActive":"","TestMode":"","NotActivated":"","EventLogo":""},
             {"ID":"2","CheckedOut":false,"EventName":"B","EventDate":"2030-01-02","EventDate2":"2030-01-02","EventLocation":"X",
              "EventCountry":"703","EventType":"2","RegActive":"1","TestMode":"true","NotActivated":"3","EventLogo":""}]
            """);

        Assert.Equal(2, events.Length);
        Assert.False(events[0].RegActive);
        Assert.False(events[0].TestMode);
        Assert.Equal(0, events[0].EventCountry);
        Assert.True(events[1].RegActive);
        Assert.True(events[1].TestMode);
        Assert.Equal(703, events[1].EventCountry);
        Assert.Equal(2, (int)events[1].EventType);
        Assert.Equal(3, events[1].NotActivated);
    }

    /// <summary>A venue server's list, in both forms.</summary>
    [Fact]
    public async Task ReadsTheLocalServersList()
    {
        using var client = new ApiClient("rr.test", useHttps: false, "test", new OneAnswer("""
            [{"ID":"1","FileName":"a.ses","EventName":"A","EventDate":"2030-01-01","EventType":2,"CheckedOut":true,"Participants":5,"NotActivated":1,"EventLogo":""},
             {"ID":"2","FileName":"b.ses","EventName":"B","EventDate":"","EventType":"2","CheckedOut":"1","Participants":"5","NotActivated":"","EventLogo":""}]
            """));

        var events = await client.Local.GetEventListAsync();

        Assert.All(events, e =>
        {
            Assert.True(e.CheckedOut);
            Assert.Equal(5, e.Participants);
            Assert.Equal(2, (int)e.EventType);
        });
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("null", false)]
    [InlineData("1", true)]
    [InlineData("-1", true)]
    [InlineData("0", false)]
    [InlineData("\"\"", false)]
    [InlineData("\"0\"", false)]
    [InlineData("\"1\"", true)]
    [InlineData("\"True\"", true)]
    [InlineData("\"False\"", false)]
    [InlineData("\"no\"", false)]
    [InlineData("\"something\"", true)]
    [InlineData("{\"a\":[1]}", false)]
    public void AFlagIsReadFromAnyForm(string json, bool expected)
        => Assert.Equal(expected, Item("RegActive", json).RegActive);

    [Theory]
    [InlineData("703", 703)]
    [InlineData("703.0", 703)]
    [InlineData("\"703\"", 703)]
    [InlineData("\"\"", 0)]
    [InlineData("null", 0)]
    [InlineData("\"SVK\"", 0)]
    [InlineData("1e30", 0)]
    [InlineData("[1,2]", 0)]
    public void ANumberIsReadFromAnyForm(string json, int expected)
        => Assert.Equal(expected, Item("EventCountry", json).EventCountry);

    /// <summary>Written as before: booleans and numbers.</summary>
    [Fact]
    public void WritesPlainValues()
    {
        var json = JsonSerializer.Serialize(new EventListItem { RegActive = true, EventCountry = 703, EventType = (EventType)2 }, JsonOptions.Default);
        Assert.Contains("\"RegActive\":true", json);
        Assert.Contains("\"EventCountry\":703", json);
        Assert.Contains("\"EventType\":2", json);
    }
}
