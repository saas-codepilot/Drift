namespace MacAerialScreenSaver.Library;

/// <summary>
/// The app only downloads footage under licences that allow copying and showing it:
/// public domain, CC0, CC BY and CC BY-SA. Anything unknown, "non commercial", "no derivatives"
/// or "fair use" is refused. The check runs against the licence the source reports at download time.
/// </summary>
internal static class LicensePolicy
{
    public static bool IsAllowed(string? licenseName)
    {
        if (string.IsNullOrWhiteSpace(licenseName))
        {
            return false;
        }

        string n = licenseName.Trim().ToLowerInvariant().Replace('_', ' ');

        // Restricted variants first: "CC BY-NC-SA 4.0" starts with "cc by" but is not allowed.
        if (n.Contains("-nc") || n.Contains(" nc") || n.Contains("-nd") || n.Contains(" nd")
            || n.Contains("noncommercial") || n.Contains("non-commercial") || n.Contains("fair use")
            || n.Contains("all rights reserved") || n.Contains("copyrighted"))
        {
            return false;
        }

        return n.StartsWith("public domain", StringComparison.Ordinal)
               || n == "pd" || n.StartsWith("pd ", StringComparison.Ordinal) || n.StartsWith("pd-", StringComparison.Ordinal)
               || n.StartsWith("cc0", StringComparison.Ordinal)
               || n.StartsWith("cc by ", StringComparison.Ordinal) || n == "cc by"
               || n.StartsWith("cc by-sa", StringComparison.Ordinal)
               || n.StartsWith("cc-by", StringComparison.Ordinal);
    }
}
