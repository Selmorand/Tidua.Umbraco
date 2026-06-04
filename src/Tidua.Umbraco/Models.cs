using System.Text.Json.Serialization;

namespace Tidua.Umbraco;

/// <summary>
/// Top-level bridge response from GET /api/refactor?url=...&amp;key=...
/// Only the fields the middleware actually uses are bound.
/// </summary>
public class BridgeResponse
{
    [JsonPropertyName("fixes")]
    public List<FixDto>? Fixes { get; set; }

    /// <summary>Bridge error message (4xx / 5xx responses).</summary>
    [JsonPropertyName("error")]
    public string? Error { get; set; }
}

public class FixDto
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("codeChanges")]
    public List<CodeChangeDto>? CodeChanges { get; set; }

    [JsonPropertyName("advisory")]
    public bool Advisory { get; set; }
}

public class CodeChangeDto
{
    /// <summary>One of: json-ld, meta-description, og-title, html, dom, text.</summary>
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    /// <summary>The literal HTML to inject (full &lt;script&gt; or &lt;meta&gt; tag).</summary>
    [JsonPropertyName("code")]
    public string? Code { get; set; }
}

/// <summary>
/// Bridge response from GET /api/refactor/profile?key=...
/// Site-wide Organization data (telephone, email, sameAs, etc.).
/// </summary>
public class ProfileResponse
{
    [JsonPropertyName("projectName")]
    public string? ProjectName { get; set; }

    [JsonPropertyName("projectDomain")]
    public string? ProjectDomain { get; set; }

    [JsonPropertyName("hasContent")]
    public bool HasContent { get; set; }

    [JsonPropertyName("businessProfile")]
    public BusinessProfileDto? BusinessProfile { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}

public class BusinessProfileDto
{
    [JsonPropertyName("telephone")]
    public string? Telephone { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("legalName")]
    public string? LegalName { get; set; }

    [JsonPropertyName("foundingDate")]
    public string? FoundingDate { get; set; }

    [JsonPropertyName("addressLocality")]
    public string? AddressLocality { get; set; }

    [JsonPropertyName("addressRegion")]
    public string? AddressRegion { get; set; }

    [JsonPropertyName("addressCountry")]
    public string? AddressCountry { get; set; }

    [JsonPropertyName("sameAs")]
    public List<string>? SameAs { get; set; }
}
