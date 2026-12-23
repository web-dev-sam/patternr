using System;

namespace Patternr.Core.Maps
{
    internal static class FormatVersion
    {
        /// <summary>
        /// Major version of a map file's <c>version</c>/<c>_version</c>. Missing or unparsable is 0,
        /// which the game reads as v2.
        /// </summary>
        public static int Major(string? version) =>
            version is not null && Version.TryParse(version, out var parsed) ? parsed.Major : 0;

        /// <summary>Whether the version is below major.minor; missing or unparsable counts as below.</summary>
        public static bool Before(string? version, int major, int minor) =>
            version is null || !Version.TryParse(version, out var parsed) || parsed < new Version(major, minor, 0);
    }
}
