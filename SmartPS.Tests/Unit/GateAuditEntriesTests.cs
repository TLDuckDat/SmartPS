using System.Text.Json;
using SmartPS.Services.GateControl;

namespace SmartPS.Tests.Unit;

public class GateAuditEntriesTests
{
    [Fact]
    public void BlacklistBlocked_is_a_denied_entry_about_the_plate()
    {
        var entry = GateAuditEntries.BlacklistBlocked("51f-123.45", "51F12345", hadValidTicket: true);

        Assert.Equal(AuditActions.GateBlacklistBlocked, entry.Action);
        Assert.Equal(AuditOutcome.Denied, entry.Outcome);
        Assert.Equal("LicensePlate", entry.EntityType);
        Assert.Equal("51F12345", entry.EntityId);
        Assert.Null(entry.Actor);
    }

    [Fact]
    public void BlacklistBlocked_details_hold_plates_and_ticket_flag_but_no_free_text_reason()
    {
        var entry = GateAuditEntries.BlacklistBlocked("51f-123.45", "51F12345", hadValidTicket: false);
        var json = JsonSerializer.Serialize(entry.Details);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("51f-123.45", root.GetProperty("LicensePlate").GetString());
        Assert.Equal("51F12345", root.GetProperty("NormalizedPlate").GetString());
        Assert.False(root.GetProperty("HadValidTicket").GetBoolean());
        Assert.DoesNotContain("Reason", json, StringComparison.OrdinalIgnoreCase);
    }
}
