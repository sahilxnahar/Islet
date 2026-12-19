// Islet — a Dynamic Island and utility suite for Windows.
// Copyright (c) 2026 Sahil Nahar. MIT licence; see LICENSE in the repository root.

using System.Buffers;
using System.Diagnostics.CodeAnalysis;

namespace Islet.Modules.Clipboard;

/// <summary>
/// Strips tracking parameters out of a copied link.
///
/// <para>The whole design of this class is "err towards leaving it alone". Rewriting
/// what somebody copied is a liberty, and a cleaner that breaks one link in fifty is
/// worse than no cleaner at all, because the user cannot tell which link it broke
/// until the page 404s in front of whoever they sent it to. So:</para>
///
/// <list type="bullet">
/// <item>Removal is by <b>explicit name</b>. There is no "looks like tracking"
/// rule, no entropy test, no guessing from the value. A parameter this file has
/// never heard of survives, every time.</item>
/// <item>Names that are load-bearing somewhere are <b>scoped to the hosts that
/// invented them</b>. <c>si</c> is a share token on YouTube and a required token on
/// Spotify; <c>t</c> is a share token on X and a video timestamp on youtu.be. A flat
/// global list cannot tell those apart, so this one does not try to.</item>
/// <item>Anything that smells like a <b>redirect</b> — a known shortener, a path
/// segment such as <c>/redirect</c>, or any parameter whose value is itself a URL —
/// is left completely untouched, because the query of a redirector is not metadata
/// about the destination, it <i>is</i> the destination.</item>
/// <item>Only the named parameters are touched. The scheme, host, port, path,
/// fragment, the order of what is left and its exact percent-encoding all come
/// through byte for byte, because the rebuild is a string operation on the original
/// text rather than a round trip through <see cref="Uri"/>. <see cref="Uri"/>
/// normalises — it will happily re-case a host or decode an escape — and a cleaner
/// that silently normalises is a cleaner that silently changes links it had no
/// business changing.</item>
/// </list>
///
/// <para>Nothing here logs. The caller logs a count; a URL is as personal as any
/// other thing on the clipboard.</para>
/// </summary>
internal static class UrlCleaner
{
    /// <summary>
    /// Past this, it is a document that happens to start with "https", not a link
    /// somebody copied to share. Cheap guard before any parsing happens.
    /// </summary>
    private const int MaxLength = 4096;

    /// <summary>
    /// Removed wherever they appear. Every one of these is a vendor-namespaced
    /// click or campaign identifier that carries nothing the destination needs.
    ///
    /// <para>The bar for this list is "the server treats its absence exactly as it
    /// treats its presence". If a name is short, generic, or a word somebody might
    /// have used for real data — <c>id</c>, <c>ref</c>, <c>source</c>, <c>cmp</c> —
    /// it does not go here no matter how often it is tracking in practice.</para>
    /// </summary>
    private static readonly HashSet<string> Global = new(StringComparer.OrdinalIgnoreCase)
    {
        // Google Ads and Analytics click identifiers.
        "gclid", "gclsrc", "gbraid", "wbraid", "dclid", "gad_source", "gad_campaignid",
        "gclid_source", "srsltid", "_ga", "_gl", "gc_id", "ggcid",

        // Microsoft Advertising.
        "msclkid",

        // Meta.
        "fbclid", "fb_action_ids", "fb_action_types", "fb_source", "fb_ref", "fbadid",

        // Instagram.
        "igshid", "igsh", "ig_rid",

        // X / Twitter. The click id is global; the share tokens "s" and "t" are far
        // too generic to be, and live in the host table below.
        "twclid",

        // TikTok.
        "ttclid", "tt_medium", "tt_content",

        // Reddit, Pinterest, Snapchat.
        "rdt_cid", "epik", "sc_cid",

        // Yandex, VK, Mail.ru.
        "yclid", "ysclid", "_openstat",

        // Mailchimp.
        "mc_cid", "mc_eid",

        // HubSpot. The hsa_* advertising family is spelled out rather than matched
        // by prefix, for the same reason as everything else here.
        "_hsenc", "_hsmi", "__hssc", "__hstc", "__hsfp", "hsCtaTracking",
        "hsa_acc", "hsa_cam", "hsa_grp", "hsa_ad", "hsa_src", "hsa_tgt",
        "hsa_kw", "hsa_mt", "hsa_net", "hsa_ver", "hsa_la", "hsa_ol", "hsa_tc",

        // Marketo, Klaviyo, Vero, Omeda, Drip, Sailthru.
        "mkt_tok", "_kx", "vero_conv", "vero_id", "oly_anon_id", "oly_enc_id",
        "__s", "sb_referer_host",

        // Matomo / Piwik, which mirror the utm_ set under their own prefixes.
        "pk_campaign", "pk_kwd", "pk_source", "pk_medium", "pk_content", "pk_cid",
        "piwik_campaign", "piwik_kwd", "mtm_campaign", "mtm_kwd", "mtm_source",
        "mtm_medium", "mtm_content", "mtm_cid", "mtm_group", "mtm_placement",

        // Adobe and other site-analytics ids.
        "s_cid", "icid", "ito", "igexp",

        // LinkedIn's advertising id. Its "trk" family is host-scoped: three letters
        // is not a namespace.
        "li_fat_id",

        // Branch, AppsFlyer, Adjust deep-link attribution.
        "_branch_match_id", "_branch_referrer", "af_siteid", "af_sub1", "af_sub2",
        "adjust_tracker", "adjust_campaign",
    };

    /// <summary>
    /// The one prefix rule, and it exists because <c>utm_</c> is not a word anybody
    /// reuses: it is a reserved namespace minted by Urchin in 1998 and consumed only
    /// by analytics. Matching the prefix covers the long tail — <c>utm_id</c>,
    /// <c>utm_source_platform</c>, <c>utm_marketing_tactic</c> and whatever Google
    /// adds next — without this file having to chase it.
    ///
    /// <para>It is still subject to the host exception table, so a site that somehow
    /// depends on one can be excused by name.</para>
    /// </summary>
    private const string UtmPrefix = "utm_";

    /// <summary>
    /// Names removed only on the hosts that minted them. Each key is a registrable
    /// domain and matches that host and any subdomain of it.
    ///
    /// <para>This table is the answer to the <c>si</c> problem. On YouTube <c>si</c>
    /// is a share-attribution token and the video plays identically without it; on
    /// Spotify a link shared without its <c>si</c> can be refused. Host scoping lets
    /// both be true. The same goes for <c>t</c>, which is an X share token and a
    /// youtu.be start time — the test table has both, side by side, for exactly that
    /// reason.</para>
    /// </summary>
    private static readonly Dictionary<string, HashSet<string>> ByHost =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["youtube.com"] = new(StringComparer.OrdinalIgnoreCase) { "si", "pp_si" },
            ["youtu.be"] = new(StringComparer.OrdinalIgnoreCase) { "si" },

            // "s" and "t" are the pair X appends to a share; both are safe to drop
            // and neither is safe to drop anywhere else.
            ["twitter.com"] = new(StringComparer.OrdinalIgnoreCase) { "s", "t", "ref_src", "ref_url" },
            ["x.com"] = new(StringComparer.OrdinalIgnoreCase) { "s", "t", "ref_src", "ref_url" },

            ["linkedin.com"] = new(StringComparer.OrdinalIgnoreCase)
            {
                "trk", "trkEmail", "originalReferer", "refId", "midToken", "midSig",
            },

            ["tiktok.com"] = new(StringComparer.OrdinalIgnoreCase) { "_t", "_r", "is_from_webapp", "sender_device" },

            // Amazon's carousel breadcrumbs. Deliberately only the pd_rd_/pf_rd_
            // families: "psc", "th" and "tag" all change what the page shows or who
            // gets paid, and are none of this code's business.
            ["amazon.com"] = AmazonNoise(),
            ["amazon.co.uk"] = AmazonNoise(),
            ["amazon.de"] = AmazonNoise(),
            ["amazon.in"] = AmazonNoise(),
            ["amazon.ca"] = AmazonNoise(),
            ["amazon.com.au"] = AmazonNoise(),

            // The BBC's share tagging. Namespaced enough to name, not namespaced
            // enough to trust off their own sites.
            ["bbc.co.uk"] = new(StringComparer.OrdinalIgnoreCase) { "at_medium", "at_campaign", "at_campaign_type" },
            ["bbc.com"] = new(StringComparer.OrdinalIgnoreCase) { "at_medium", "at_campaign", "at_campaign_type" },

            ["ebay.com"] = new(StringComparer.OrdinalIgnoreCase) { "_trksid", "_trkparms" },
            ["ebay.co.uk"] = new(StringComparer.OrdinalIgnoreCase) { "_trksid", "_trkparms" },
        };

    /// <summary>
    /// Hosts where a named parameter is kept even though something above would have
    /// removed it. Belt and braces: <c>si</c> is not in the global list today, so
    /// Spotify is already safe — this entry is here so that it stays safe if some
    /// future edit promotes <c>si</c> to global, which is exactly the mistake this
    /// file is most likely to make to itself.
    /// </summary>
    private static readonly Dictionary<string, HashSet<string>> KeptByHost =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["spotify.com"] = new(StringComparer.OrdinalIgnoreCase) { "si", "nd", "context", "go" },
            ["open.spotify.com"] = new(StringComparer.OrdinalIgnoreCase) { "si", "nd", "context", "go" },

            // A timestamp, a playlist position and the video id itself. None of
            // these is on any removal list; saying so here means a careless edit to
            // the lists above cannot take them.
            ["youtube.com"] = new(StringComparer.OrdinalIgnoreCase) { "t", "v", "list", "index", "start", "end" },
            ["youtu.be"] = new(StringComparer.OrdinalIgnoreCase) { "t", "list", "index", "start", "end" },

            // Docs and Drive hang real state off short names.
            ["google.com"] = new(StringComparer.OrdinalIgnoreCase) { "usp", "resourcekey", "authuser" },
        };

    /// <summary>
    /// Hosts that exist only to forward somewhere else. Their query is the payload,
    /// so nothing is touched on any of them.
    /// </summary>
    private static readonly HashSet<string> Redirectors = new(StringComparer.OrdinalIgnoreCase)
    {
        "t.co", "lnkd.in", "bit.ly", "goo.gl", "tinyurl.com", "ow.ly", "buff.ly",
        "rebrand.ly", "is.gd", "cutt.ly", "shorturl.at", "t.ly", "trib.al",
        "dlvr.it", "ift.tt", "rb.gy", "shorturl.com", "tiny.cc", "s.id",
        "l.facebook.com", "lm.facebook.com", "l.instagram.com", "l.messenger.com",
        "out.reddit.com", "href.li", "away.vk.com", "slack-redir.net",
        "clickserve.dartsearch.net", "doubleclick.net", "go.redirectingat.com",
        "safelinks.protection.outlook.com", "urldefense.com", "urldefense.proofpoint.com",
    };

    /// <summary>
    /// Path segments that mean "this URL is a jump, not a destination". Short and
    /// conservative on purpose: <c>/go</c>, <c>/out</c> and <c>/click</c> are all
    /// real content paths on real sites and are deliberately absent.
    /// </summary>
    private static readonly string[] RedirectSegments =
        ["url", "redirect", "redirects", "redir", "away", "exit", "linkredirect", "deref"];

    /// <summary>
    /// Whitespace of any kind means "prose with a link in it", not "a link".
    /// </summary>
    private static readonly SearchValues<char> Whitespace = SearchValues.Create(" \t\r\n\f\v");

    private static HashSet<string> AmazonNoise() => new(StringComparer.OrdinalIgnoreCase)
    {
        "pd_rd_w", "pd_rd_wg", "pd_rd_r", "pd_rd_i",
        "pf_rd_p", "pf_rd_r", "pf_rd_s", "pf_rd_t", "pf_rd_i", "pf_rd_m",
        "ref_", "content-id",
    };

    // ------------------------------------------------------------------
    // Hooks for the check runner. The tables are the part of this file most likely
    // to be wrong, and a test that re-types the names it is checking tests the
    // typing. These let run-checks.ps1 walk the real tables, so a name added above
    // is covered the moment it is added and cannot be quietly forgotten.

    internal static string[] GlobalNamesForChecks() => [.. Global];

    internal static (string Host, string Name)[] HostScopedForChecks() =>
        [.. ByHost.SelectMany(pair => pair.Value.Select(name => (pair.Key, name)))];

    internal static (string Host, string Name)[] KeptForChecks() =>
        [.. KeptByHost.SelectMany(pair => pair.Value.Select(name => (pair.Key, name)))];

    internal static string[] RedirectorsForChecks() => [.. Redirectors];

    // ------------------------------------------------------------------

    /// <summary>
    /// Cleans <paramref name="text"/> if — and only if — it is one whole http(s)
    /// URL carrying at least one parameter from the lists above.
    /// </summary>
    /// <param name="text">The copied text, exactly as it arrived.</param>
    /// <param name="cleaned">The rewritten URL. Only meaningful when this returns true.</param>
    /// <param name="removed">
    /// The names that were taken out, in the order they appeared. Names, never
    /// values: a caller may safely show or log these.
    /// </param>
    /// <returns>
    /// False for anything that is not a single URL, has no query, or has no listed
    /// parameter in it — which is to say, false is the normal answer and means
    /// "leave the clipboard alone".
    /// </returns>
    public static bool TryClean(
        string? text,
        [NotNullWhen(true)] out string? cleaned,
        out List<string> removed)
    {
        cleaned = null;
        removed = [];

        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength) return false;

        var url = text.Trim();

        // One URL, not a sentence containing one. Rewriting a link out of the middle
        // of a paragraph means deciding where the link ends, and every guess at that
        // is wrong for somebody's punctuation. A copied link is a copied link.
        if (url.AsSpan().ContainsAny(Whitespace)) return false;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed)) return false;

        if (parsed.Scheme is not ("http" or "https")) return false;
        if (parsed.Host.Length == 0) return false;

        // user:password@host is rare, and a URL carrying credentials is the last
        // thing to start rewriting.
        if (parsed.UserInfo.Length != 0) return false;

        // Where the query sits in the ORIGINAL string. Uri.Query would do for
        // finding it, but the rebuild has to splice the original text, not Uri's
        // normalised view of it.
        var hash = url.IndexOf('#', StringComparison.Ordinal);
        var queryStart = url.IndexOf('?', StringComparison.Ordinal);

        // No query, or the "?" is inside the fragment and therefore not a query at
        // all. Fragments are never touched: "#/route?utm_source=x" belongs to a
        // client-side router, and its meaning is the page's business.
        if (queryStart < 0) return false;
        if (hash >= 0 && hash < queryStart) return false;

        var queryEnd = hash >= 0 ? hash : url.Length;
        var query = url[(queryStart + 1)..queryEnd];
        if (query.Length == 0) return false;

        if (IsRedirect(parsed, query)) return false;

        var host = parsed.Host;
        var scopedRemovals = Lookup(ByHost, host);
        var kept = Lookup(KeptByHost, host);

        var survivors = new List<string>();
        var taken = new List<string>();

        foreach (var pair in query.Split('&'))
        {
            // "&&" and a trailing "&" produce empty pieces. They are noise, but they
            // are the user's noise, and dropping them would be a change this class
            // did not announce.
            if (pair.Length == 0)
            {
                survivors.Add(pair);
                continue;
            }

            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            var name = equals < 0 ? pair : pair[..equals];

            if (ShouldRemove(name, scopedRemovals, kept))
            {
                taken.Add(name);
            }
            else
            {
                survivors.Add(pair);
            }
        }

        if (taken.Count == 0) return false;

        var rest = string.Join('&', survivors);

        // Everything in the query was tracking. The "?" goes with it — a bare
        // trailing "?" is the kind of detail that makes a cleaned link look broken
        // even when it works.
        cleaned = rest.Length == 0
            ? url[..queryStart] + url[queryEnd..]
            : url[..(queryStart + 1)] + rest + url[queryEnd..];

        removed = taken;
        return true;
    }

    // ------------------------------------------------------------------

    private static bool ShouldRemove(string name, HashSet<string>? scoped, HashSet<string>? kept)
    {
        if (name.Length == 0) return false;

        // The exception table wins over everything, always. It is the only rule in
        // this file that can save a parameter, so it is checked first and nothing
        // below can undo it.
        if (kept is not null && kept.Contains(name)) return false;

        if (Global.Contains(name)) return true;
        if (name.StartsWith(UtmPrefix, StringComparison.OrdinalIgnoreCase)) return true;

        return scoped is not null && scoped.Contains(name);
    }

    /// <summary>
    /// True when this URL forwards somewhere, by any of three independent signals.
    /// Any one of them is enough: being wrong here costs a broken link, and being
    /// cautious here costs a few tracking parameters surviving on a shortener that
    /// was going to strip them server-side anyway.
    /// </summary>
    private static bool IsRedirect(Uri uri, string query)
    {
        if (MatchesHost(Redirectors, uri.Host)) return true;

        foreach (var segment in uri.Segments)
        {
            var trimmed = segment.Trim('/');
            if (trimmed.Length == 0) continue;

            foreach (var known in RedirectSegments)
            {
                if (string.Equals(trimmed, known, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }

        // The strongest signal of the three, and the one that catches the hosts
        // nobody listed: a parameter whose value is itself a URL, plain or escaped.
        // google.com/url?q=…, l.facebook.com/l.php?u=https%3A%2F%2F… and every
        // consent wall on the web look like this.
        foreach (var pair in query.Split('&'))
        {
            var equals = pair.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0 || equals == pair.Length - 1) continue;

            var value = pair.AsSpan(equals + 1);

            if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("http%3A", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("https%3A", StringComparison.OrdinalIgnoreCase) ||
                value.StartsWith("%2F%2F", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static HashSet<string>? Lookup(Dictionary<string, HashSet<string>> table, string host)
    {
        if (table.TryGetValue(host, out var exact)) return exact;

        // A registrable domain in the table covers its subdomains: "youtube.com"
        // has to answer for "www.youtube.com" and "music.youtube.com". The dot is
        // the point — a suffix test without it would let "notyoutube.com" through.
        foreach (var (domain, names) in table)
        {
            if (host.Length > domain.Length &&
                host.EndsWith(domain, StringComparison.OrdinalIgnoreCase) &&
                host[host.Length - domain.Length - 1] == '.')
            {
                return names;
            }
        }

        return null;
    }

    private static bool MatchesHost(HashSet<string> hosts, string host)
    {
        if (hosts.Contains(host)) return true;

        foreach (var known in hosts)
        {
            if (host.Length > known.Length &&
                host.EndsWith(known, StringComparison.OrdinalIgnoreCase) &&
                host[host.Length - known.Length - 1] == '.')
            {
                return true;
            }
        }

        return false;
    }
}
