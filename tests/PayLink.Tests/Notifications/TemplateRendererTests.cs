using PayLink.Notifications.Domain;

namespace PayLink.Tests.Notifications;

public class TemplateRendererTests
{
    [Fact]
    public void Placeholders_AreReplaced()
    {
        var text = TemplateRenderer.Render(
            "Payment {reference} of {amount} EGP",
            new Dictionary<string, string> { ["reference"] = "PL-1", ["amount"] = "352.50" });

        Assert.Equal("Payment PL-1 of 352.50 EGP", text);
    }

    [Fact]
    public void UnknownPlaceholder_BecomesEmpty()
    {
        var text = TemplateRenderer.Render("Reason: {reason}.", new Dictionary<string, string>());

        Assert.Equal("Reason: .", text);
    }
}
