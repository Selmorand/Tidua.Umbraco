using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tidua.Umbraco;

/// <summary>
/// Pure HTML injection logic. Takes (html, fixes, profile) and returns the modified
/// HTML. No HTTP, no caching, no dependencies — easy to unit test.
/// </summary>
public static class TiduaInjector
{
    private static readonly Regex MetaDescriptionRegex = new(
        @"<meta[^>]+name=[""']description[""'][^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex OgTitleRegex = new(
        @"<meta[^>]+property=[""']og:title[""'][^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SafeJsonLdRegex = new(
        @"^<script\s+type=[""']application/ld\+json[""'][^>]*>[\s\S]*</script>\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SafeMetaRegex = new(
        @"^<meta\s[^>]+/?>$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Inject Tidua fixes and the Organization profile into the given HTML.
    /// Returns the modified HTML, or the original if no injection is possible
    /// (no &lt;/head&gt;, no data, etc.).
    /// </summary>
    /// <param name="html">Full HTML response body.</param>
    /// <param name="fixes">Approved fixes from /api/refactor.</param>
    /// <param name="profile">Site-wide profile from /api/refactor/profile.</param>
    /// <param name="result">Out: counters and any bridge error reasons, for diagnostics.</param>
    public static string Inject(
        string html,
        BridgeResponse? fixes,
        ProfileResponse? profile,
        out InjectionResult result)
    {
        result = new InjectionResult();

        if (string.IsNullOrEmpty(html) || !html.Contains("</head>", StringComparison.OrdinalIgnoreCase))
        {
            result.FixesError = "no-head-tag";
            return html;
        }

        if (fixes?.Error is { Length: > 0 }) result.FixesError = fixes.Error;
        if (profile?.Error is { Length: > 0 }) result.ProfileError = profile.Error;

        var injection = new StringBuilder();
        var newHtml = html;

        // ----- Per-page fixes -----
        if (fixes?.Fixes is { Count: > 0 })
        {
            result.FixCount = fixes.Fixes.Count;

            // Flatten all codeChanges across all fixes.
            var changes = fixes.Fixes
                .Where(f => f.CodeChanges is not null)
                .SelectMany(f => f.CodeChanges!)
                .Where(c => !string.IsNullOrEmpty(c.Code))
                .ToList();

            foreach (var change in changes)
            {
                var safe = SanitizeHeadFragment(change.Code!);
                if (string.IsNullOrEmpty(safe)) continue;

                result.CodeCount++;

                switch (change.Type)
                {
                    case "meta-description":
                        newHtml = ReplaceOrInsert(newHtml, MetaDescriptionRegex, safe);
                        result.MetaCount++;
                        break;

                    case "og-title":
                        newHtml = ReplaceOrInsert(newHtml, OgTitleRegex, safe);
                        result.OgCount++;
                        break;

                    case "json-ld":
                        injection.Append('\n').Append(safe);
                        result.JsonLdCount++;
                        break;

                    default:
                        // Unknown type — still inject if it looks like JSON-LD by content.
                        if (safe.Contains("application/ld+json", StringComparison.OrdinalIgnoreCase))
                        {
                            injection.Append('\n').Append(safe);
                            result.JsonLdCount++;
                        }
                        break;
                }
            }
        }

        // ----- Site-wide Organization from profile -----
        if (profile is { HasContent: true })
        {
            var orgBlock = BuildOrganizationJsonLd(profile);
            if (!string.IsNullOrEmpty(orgBlock))
            {
                injection.Append('\n').Append(orgBlock);
                result.HasProfile = true;
                result.JsonLdCount++;
            }
        }

        if (injection.Length > 0)
        {
            newHtml = InsertBeforeCloseHead(newHtml, injection.ToString());
        }

        return newHtml;
    }

    private static string ReplaceOrInsert(string html, Regex regex, string newTag)
    {
        return regex.IsMatch(html)
            ? regex.Replace(html, newTag, 1)
            : InsertBeforeCloseHead(html, "\n" + newTag);
    }

    private static string InsertBeforeCloseHead(string html, string fragment)
    {
        var idx = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return html;
        return html.Insert(idx, fragment + "\n");
    }

    private static string SanitizeHeadFragment(string code)
    {
        var trimmed = code.Trim();
        if (trimmed.Length == 0) return string.Empty;
        if (SafeJsonLdRegex.IsMatch(trimmed)) return trimmed;
        if (SafeMetaRegex.IsMatch(trimmed)) return trimmed;
        // Reject anything else — we never echo arbitrary HTML into <head>.
        return string.Empty;
    }

    private static string BuildOrganizationJsonLd(ProfileResponse profile)
    {
        var bp = profile.BusinessProfile;
        if (bp is null) return string.Empty;

        var org = new Dictionary<string, object>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Organization",
        };

        if (!string.IsNullOrWhiteSpace(profile.ProjectDomain))
            org["@id"] = $"https://{profile.ProjectDomain}/#organization";

        if (!string.IsNullOrWhiteSpace(profile.ProjectName))
            org["name"] = profile.ProjectName;

        if (!string.IsNullOrWhiteSpace(bp.Telephone)) org["telephone"] = bp.Telephone;
        if (!string.IsNullOrWhiteSpace(bp.Email)) org["email"] = bp.Email;
        if (!string.IsNullOrWhiteSpace(bp.LegalName)) org["legalName"] = bp.LegalName;
        if (!string.IsNullOrWhiteSpace(bp.FoundingDate)) org["foundingDate"] = bp.FoundingDate;

        if (bp.SameAs is { Count: > 0 })
            org["sameAs"] = bp.SameAs;

        var address = new Dictionary<string, object>();
        if (!string.IsNullOrWhiteSpace(bp.AddressLocality)) address["addressLocality"] = bp.AddressLocality;
        if (!string.IsNullOrWhiteSpace(bp.AddressRegion)) address["addressRegion"] = bp.AddressRegion;
        if (!string.IsNullOrWhiteSpace(bp.AddressCountry)) address["addressCountry"] = bp.AddressCountry;
        if (address.Count > 0)
        {
            address["@type"] = "PostalAddress";
            org["address"] = address;
        }

        // Need more than @context + @type to bother emitting.
        var meaningfulKeys = org.Keys.Where(k => k is not "@context" and not "@type" and not "@id").Count();
        if (meaningfulKeys == 0) return string.Empty;

        var json = JsonSerializer.Serialize(org, JsonOptions);
        return $"<script type=\"application/ld+json\">{json}</script>";
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };
}

/// <summary>Counters and error reasons captured during one Inject() call. Used for the debug comment.</summary>
public class InjectionResult
{
    public int FixCount { get; set; }
    public int CodeCount { get; set; }
    public int JsonLdCount { get; set; }
    public int MetaCount { get; set; }
    public int OgCount { get; set; }
    public bool HasProfile { get; set; }
    public string? FixesError { get; set; }
    public string? ProfileError { get; set; }
}
