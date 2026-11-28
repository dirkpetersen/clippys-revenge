using ClippysRevenge.Core;

namespace ClippysRevenge.Core.Tests;

public class OrgDomainsTests
{
    [Theory]
    [InlineData("bob@contoso.com", "me@contoso.com", null, true)]
    [InlineData("bob@eu.contoso.com", "me@contoso.com", null, true)]
    [InlineData("bob@contoso.com", "me@eu.contoso.com", null, false)]
    [InlineData("bob@fabrikam.com", "me@contoso.com", null, false)]
    [InlineData("helpdesk@shared.org", "me@contoso.com", "helpdesk@shared.org", true)]
    [InlineData("ME@Contoso.com ", "me@contoso.com", null, true)]
    [InlineData("me@contoso.com", " ME@Contoso.com ", null, true)]
    [InlineData("friend@gmail.com", "me@gmail.com", null, false)]
    [InlineData("me@gmail.com", "me@gmail.com", null, true)]
    [InlineData("/o=ExchangeLabs/ou=abc", "me@contoso.com", null, true)]
    [InlineData(null, "me@contoso.com", null, true)]
    [InlineData("bob@contoso.com", null, null, false)]
    public void IsInternal(string? address, string? own, string? mailbox, bool expected) =>
        Assert.Equal(expected, OrgDomains.IsInternal(address, own, mailbox));

    [Fact]
    public void IsExternal_NeedsSmtpAndNotInternal()
    {
        Assert.False(OrgDomains.IsExternal("/o=ExchangeLabs/ou=abc", "me@contoso.com", null));
        Assert.False(OrgDomains.IsExternal(null, "me@contoso.com", null));
        Assert.True(OrgDomains.IsExternal("bob@fabrikam.com", "me@contoso.com", null));
        Assert.False(OrgDomains.IsExternal("bob@contoso.com", "me@contoso.com", null));
    }

    [Theory]
    [InlineData("gmail.com", true)]
    [InlineData("mail.gmail.com", true)]
    [InlineData("gmx.net", true)]
    [InlineData("outlook.es", true)]
    [InlineData("yahoo.com.br", true)]
    [InlineData("GMAIL.COM.", true)]
    [InlineData("outlook.contoso.com", false)]
    [InlineData("contoso.com", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsConsumerDomain(string? domain, bool expected) =>
        Assert.Equal(expected, OrgDomains.IsConsumerDomain(domain));

    [Fact]
    public void ConsumerMailDomains_IsSameInstance() =>
        Assert.Same(OrgDomains.ConsumerMailDomains, DraftAttachmentPlan.ConsumerMailDomains);

    [Theory]
    [InlineData("contoso.com", "contoso.com")]
    [InlineData(" @Contoso.COM. ", "contoso.com")]
    [InlineData("bob@contoso.com", "contoso.com")]
    [InlineData("xn--bcher-kva.de", "xn--bcher-kva.de")]
    [InlineData("contoso", null)]
    [InlineData("-a.com", null)]
    [InlineData("a-.com", null)]
    [InlineData("a..com", null)]
    [InlineData("a_b.com", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void NormalizeDomain(string? input, string? expected) =>
        Assert.Equal(expected, OrgDomains.NormalizeDomain(input));

    [Fact]
    public void NormalizeDomain_TooLong()
    {
        var name = string.Join('.', Enumerable.Repeat(new string('a', 63), 3)) + "." + new string('b', 62); // 254 chars
        Assert.Equal(254, name.Length);
        Assert.Null(OrgDomains.NormalizeDomain(name));
    }
}
