using System;
using System.Text.RegularExpressions;
using Microsoft.Security.Utilities;

namespace SkyCD.Plugin.InternetSource.Ftp.Sources;

/// <summary>Redacts credentials from diagnostics using the configured secret detection library.</summary>
internal static class SecretSanitizer
{
    private static readonly SecretMasker Masker = CreateMasker();

    public static string Sanitize(string? text) => string.IsNullOrEmpty(text) ? string.Empty : Masker.MaskSecrets(text);

    private static SecretMasker CreateMasker()
    {
        var masker = new SecretMasker(WellKnownRegexPatterns.PreciselyClassifiedSecurityKeys,
            defaultRegexRedactionToken: "***");
        masker.AddPatterns([
            new RegexPattern("skycd.uri", "URI credentials", "URI password", DetectionMetadata.None,
                @"\b[a-zA-Z][a-zA-Z0-9+.-]*://[^:/\s]+:(?<refine>[^@\s]+)@"),
            new RegexPattern("skycd.assignment", "Secret assignment", "Secret value", DetectionMetadata.None,
                @"\b(?:password|pwd|secret|token|apikey|api_key|access_token|auth_token)\s*=\s*(?<refine>[^;\s&]+)", regexOptions: RegexOptions.IgnoreCase),
            new RegexPattern("skycd.json", "JSON credential", "Secret value", DetectionMetadata.None,
                @"\b(?:password|pwd|secret|token|apikey|api_key|access_token|auth_token)""?\s*:\s*""?(?<refine>[^"",\s}]+)", regexOptions: RegexOptions.IgnoreCase)
        ]);
        return masker;
    }
}
