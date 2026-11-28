namespace ClippysRevenge.Core;

/// <summary>SPEC 21.10 / 26.3: the one place for the internal/external rule, the consumer mail domains and
/// domain normalizing. Pure.</summary>
public static class OrgDomains
{
    /// <summary>SPEC 26.3 list: well-known consumer mail domains, never treated as the user's organization.</summary>
    public static readonly IReadOnlyList<string> ConsumerMailDomains =
    [
        "outlook.com", "hotmail.com", "live.com", "msn.com", "gmail.com", "googlemail.com", "yahoo.com",
        "icloud.com", "me.com", "aol.com", "proton.me", "protonmail.com", "web.de",
        "hotmail.co.uk", "hotmail.fr", "hotmail.de", "outlook.de", "outlook.fr", "live.co.uk", "live.de",
        "live.fr", "yahoo.co.uk", "yahoo.de", "yahoo.fr", "ymail.com", "rocketmail.com", "mail.com",
        "t-online.de", "qq.com", "163.com", "126.com", "yandex.ru", "yandex.com", "mail.ru",
        "comcast.net", "verizon.net", "att.net", "fastmail.com", "zoho.com",
    ];

    /// <summary>SPEC 26.3 rule: equals or is a subdomain of a listed domain, starts with "gmx.", or has the
    /// p.cc / p.co.cc / p.com.cc shape. Case-insensitive, one trailing '.' ignored. Null/blank gives false.</summary>
    public static bool IsConsumerDomain(string? domain)
    {
        if (string.IsNullOrWhiteSpace(domain)) return false;
        var d = domain.Trim().ToLowerInvariant();
        if (d.EndsWith('.')) d = d[..^1];
        if (d.Length == 0) return false;

        foreach (var c in ConsumerMailDomains)
            if (d == c || d.EndsWith("." + c, StringComparison.Ordinal)) return true;
        // gmx.com, gmx.net, gmx.de, ...
        if (d.StartsWith("gmx.", StringComparison.Ordinal)) return true;
        // Regional variants of the big providers: <name>.<cc>, <name>.co.<cc>, <name>.com.<cc> (exactly that
        // second-level shape, so outlook.<cc> is consumer but a corporate name like outlook.contoso.com is not).
        var parts = d.Split('.');
        if (parts.Length is < 2 or > 3 || parts[0] is not ("hotmail" or "outlook" or "live" or "yahoo")) return false;
        var cc = parts[^1];
        if (cc.Length != 2 || !char.IsAsciiLetter(cc[0]) || !char.IsAsciiLetter(cc[1])) return false;
        return parts.Length == 2 || parts[1] is "co" or "com";
    }

    /// <summary>The part after the last '@', trimmed, lower-case, one trailing '.' removed; null when there is no
    /// '@' or nothing after it.</summary>
    public static string? DomainOf(string? address)
    {
        if (address is null) return null;
        var at = address.LastIndexOf('@');
        if (at < 0) return null;
        var d = address[(at + 1)..].Trim().ToLowerInvariant();
        if (d.EndsWith('.')) d = d[..^1];
        return d.Length == 0 ? null : d;
    }

    /// <summary>SPEC 21.13 domain input: "contoso.com", "@contoso.com" or "bob@contoso.com" give "contoso.com".
    /// Null when the result isn't a valid host name.</summary>
    public static string? NormalizeDomain(string? input)
    {
        if (input is null) return null;
        var d = input.Trim();
        var at = d.LastIndexOf('@');
        if (at >= 0) d = d[(at + 1)..];
        d = d.Trim().ToLowerInvariant();
        if (d.EndsWith('.')) d = d[..^1];
        if (d.Length is < 1 or > 253) return null;

        var labels = d.Split('.');
        if (labels.Length < 2) return null;
        foreach (var l in labels)
        {
            if (l.Length is < 1 or > 63 || l[0] == '-' || l[^1] == '-') return null;
            foreach (var ch in l)
                if (!(ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')) return null;
        }
        return d;
    }

    /// <summary>SPEC 21.10 "Who gets a zone". True for an address that isn't SMTP, the own SMTP or the mailbox's
    /// SMTP, and an address in the own domain or a subdomain of it (unless the own domain is a consumer domain).</summary>
    public static bool IsInternal(string? address, string? ownSmtp, string? mailboxSmtp)
    {
        var a = address?.Trim();
        if (!MailAddresses.LooksLikeSmtp(a)) return true;

        var own = ownSmtp?.Trim();
        if (!string.IsNullOrEmpty(own) && a!.Equals(own, StringComparison.OrdinalIgnoreCase)) return true;
        var mb = mailboxSmtp?.Trim();
        if (!string.IsNullOrEmpty(mb) && a!.Equals(mb, StringComparison.OrdinalIgnoreCase)) return true;

        var od = DomainOf(ownSmtp);
        if (od is null) return false;
        if (IsConsumerDomain(od)) return false;
        var d = DomainOf(a);
        if (d is null) return false;
        return d == od || d.EndsWith("." + od, StringComparison.Ordinal);
    }

    /// <summary>A valid SMTP address that is not internal.</summary>
    public static bool IsExternal(string? address, string? ownSmtp, string? mailboxSmtp) =>
        MailAddresses.LooksLikeSmtp(address) && !IsInternal(address, ownSmtp, mailboxSmtp);
}
