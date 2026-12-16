// CurseForge 3rd Party API Terms and Conditions, as read on 2026-12-16
// (https://support.curseforge.com/support/solutions/articles/9000207405; page shows "Modified on 14 Aug 2024").
//  Version watch: if env CurseForge_Api_VersionCheck is true (default OFF), the first request of a run probes /v1../v3
//  and interrupts with a notice to re-read the terms when the set of live API versions differs from KnownApiVersions.
// This server is built so it cannot break the rules below. This is the builder's reading, not legal advice.
//
//  2.2  Key is non-transferable, never shared.   -> key only from env, only sent to api.curseforge.com (host guard in Cf.cs),
//                                                   never logged, returned, cached or written to disk.
//  2.3  Usage quota set by Overwolf.             -> hourly/per-call caps, request spacing, 429/403 circuit breaker (Cf.cs).
//  3.1(e) Do not save or cache API data.         -> API responses live only in a per-tool-call memory scope (Cache.cs).
//                                                   Disk holds only our request counter, local jar hashes and config.
//  3.1  Do not hide identity or location (proxy/VPN), circumvent security, reverse engineer.
//                                                -> system proxy ignored unless FAEWOOD_ALLOW_SYSTEM_PROXY=1; honest User-Agent;
//                                                   only documented /v1 endpoints; one hardcoded host.
//  Distribution toggle: projects that disabled third-party distribution are not exposed by the API.
//                                                -> never fetch downloadUrl, never build CDN URLs, never work around a missing file;
//                                                   only link to the public curseforge.com page.
//  Not a competing product: read-only lookups and pack checks for the user's own profiles; no downloads, no mirror.
static class Terms
{
    public const string ApiHost = "api.curseforge.com";
    public const string Reviewed = "2026-12-16";
    public const string TermsModified = "2024-08-14";
    public const string TermsUrl = "https://support.curseforge.com/support/solutions/articles/9000207405-curseforge-3rd-party-api-terms-and-conditions";
    public const string KnownApiVersions = "v1"; // API versions that existed when the rules above were reviewed
}
