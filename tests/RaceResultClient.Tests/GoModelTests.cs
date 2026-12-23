using System.Text.Json;
using System.Text.Json.Nodes;

namespace RaceResultClient.Tests;

/// <summary>go-model's fields no recorded answer has yet, in the JSON Go writes.</summary>
public class GoModelTests
{
    [Fact]
    public void KioskWithACertificateSetStepRoundTrips()
    {
        const string json = """
            {"Name":"K","Key":"","Enabled":true,"EnabledFrom":"","EnabledTo":"","TransponderMode":0,"AcceptedTransponders":0,
             "IgnoreBibRanges":false,"AutoFinish":false,"IdleTimeout":0,"Fullscreen":false,"SearchScanDevice":true,"CSS":"","Title":"",
             "Steps":[{"Type":"certificateset","Label":"","Title":"","Text":"","OnlyShowIf":"","DisplayFields":null,
               "CertificateSets":[{"Name":"All","Inactive":false,"Contest":1,"Mode":"showprint","Printer":"<Select>","Flags":["NoAutoRotate"]}],
               "NoCertificateText":"\"none\"","Settings":null}],"AfterSave":[]}
            """;

        var kiosk = JsonSerializer.Deserialize<Kiosk>(json, Fixtures.Strict)!;

        var step = Assert.Single(kiosk.Steps);
        Assert.Equal(KioskStepType.CertificateSet, step.Type);
        var set = Assert.Single(step.CertificateSets!);
        Assert.Equal(KioskCertificateMode.ShowPrint, set.Mode);
        Assert.Equal(KioskPrinter.Select, set.Printer);
        Assert.Equal([KioskPrintFlag.NoAutoRotate], set.Flags!);
        Assert.Empty(Fixtures.Diff(JsonNode.Parse(json), JsonSerializer.SerializeToNode(kiosk, JsonOptions.Default)));
    }

    /// <summary>As Go's <c>omitempty</c>: an older server is not sent the certificate step's fields.</summary>
    [Fact]
    public void ASearchStepLeavesOutTheCertificateFields()
    {
        var json = JsonSerializer.Serialize(new KioskStep { Type = KioskStepType.Search }, JsonOptions.Default);
        Assert.DoesNotContain("CertificateSets", json);
        Assert.DoesNotContain("NoCertificateText", json);
    }

    [Theory]
    [InlineData("\"EventID\":42,", 42)]
    [InlineData("", 0)]
    public void UserRightReadsItsEvent(string field, int expected)
    {
        var right = JsonSerializer.Deserialize<UserRight>(
            $$"""{{{field}}"UserID":1,"UserName":"u","UserPic":"","Rights":{"*":[]},"Only2FA":false,"AllowAPIKey":true,"Expires":"0001-01-01T00:00:00Z"}""",
            Fixtures.Strict)!;
        Assert.Equal(expected, right.EventId);
        Assert.Equal(1, right.UserId);
    }

    [Fact]
    public void WebHookTypeParticipantDeletedIsFive() => Assert.Equal(5, (int)WebHookType.ParticipantDeleted);
}
