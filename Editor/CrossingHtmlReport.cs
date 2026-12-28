using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace VRChatTools.Crossings
{
    public sealed partial class CrossingReport
    {
        static string JsonStr(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder(s.Length + 8);
            sb.Append('"');
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '<': sb.Append("\\u003c"); break;
                    case '>': sb.Append("\\u003e"); break;
                    case '&': sb.Append("\\u0026"); break;
                    default:
                        if (c < 32) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        static bool TryParseHtmlPairLine(string line, out string pose, out string garment, out string tris, out int segments)
        {
            pose = garment = tris = null; segments = 0;
            if (string.IsNullOrEmpty(line) || line.IndexOf(" triangles | ", StringComparison.Ordinal) < 0) return false;
            var parts = line.Split(new[] { " | " }, StringSplitOptions.None);
            if (parts.Length < 4) return false;
            pose = parts[0].Trim();
            garment = parts[1].Trim();
            if (garment.StartsWith("#", StringComparison.Ordinal))
            {
                int sp = garment.IndexOf(' ');
                if (sp > 0 && sp + 1 < garment.Length) garment = garment.Substring(sp + 1);
            }
            tris = parts[2].Replace(" triangles", "").Trim();
            string segStr = parts[3].Replace(" segments", "").Trim();
            int.TryParse(segStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out segments);
            return true;
        }

        static string CompactHtmlTriCount(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var ab = raw.Split(new[] { " x " }, StringSplitOptions.None);
            if (ab.Length != 2) return raw;
            string Fmt(string s)
            {
                if (!int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) return s.Trim();
                return n >= 1000 ? FormattableString.Invariant($"{n / 1000f:F1}k") : n.ToString(CultureInfo.InvariantCulture);
            }
            return $"{Fmt(ab[0])} × {Fmt(ab[1])} tris";
        }

        static string HtmlSevClass(float depthMm) =>
            depthMm >= 2.0f ? "t-major" : (depthMm >= 0.5f ? "t-vis" : (depthMm > 0f ? "t-shal" : "t-neu"));

        static string HtmlSevLabel(float depthMm) =>
            depthMm >= 2.0f ? FormattableString.Invariant($"Major · {depthMm:F1} mm")
            : (depthMm >= 0.5f ? FormattableString.Invariant($"Medium · {depthMm:F1} mm")
            : (depthMm > 0f ? FormattableString.Invariant($"Small · {depthMm:F2} mm") : "Grazing"));

        internal static string ExportAndOpenHtml(
            Data d,
            float minDepthFilterMm,
            HashSet<string> muted = null,
            Dictionary<int, string> spotJpgBase64 = null,
            bool openBrowser = true,
            string outputPath = null)
        {
            if (d == null) return null;
            bool interactive = openBrowser && !Application.isBatchMode;
            try
            {
                string path;
                if (!string.IsNullOrEmpty(outputPath))
                {
                    path = Path.GetFullPath(outputPath);
                    string customDir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(customDir)) Directory.CreateDirectory(customDir);
                }
                else
                {
                    string rootParent = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
                    string dir = Path.Combine(rootParent, "AvatarClippingAuditReports");
                    Directory.CreateDirectory(dir);
                    string safeAvi = System.Text.RegularExpressions.Regex.Replace(d.avatar ?? "Avatar", @"[^A-Za-z0-9_-]", "_");
                    string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                    path = Path.Combine(dir, $"{safeAvi}_CrossingReport_{stamp}.html");
                }

                bool IsRuleMuted(Entry e) => MatchesRuleSet(e, muted);
                var safeRows = d.rows ?? Array.Empty<Entry>();
                var safePoses = d.poses ?? Array.Empty<Breakdown>();
                var safeLayers = d.layers ?? Array.Empty<Breakdown>();
                var safeCoverage = d.coverage ?? Array.Empty<string>();
                var ic = CultureInfo.InvariantCulture;

                // Minimal-toggle ranking matches Unity Review tab (Default < Single < Pair < Packed Combo on 0.1 mm ties)
                var siteGroups = safeRows.GroupBy(x => x.site).Select(g =>
                {
                    var ordered = g.OrderByDescending(x => x.visibility)
                        .ThenByDescending(x => DepthBucket(x.depth))
                        .ThenBy(x => ToggleTermCount(x.pose))
                        .ThenByDescending(x => x.depth)
                        .ThenByDescending(x => x.seam)
                        .ToArray();
                    return new
                    {
                        Best = ordered[0],
                        Occurrences = ordered,
                        PoseCount = ordered.Select(x => x.pose).Distinct(StringComparer.Ordinal).Count()
                    };
                }).OrderBy(x => x.Best.contact).ThenByDescending(x => x.Best.visibility).ThenByDescending(x => x.Best.depth).ToArray();

                bool PassDepth(Entry e) => !IsRuleMuted(e) && (minDepthFilterMm <= .001f || e.depth >= minDepthFilterMm || (e.depth <= .0001f && e.seam >= 1.5f && e.closedLoop));
                int mutedCount = siteGroups.Count(x => !x.Best.contact && x.Best.visibility != (int)CrossingIndex.Exposure.Blocked && IsRuleMuted(x.Best));
                var visibleSites = siteGroups.Where(x => !x.Best.contact && x.Best.visibility >= (int)CrossingIndex.Exposure.Open && PassDepth(x.Best)).ToArray();
                var uncertainSites = siteGroups.Where(x => !x.Best.contact && x.Best.visibility == (int)CrossingIndex.Exposure.Uncertain && PassDepth(x.Best)).ToArray();
                int hiddenCount = siteGroups.Count(x => !x.Best.contact && x.Best.visibility == (int)CrossingIndex.Exposure.Blocked);
                int contactCount = siteGroups.Count(x => x.Best.contact);
                int reviewTotal = Math.Max(1, visibleSites.Length + uncertainSites.Length + hiddenCount);

                var allShow = visibleSites.Concat(uncertainSites).ToArray();
                var showRows = allShow.Take(250).ToArray();
                bool hasThumbs = spotJpgBase64 != null && spotJpgBase64.Count > 0;

                // Parse Coverage & Controls identically to the Unity Details tab (deduplicated skips/gaps + structured rows)
                var rawSkips = new List<(string Badge, string Tone, string Text)>();
                var pairCrossings = new List<(string Pose, string Garment, string Tris, int Segs)>();
                var allPairs = new List<(string Pose, string Garment, string Tris, int Segs)>();
                var rawControls = new List<(string Badge, string Tone, string Text)>();
                string modeNote = null, timingNote = null, planLine = null, sweepSummary = null;

                foreach (var line in safeCoverage)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    if (TryParseHtmlPairLine(line, out string pose, out string garment, out string tris, out int segs))
                    {
                        var item = (pose, garment, tris, segs);
                        allPairs.Add(item);
                        if (segs > 0) pairCrossings.Add(item);
                        continue;
                    }
                    if (line.StartsWith("Menu plan:", StringComparison.Ordinal)) { planLine = line; continue; }
                    if (line.StartsWith("Play Mode auto-sweep", StringComparison.Ordinal)) { sweepSummary = line; continue; }
                    if (line.EndsWith("pairs reused", StringComparison.Ordinal)) { timingNote = line; continue; }
                    if (modeNote == null && (line.StartsWith("Play Mode", StringComparison.Ordinal) || line.StartsWith("Edit Mode", StringComparison.Ordinal) || line.StartsWith("Live frame", StringComparison.Ordinal)))
                    { modeNote = line; continue; }

                    if (line.StartsWith("Incomplete |", StringComparison.Ordinal))
                    {
                        string t = line.Substring("Incomplete |".Length).Trim();
                        rawSkips.Add(("GAP", "t-vis", t));
                        rawControls.Add(("GAP", "t-vis", t));
                    }
                    else if (line.StartsWith("Anatomy exclusion", StringComparison.Ordinal))
                        rawSkips.Add(("ANATOMY", "t-neu", line));
                    else if (line.StartsWith("Inactive or unavailable", StringComparison.Ordinal))
                        rawSkips.Add(("INACTIVE", "t-neu", line));
                    else if (line.StartsWith("Excluded ", StringComparison.Ordinal))
                        rawSkips.Add(("EXCLUDED", "t-neu", line));
                    else if (line.StartsWith("Skipped ", StringComparison.Ordinal))
                    {
                        rawSkips.Add(("SKIPPED", "t-neu", line));
                        rawControls.Add(("SKIPPED", "t-neu", line));
                    }
                    else if (line.StartsWith("Tested control:", StringComparison.Ordinal))
                        rawControls.Add(("TESTED", "t-acc", line.Substring("Tested control:".Length).Trim()));
                    else if (line.StartsWith("Tested interaction combo:", StringComparison.Ordinal))
                        rawControls.Add(("COMBO", "t-acc", line.Substring("Tested interaction combo:".Length).Trim()));
                    else if (line.StartsWith("Isolated offending toggle(s):", StringComparison.Ordinal))
                        rawControls.Add(("ISOLATED", "t-acc", line.Substring("Isolated offending toggle(s):".Length).Trim()));
                    else if (line.StartsWith("Self-reset control", StringComparison.Ordinal))
                        rawControls.Add(("SELF-RESET", "t-acc", line));
                    else if (line.StartsWith("Equivalent ", StringComparison.Ordinal))
                        rawControls.Add(("EQUIV", "t-ok", line));
                    else if (line.StartsWith("Cosmetic controls:", StringComparison.Ordinal))
                        rawControls.Add(("SKIPPED", "t-neu", line));
                    else if (line.StartsWith("Budget deferred:", StringComparison.Ordinal))
                        rawControls.Add(("DEFERRED", "t-vis", line.Substring("Budget deferred:".Length).Trim()));
                }

                var gapsAndSkips = rawSkips
                    .GroupBy(x => (x.Badge, x.Text))
                    .Select(g => (Badge: g.Key.Badge, Tone: g.First().Tone, Text: g.Key.Text, Count: g.Count()))
                    .OrderBy(x => x.Badge == "GAP" ? 0 : 1)
                    .ThenBy(x => x.Badge, StringComparer.Ordinal)
                    .ToArray();

                var groupedControls = rawControls
                    .GroupBy(x => (x.Badge, x.Text))
                    .Select(g => (Badge: g.Key.Badge, Tone: g.First().Tone, Text: g.Key.Text, Count: g.Count()))
                    .OrderBy(x => x.Badge == "GAP" ? 0 : (x.Badge == "ISOLATED" ? 1 : 2))
                    .ToArray();
                int ctlTested = groupedControls.Count(e => e.Badge == "TESTED" || e.Badge == "COMBO" || e.Badge == "ISOLATED" || e.Badge == "SELF-RESET");
                int ctlSkipped = groupedControls.Count(e => e.Badge == "SKIPPED" || e.Badge == "EQUIV");
                int ctlDeferred = groupedControls.Count(e => e.Badge == "DEFERRED" || e.Badge == "GAP");

                string reportKey = $"vrc_clip_chk_{(d.avatar ?? "avi").GetHashCode():x8}_{d.scanTicks:x}";
                var blenderScripts = new Dictionary<int, string>();
                var summaryTexts = new Dictionary<int, string>();

                var sb = new StringBuilder(65536);
                sb.AppendLine("<!DOCTYPE html>");
                sb.AppendLine("<html lang=\"en\" data-theme=\"dark\">");
                sb.AppendLine("<head>");
                sb.AppendLine("<meta charset=\"utf-8\">");
                sb.AppendLine("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
                sb.AppendLine("<script>try{if(localStorage.getItem('vrc_clipping_theme')==='light')document.documentElement.setAttribute('data-theme','light');}catch(e){}</script>");
                sb.AppendLine($"<title>Avatar Clipping Report — {HtmlEsc(d.avatar)}</title>");
                sb.AppendLine("<style>");
                AppendHtmlStyles(sb);
                sb.AppendLine("</style>");
                sb.AppendLine("</head>");
                sb.AppendLine("<body>");

                // --- Sticky Top Workbench Header ---
                sb.AppendLine("<header class=\"topbar\">");
                sb.AppendLine("  <div class=\"topbar-in\">");
                sb.AppendLine("    <div class=\"brand\">");
                sb.AppendLine($"      <h1>{HtmlEsc(d.avatar)}</h1>");
                sb.AppendLine($"      <span class=\"pill t-neu\" title=\"{HtmlEsc(CrossingRigSupport.VersionTag)}\">v{HtmlEsc(CrossingRigSupport.ToolVersion)}</span>");
                sb.AppendLine("    </div>");
                sb.AppendLine("    <div class=\"top-actions\">");
                sb.AppendLine("      <button type=\"button\" class=\"btn btn-sec\" id=\"themeBtn\" onclick=\"toggleTheme()\" title=\"Switch between Dark and Light mode\"><span id=\"themeIco\" class=\"ico\"></span><span id=\"themeLbl\">Light</span></button>");
                sb.AppendLine("      <button type=\"button\" class=\"btn btn-sec\" onclick=\"window.print()\" title=\"Print or save as PDF\"><svg class=\"ico\" viewBox=\"0 0 16 16\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\"><path d=\"M4 6V2.5h8V6M4 11.5H2.5v-4a1 1 0 0 1 1-1h9a1 1 0 0 1 1 1v4H12M4.5 9.5h7v4h-7z\"/></svg>Print</button>");
                sb.AppendLine("    </div>");
                sb.AppendLine("  </div>");
                sb.AppendLine("</header>");

                sb.AppendLine("<main class=\"wrap\">");

                // --- Compact Summary Band ---
                string verdictText = visibleSites.Length == 0
                    ? "All Clear — No Likely External Clipping Spots"
                    : (visibleSites.Length == 1 ? "1 Likely External Clipping Spot" : $"{visibleSites.Length} Likely External Clipping Spots");
                string verdictCls = visibleSites.Length == 0 ? "v-ok" : "v-warn";

                sb.AppendLine("<section class=\"card summary-card\">");
                sb.AppendLine("  <div class=\"sum-head\">");
                sb.AppendLine("    <div>");
                sb.AppendLine($"      <div class=\"verdict {verdictCls}\">{HtmlEsc(verdictText)}</div>");
                string muteNote = mutedCount > 0 ? $" · {mutedCount} muted" : "";
                sb.AppendLine($"      <div class=\"meta\">Body: <strong>{HtmlEsc(d.reference)}</strong> · {HtmlEsc(d.source)} ({HtmlEsc(d.suite)}) · {HtmlEsc(d.time)} · {d.milliseconds.ToString("N0", ic)} ms · Min depth {minDepthFilterMm.ToString("F2", ic)} mm{HtmlEsc(muteNote)}</div>");
                sb.AppendLine("    </div>");
                sb.AppendLine("    <div class=\"sum-alerts\">");
                if (showRows.Length > 0)
                    sb.AppendLine($"      <span class=\"pill t-acc\" id=\"fixedCounter\">0 / {showRows.Length} fixed</span>");
                if (d.gaps > 0)
                    sb.AppendLine($"      <button type=\"button\" class=\"pill-btn t-vis\" onclick=\"openTab('cov');setCovMode('skips')\">{d.gaps} coverage {(d.gaps == 1 ? "gap" : "gaps")}</button>");
                if (d.nearMisses > 0)
                    sb.AppendLine($"      <button type=\"button\" class=\"pill-btn t-vis\" onclick=\"openTab('cov')\">{d.nearMisses.ToString("N0", ic)} near-misses</button>");
                if (d.embeddedHits > 0)
                    sb.AppendLine($"      <button type=\"button\" class=\"pill-btn t-vis\" onclick=\"openTab('cov')\">{d.embeddedHits.ToString("N0", ic)} embedded</button>");
                sb.AppendLine("    </div>");
                sb.AppendLine("  </div>");

                // Stacked proportional bar
                double pctVis = 100.0 * visibleSites.Length / reviewTotal;
                double pctUnc = 100.0 * uncertainSites.Length / reviewTotal;
                sb.AppendLine("  <div class=\"vis-bar\" aria-label=\"Visibility distribution\">");
                if (visibleSites.Length > 0) sb.AppendLine($"    <div class=\"vb-open\" style=\"width:{pctVis.ToString("F2", ic)}%\" title=\"Likely external: {visibleSites.Length}\"></div>");
                if (uncertainSites.Length > 0) sb.AppendLine($"    <div class=\"vb-unc\" style=\"width:{pctUnc.ToString("F2", ic)}%\" title=\"Unsure: {uncertainSites.Length}\"></div>");
                if (hiddenCount > 0) sb.AppendLine($"    <div class=\"vb-hid\" style=\"flex:1\" title=\"Likely internal: {hiddenCount}\"></div>");
                sb.AppendLine("  </div>");

                sb.AppendLine("  <div class=\"stat-strip\">");
                sb.AppendLine($"    <div class=\"stat\"><span class=\"dot d-open\"></span><strong class=\"num\">{visibleSites.Length}</strong><span>Likely External</span></div>");
                sb.AppendLine($"    <div class=\"stat\"><span class=\"dot d-unc\"></span><strong class=\"num\">{uncertainSites.Length}</strong><span>Unsure</span></div>");
                sb.AppendLine($"    <div class=\"stat\"><span class=\"dot d-hid\"></span><strong class=\"num\">{hiddenCount}</strong><span>Likely Internal</span></div>");
                sb.AppendLine($"    <div class=\"stat\"><strong class=\"num\">{contactCount}</strong><span>Contacts</span></div>");
                sb.AppendLine($"    <div class=\"stat\"><strong class=\"num\">{safePoses.Length}</strong><span>Poses / States</span></div>");
                sb.AppendLine($"    <div class=\"stat\"><strong class=\"num\">{d.pairs.ToString("N0", ic)}</strong><span>Surface Pairs</span></div>");
                sb.AppendLine("  </div>");
                sb.AppendLine("</section>");

                // --- Primary Tab Navigation ---
                sb.AppendLine("<nav class=\"seg main-tabs\" role=\"tablist\">");
                sb.AppendLine($"  <button type=\"button\" class=\"seg-btn active\" id=\"tab-spots\" onclick=\"openTab('spots')\">Spots ({allShow.Length})</button>");
                sb.AppendLine($"  <button type=\"button\" class=\"seg-btn\" id=\"tab-gp\" onclick=\"openTab('gp')\">Garments &amp; Poses ({safeLayers.Length} · {safePoses.Length})</button>");
                sb.AppendLine($"  <button type=\"button\" class=\"seg-btn\" id=\"tab-cov\" onclick=\"openTab('cov')\">Coverage &amp; Controls ({allPairs.Count})</button>");
                sb.AppendLine("</nav>");

                // ==================== TAB 1: SPOTS ====================
                sb.AppendLine("<section id=\"pane-spots\" class=\"pane active\">");
                if (showRows.Length == 0)
                {
                    sb.AppendLine("  <div class=\"card empty-pass\">");
                    sb.AppendLine("    <div class=\"verdict v-ok\">Zero likely external or unsure spots above the minimum depth filter.</div>");
                    sb.AppendLine("    <p class=\"meta\" style=\"margin-top:6px\">Your garments cleared all tested poses and outfit states without external poke-through.</p>");
                    sb.AppendLine("  </div>");
                }
                else
                {
                    if (allShow.Length > showRows.Length)
                        sb.AppendLine($"  <div class=\"notice\">Showing top {showRows.Length} of {allShow.Length} spots ordered by visibility and depth.</div>");

                    var htmlGarments = showRows.Select(x => Friendly((x.Best.path ?? "").Split('/').Last())).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                    var htmlPoseGroups = showRows.Select(x => ClassifyPoseGroup(x.Best.pose)).Distinct().OrderBy(x => (int)x).ToArray();
                    bool hasHtmlToggles = htmlPoseGroups.Contains(PoseGroupKind.TogglesSliders);
                    int confirmedCount = showRows.Count(x => x.Best.visibility == (int)CrossingIndex.Exposure.ConfirmedVisible);
                    int likelyOnlyCount = showRows.Count(x => x.Best.visibility == (int)CrossingIndex.Exposure.Open);
                    int openCount = confirmedCount + likelyOnlyCount;
                    int uncCount = showRows.Count(x => x.Best.visibility == (int)CrossingIndex.Exposure.Uncertain);
                    int bodyPairCount = showRows.Count(x => string.IsNullOrEmpty(x.Best.sourcePath));
                    int c2cPairCount = showRows.Length - bodyPairCount;

                    // Prominent Visibility Switcher bar
                    sb.AppendLine("  <div class=\"seg seg-accent vis-tabs\" role=\"group\" aria-label=\"Filter by exposure\">");
                    sb.AppendLine($"    <button type=\"button\" class=\"seg-btn active\" id=\"sf-all\" onclick=\"setStatusFilter('all')\">All Shown ({showRows.Length})</button>");
                    if (confirmedCount > 0 && confirmedCount < openCount)
                        sb.AppendLine($"    <button type=\"button\" class=\"seg-btn\" id=\"sf-conf\" onclick=\"setStatusFilter('conf')\">Confirmed External ({confirmedCount})</button>");
                    sb.AppendLine($"    <button type=\"button\" class=\"seg-btn\" id=\"sf-open\" onclick=\"setStatusFilter('open')\">Likely External ({openCount})</button>");
                    sb.AppendLine($"    <button type=\"button\" class=\"seg-btn\" id=\"sf-unc\" onclick=\"setStatusFilter('unc')\">Unsure ({uncCount})</button>");
                    sb.AppendLine("  </div>");

                    // Pair-type switcher (All | Body to Clothes | Clothes to Clothes)
                    sb.AppendLine("  <div class=\"seg pair-tabs\" role=\"group\" aria-label=\"Filter by pair type\">");
                    sb.AppendLine($"    <button type=\"button\" class=\"seg-btn active\" id=\"pf-all\" onclick=\"setPairFilter('all')\">All ({showRows.Length})</button>");
                    sb.AppendLine($"    <button type=\"button\" class=\"seg-btn\" id=\"pf-body\" onclick=\"setPairFilter('body')\">Body to Clothes ({bodyPairCount})</button>");
                    sb.AppendLine($"    <button type=\"button\" class=\"seg-btn\" id=\"pf-c2c\" onclick=\"setPairFilter('c2c')\">Clothes to Clothes ({c2cPairCount})</button>");
                    sb.AppendLine("  </div>");

                    sb.AppendLine("  <div class=\"toolbar\">");
                    sb.AppendLine("    <div class=\"search-wrap\">");
                    sb.AppendLine("      <svg class=\"ico s-ico\" viewBox=\"0 0 16 16\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"1.5\"><circle cx=\"7\" cy=\"7\" r=\"4.5\"/><path d=\"m10.5 10.5 3 3\"/></svg>");
                    sb.AppendLine("      <input class=\"flt\" id=\"q\" type=\"search\" placeholder=\"Search garment, bone, pose, toggle, or diagnosis...\" oninput=\"applySpotFilter()\">");
                    sb.AppendLine("    </div>");
                    sb.Append("    <select class=\"flt\" id=\"gf\" onchange=\"applySpotFilter()\"><option value=\"\">All garments</option>");
                    foreach (var gn in htmlGarments) sb.Append($"<option value=\"{HtmlEsc(gn)}\">{HtmlEsc(gn)}</option>");
                    sb.AppendLine("</select>");
                    sb.Append("    <select class=\"flt\" id=\"tf\" onchange=\"applySpotFilter()\"><option value=\"all\">All pose groups</option>");
                    if (hasHtmlToggles) sb.Append("<option value=\"base\">Base poses only</option>");
                    foreach (var pg in htmlPoseGroups) sb.Append($"<option value=\"pg:{(int)pg}\">{HtmlEsc(PoseGroupNames[(int)pg])}</option>");
                    sb.AppendLine("</select>");
                    sb.AppendLine("    <select class=\"flt\" id=\"sortBy\" onchange=\"applySpotSort()\"><option value=\"prio\">Sort: Priority</option><option value=\"depth\">Sort: Depth</option><option value=\"seam\">Sort: Seam</option><option value=\"garment\">Sort: Garment</option><option value=\"site\">Sort: Site #</option></select>");
                    sb.AppendLine("    <label class=\"chk-inline\" title=\"Hide spots you have checked off as fixed\"><input type=\"checkbox\" id=\"hideFixed\" onchange=\"applySpotFilter()\"><span>Hide fixed</span></label>");
                    sb.AppendLine("    <div class=\"seg seg-sm\"><button type=\"button\" class=\"seg-btn active\" id=\"vm-cards\" onclick=\"setViewMode('cards')\">Cards</button><button type=\"button\" class=\"seg-btn\" id=\"vm-table\" onclick=\"setViewMode('table')\">Table</button></div>");
                    sb.AppendLine("  </div>");

                    sb.AppendLine("  <div class=\"subbar\">");
                    sb.AppendLine($"    <span class=\"meta\" id=\"cnt\">Showing {showRows.Length} of {showRows.Length} spots</span>");
                    if (hasThumbs) sb.AppendLine("    <span class=\"meta\">Click any preview to zoom (Left: Normal · Right: High-Contrast · ←/→ keys to browse)</span>");
                    sb.AppendLine("  </div>");

                    // --- Cards container ---
                    sb.AppendLine("  <div id=\"spot-cards\" class=\"spot-list\">");
                    int lbIdx = 0;
                    var tableRowsSb = new StringBuilder();

                    for (int idx = 0; idx < showRows.Length; idx++)
                    {
                        var item = showRows[idx];
                        var r = item.Best;
                        bool isConfirmed = r.visibility == (int)CrossingIndex.Exposure.ConfirmedVisible;
                        bool isOpen = r.visibility >= (int)CrossingIndex.Exposure.Open;
                        string statusLabel = isConfirmed ? "Confirmed External" : (isOpen ? "Likely External" : "Unsure");
                        string statusTone = isOpen ? "t-acc" : "t-vis";
                        string sevTone = HtmlSevClass(r.depth);
                        string sevLbl = HtmlSevLabel(r.depth);
                        string gName = Friendly((r.path ?? "").Split('/').Last());
                        bool isC2C = !string.IsNullOrEmpty(r.sourcePath);
                        string innerGName = isC2C ? Friendly(r.sourcePath.Split('/').Last()) : "";
                        string pairTitle = isC2C ? $"{gName} ↔ {innerGName}" : gName;
                        string bName = Friendly(r.bone, true);
                        string pName = PoseName(r.pose);
                        var toggleAttr = AttributeToggleCause(d, r);
                        bool hasBlender = !string.IsNullOrEmpty(r.layerUv) || !string.IsNullOrEmpty(r.layerRestPos);
                        if (hasBlender) blenderScripts[r.site] = BuildBlenderSelectScript(r);
                        summaryTexts[r.site] = FormattableString.Invariant($"Site #{r.site} | {pairTitle} @ {bName} | {pName} | {statusLabel} | {Depth(r.depth)} depth | {r.seam:F2} mm seam");

                        string thumbB64 = null;
                        bool hasThisThumb = hasThumbs && spotJpgBase64.TryGetValue(r.site, out thumbB64) && !string.IsNullOrEmpty(thumbB64);
                        int thisLbIdx = hasThisThumb ? lbIdx++ : -1;
                        string lbCap = $"Site #{r.site} · {pairTitle} @ {bName} ({pName}) — {sevLbl}  [Left: Normal | Right: High-Contrast]";

                        int pgIdx = (int)ClassifyPoseGroup(r.pose);
                        string searchBlob = $"{r.site} {gName} {innerGName} {(isC2C ? "cloth clothing" : "")} {r.path} {r.sourcePath} {bName} {r.bone} {pName} {r.pose} {(toggleAttr.HasToggle ? toggleAttr.Headline : "")} {r.rootCauseHint}".ToLowerInvariant();
                        string dataAttrs = FormattableString.Invariant(
                            $"data-site=\"{r.site}\" data-prio=\"{idx}\" data-depth=\"{r.depth:F4}\" data-seam=\"{r.seam:F4}\" data-g=\"{HtmlEsc(gName)}\" data-pair=\"{(isC2C ? "c2c" : "body")}\" data-t=\"{(toggleAttr.HasToggle ? "toggle" : "base")}\" data-pg=\"pg:{pgIdx}\" data-s=\"{(isOpen ? "open" : "unc")}\" data-conf=\"{(isConfirmed ? "1" : "0")}\" data-q=\"{HtmlEsc(searchBlob)}\"");

                        // Card markup
                        sb.AppendLine($"    <article class=\"spot-card\" {dataAttrs}>");
                        if (hasThisThumb)
                        {
                            sb.AppendLine($"      <button type=\"button\" class=\"thumb-btn\" onclick=\"openLb({thisLbIdx})\" data-lb=\"{thisLbIdx}\" data-cap=\"{HtmlEsc(lbCap)}\" title=\"Click to zoom preview\">");
                            sb.AppendLine($"        <img class=\"thumb\" loading=\"lazy\" src=\"data:image/jpeg;base64,{thumbB64}\" alt=\"{HtmlEsc(gName + " @ " + bName)}\">");
                            sb.AppendLine("        <span class=\"thumb-tag\">Normal | Hi-Contrast</span>");
                            sb.AppendLine("      </button>");
                        }

                        sb.AppendLine("      <div class=\"spot-body\">");
                        sb.AppendLine("        <div class=\"spot-top\">");
                        sb.AppendLine($"          <label class=\"fix-chk\" title=\"Mark Site #{r.site} as fixed (saved in this browser)\"><input type=\"checkbox\" class=\"site-chk\" data-site=\"{r.site}\" onchange=\"toggleFixed({r.site},this.checked)\"></label>");
                        sb.AppendLine($"          <div class=\"spot-title\"><strong>{HtmlEsc(pairTitle)}</strong> <span class=\"sep\">·</span> <span>{HtmlEsc(bName)}</span> <span class=\"site-id\">#{r.site}</span></div>");
                        sb.AppendLine("          <div class=\"spot-pills\">");
                        if (isC2C) sb.AppendLine("            <span class=\"pill t-acc\" title=\"Clothing-to-clothing clip\">Cloth ↔ Cloth</span>");
                        sb.AppendLine($"            <span class=\"pill {sevTone} num\">{HtmlEsc(sevLbl)}</span>");
                        sb.AppendLine($"            <span class=\"pill {statusTone}\">{HtmlEsc(statusLabel)}</span>");
                        sb.AppendLine("          </div>");
                        sb.AppendLine("        </div>");

                        string basePoseName = toggleAttr.HasToggle ? PoseName(BasePoseOf(r.pose)) : pName;
                        sb.AppendLine("        <div class=\"spot-meta\">");
                        sb.AppendLine($"          <span class=\"pose-lbl\">{HtmlEsc(basePoseName)}</span>");
                        sb.AppendLine($"          <span class=\"pill t-neu num\">{r.seam.ToString("F1", ic)} mm seam · {r.segments} segs</span>");
                        if (r.closedLoop) sb.AppendLine("          <span class=\"pill t-neu\">Closed loop</span>");
                        if (r.edgeStrain >= 0.12f) sb.AppendLine($"          <span class=\"pill t-vis num\">Stretch +{(r.edgeStrain * 100f).ToString("F0", ic)}%</span>");
                        if (r.aoScore > 0f && r.aoScore < 0.999f) sb.AppendLine($"          <span class=\"pill t-neu num\">AO {Mathf.RoundToInt(r.aoScore * 100f)}%</span>");
                        if (!string.IsNullOrEmpty(r.submeshAttr)) sb.AppendLine($"          <span class=\"pill t-acc\">{HtmlEsc(r.submeshAttr)}</span>");
                        sb.AppendLine("        </div>");

                        if (toggleAttr.HasToggle)
                        {
                            string tCls = toggleAttr.IsDefaultAlso ? "t-neu" : "t-vis";
                            string tipAttr = !string.IsNullOrEmpty(toggleAttr.Tooltip) ? $" title=\"{HtmlEsc(toggleAttr.Tooltip)}\"" : "";
                            sb.AppendLine($"        <div class=\"callout {tCls}\"{tipAttr}>{HtmlEsc(toggleAttr.Headline)}</div>");
                        }
                        if (r.bodyFoldSelfContact)
                            sb.AppendLine("        <div class=\"callout t-vis\">Body fold self-contact — body self-intersects in this deep bend. Prefer an alpha mask over pushing the garment out.</div>");
                        else if (!string.IsNullOrEmpty(r.rootCauseHint))
                            sb.AppendLine($"        <div class=\"callout t-acc\">Diagnosis: {HtmlEsc(r.rootCauseHint)}</div>");

                        sb.AppendLine("        <div class=\"spot-foot\">");
                        sb.AppendLine($"          <button type=\"button\" class=\"btn btn-sec btn-xs\" onclick=\"toggleOccs({r.site},this)\" title=\"Show or hide every tested pose and state where this spot clips\">All Poses ({item.PoseCount})</button>");
                        if (hasBlender)
                            sb.AppendLine($"          <button type=\"button\" class=\"btn btn-sec btn-xs\" onclick=\"copyBlender({r.site},this)\" title=\"Copy Blender Python script to select these exact vertices\">Copy Blender Script</button>");
                        sb.AppendLine($"          <button type=\"button\" class=\"btn btn-sec btn-xs\" onclick=\"copySummary({r.site},this)\" title=\"Copy a one-line text summary of this spot\">Copy Text</button>");
                        sb.AppendLine("        </div>");

                        // Expandable occurrences drawer (all poses/states where this site clipped)
                        sb.AppendLine($"        <div class=\"occ-drawer\" id=\"occ-{r.site}\" hidden>");
                        sb.AppendLine("          <table class=\"mini-tbl\"><thead><tr><th>Pose / State</th><th>Status</th><th>Depth</th><th>Seam</th><th>Segs</th></tr></thead><tbody>");
                        foreach (var occ in item.Occurrences.Take(40))
                        {
                            string oTone = occ.visibility >= (int)CrossingIndex.Exposure.Open ? "t-acc" : (occ.visibility == (int)CrossingIndex.Exposure.Uncertain ? "t-vis" : "t-neu");
                            string oLabel = occ.contact ? "Contact"
                                : occ.visibility == (int)CrossingIndex.Exposure.ConfirmedVisible ? "Confirmed External"
                                : occ.visibility == (int)CrossingIndex.Exposure.Open ? "Likely External"
                                : occ.visibility == (int)CrossingIndex.Exposure.Uncertain ? "Unsure" : "Likely Internal";
                            sb.AppendLine($"            <tr><td>{HtmlEsc(PoseName(occ.pose))}</td><td><span class=\"pill {oTone}\">{HtmlEsc(oLabel)}</span></td><td class=\"num\">{HtmlEsc(Depth(occ.depth))}</td><td class=\"num\">{occ.seam.ToString("F2", ic)} mm</td><td class=\"num\">{occ.segments}</td></tr>");
                        }
                        if (item.Occurrences.Length > 40)
                            sb.AppendLine($"            <tr><td colspan=\"5\" class=\"meta\">+ {item.Occurrences.Length - 40} more occurrences</td></tr>");
                        sb.AppendLine("          </tbody></table>");
                        sb.AppendLine("        </div>");

                        sb.AppendLine("      </div>");
                        sb.AppendLine("    </article>");

                        // Matching compact Table View row
                        string tThumb = hasThumbs
                            ? (hasThisThumb ? $"<td><img class=\"th-sm\" loading=\"lazy\" src=\"data:image/jpeg;base64,{thumbB64}\" onclick=\"openLb({thisLbIdx})\" title=\"Click to zoom\" alt=\"\"></td>" : "<td><span class=\"meta\">—</span></td>")
                            : "";
                        string tToggleHtml = toggleAttr.HasToggle
                            ? $" <span class=\"pill {(toggleAttr.IsDefaultAlso ? "t-neu" : "t-vis")}\" title=\"{HtmlEsc(toggleAttr.Tooltip ?? "")}\">{HtmlEsc(toggleAttr.ShortLabel)}</span>"
                            : "";
                        string tAction = hasBlender
                            ? $"<button type=\"button\" class=\"btn btn-sec btn-xs\" onclick=\"copyBlender({r.site},this)\" title=\"Copy Blender selection script\">Blender</button>"
                            : $"<button type=\"button\" class=\"btn btn-sec btn-xs\" onclick=\"copySummary({r.site},this)\" title=\"Copy spot summary\">Copy</button>";
                        tableRowsSb.AppendLine($"      <tr {dataAttrs}><td><input type=\"checkbox\" class=\"site-chk\" data-site=\"{r.site}\" onchange=\"toggleFixed({r.site},this.checked)\"></td>{tThumb}<td class=\"num\">#{r.site}</td><td><strong>{HtmlEsc(pairTitle)}</strong>{(isC2C ? " <span class=\"pill t-acc\">Cloth</span>" : "")}</td><td>{HtmlEsc(bName)}</td><td>{HtmlEsc(pName)}{tToggleHtml}</td><td><span class=\"pill {statusTone}\">{HtmlEsc(statusLabel)}</span></td><td><span class=\"pill {sevTone} num\">{HtmlEsc(Depth(r.depth))}</span></td><td class=\"num\">{r.seam.ToString("F1", ic)} mm</td><td class=\"num\">{item.PoseCount}</td><td>{tAction}</td></tr>");
                    }
                    sb.AppendLine("  </div>");

                    // --- Table View container (hidden by default, toggled via Cards | Table) ---
                    sb.AppendLine("  <div id=\"spot-table-wrap\" class=\"tbl-wrap\" hidden>");
                    sb.AppendLine("    <table class=\"data-tbl\" id=\"spot-table\"><thead><tr><th style=\"width:28px\"></th>" + (hasThumbs ? "<th>Preview</th>" : "") + "<th>#</th><th>Garment</th><th>Bone</th><th>Worst Pose / Offending Toggle</th><th>Status</th><th>Depth</th><th>Seam</th><th>Poses</th><th>Action</th></tr></thead><tbody>");
                    sb.Append(tableRowsSb);
                    sb.AppendLine("    </tbody></table>");
                    sb.AppendLine("  </div>");
                }
                sb.AppendLine("</section>");

                // ==================== TAB 2: GARMENTS & POSES ====================
                sb.AppendLine("<section id=\"pane-gp\" class=\"pane\">");
                sb.AppendLine("  <div class=\"gp-grid\">");

                sb.AppendLine("    <div class=\"card\">");
                sb.AppendLine($"      <h2 class=\"sec-h\">Garments / Layers ({safeLayers.Length})</h2>");
                sb.AppendLine("      <p class=\"meta\" style=\"margin-bottom:10px\">Click a garment to filter the Spots tab.</p>");
                sb.AppendLine("      <div class=\"list-stack\">");
                foreach (var l in safeLayers)
                {
                    string term = l.label ?? "";
                    if (term.StartsWith("#", StringComparison.Ordinal))
                    {
                        int sp = term.IndexOf(' ');
                        if (sp > 0 && sp + 1 < term.Length) term = term.Substring(sp + 1);
                    }
                    string fName = Friendly(term);
                    sb.AppendLine($"        <button type=\"button\" class=\"row-card row-click\" onclick=\"filterByGarment({JsonStr(fName)})\">");
                    sb.AppendLine("          <div class=\"rc-main\">");
                    sb.AppendLine($"            <strong>{HtmlEsc(fName)}</strong>");
                    sb.AppendLine($"            <span class=\"meta num\">{l.sites} sites · {l.contacts} contacts · {l.pairs} pairs · {l.segments.ToString("N0", ic)} segs</span>");
                    sb.AppendLine("          </div>");
                    sb.AppendLine("          <div class=\"rc-right\">");
                    if (l.external > 0) sb.AppendLine($"            <span class=\"pill t-acc num\">{l.external} external</span>");
                    if (l.depth > 0f) sb.AppendLine($"            <span class=\"pill {HtmlSevClass(l.depth)} num\">{HtmlEsc(HtmlSevLabel(l.depth))}</span>");
                    else sb.AppendLine("            <span class=\"pill t-ok\">Clean</span>");
                    sb.AppendLine("          </div>");
                    sb.AppendLine("        </button>");
                }
                sb.AppendLine("      </div>");
                sb.AppendLine("    </div>");

                sb.AppendLine("    <div class=\"card\">");
                sb.AppendLine("      <div class=\"row-head\">");
                sb.AppendLine($"        <h2 class=\"sec-h\" style=\"margin:0\">Poses &amp; States ({safePoses.Length})</h2>");
                sb.AppendLine("        <input class=\"flt flt-sm\" id=\"poseQ\" type=\"search\" placeholder=\"Filter poses...\" oninput=\"filterPoses()\">");
                sb.AppendLine("      </div>");
                sb.AppendLine("      <div id=\"pose-list\" class=\"list-stack\" style=\"margin-top:10px\">");
                foreach (var grp in safePoses.GroupBy(x => ClassifyPoseGroup(x.label)).OrderBy(g => (int)g.Key))
                {
                    string gTitle = PoseGroupNames[(int)grp.Key];
                    sb.AppendLine($"        <div class=\"pose-grp\" data-grp=\"{HtmlEsc(gTitle.ToLowerInvariant())}\">");
                    sb.AppendLine($"          <div class=\"grp-lbl\">{HtmlEsc(gTitle)} ({grp.Count()})</div>");
                    foreach (var p in grp.OrderByDescending(x => x.external).ThenByDescending(x => x.sites))
                    {
                        string pn = PoseName(p.label);
                        sb.AppendLine($"          <div class=\"row-card pose-item\" data-pq=\"{HtmlEsc((pn + " " + p.label).ToLowerInvariant())}\">");
                        sb.AppendLine("            <div class=\"rc-main\">");
                        sb.AppendLine($"              <strong>{HtmlEsc(pn)}</strong>");
                        sb.AppendLine($"              <span class=\"meta num\">{p.sites} sites · {p.contacts} contacts · {p.pairs} pairs · {p.segments.ToString("N0", ic)} segs</span>");
                        sb.AppendLine("            </div>");
                        sb.AppendLine("            <div class=\"rc-right\">");
                        if (p.external > 0) sb.AppendLine($"              <span class=\"pill t-acc num\">{p.external} external</span>");
                        if (p.depth > 0f) sb.AppendLine($"              <span class=\"pill {HtmlSevClass(p.depth)} num\">{HtmlEsc(HtmlSevLabel(p.depth))}</span>");
                        else sb.AppendLine("              <span class=\"pill t-ok\">Clean</span>");
                        sb.AppendLine("            </div>");
                        sb.AppendLine("          </div>");
                    }
                    sb.AppendLine("        </div>");
                }
                sb.AppendLine("      </div>");
                sb.AppendLine("    </div>");

                sb.AppendLine("  </div>");
                sb.AppendLine("</section>");

                // ==================== TAB 3: COVERAGE & CONTROLS ====================
                sb.AppendLine("<section id=\"pane-cov\" class=\"pane\">");

                // Coverage Card
                sb.AppendLine("  <div class=\"card\" style=\"margin-bottom:14px\">");
                sb.AppendLine("    <div class=\"row-head\" style=\"margin-bottom:10px\">");
                sb.AppendLine("      <div>");
                sb.AppendLine("        <h2 class=\"sec-h\" style=\"margin:0 0 6px\">Scan Coverage</h2>");
                sb.AppendLine("        <div class=\"pill-row\">");
                sb.AppendLine($"          <span class=\"pill t-neu num\">{allPairs.Count} pairs tested</span>");
                sb.AppendLine($"          <span class=\"pill {(pairCrossings.Count > 0 ? "t-acc" : "t-ok")} num\">{pairCrossings.Count} with crossings</span>");
                sb.AppendLine($"          <span class=\"pill {(d.gaps > 0 ? "t-vis" : "t-ok")} num\">{d.gaps} {(d.gaps == 1 ? "gap" : "gaps")}</span>");
                if (gapsAndSkips.Length > 0) sb.AppendLine($"          <span class=\"pill t-neu num\">{gapsAndSkips.Length} skips/notices</span>");
                sb.AppendLine("        </div>");
                if (!string.IsNullOrEmpty(modeNote))
                    sb.AppendLine($"        <div class=\"meta\" style=\"margin-top:6px\">{HtmlEsc(modeNote + (string.IsNullOrEmpty(timingNote) ? "" : " · " + timingNote))}</div>");
                sb.AppendLine("      </div>");
                sb.AppendLine("      <input class=\"flt flt-sm\" id=\"covQ\" type=\"search\" placeholder=\"Filter coverage...\" oninput=\"filterCov()\">");
                sb.AppendLine("    </div>");

                sb.AppendLine("    <div class=\"seg\" style=\"margin-bottom:10px\">");
                sb.AppendLine($"      <button type=\"button\" class=\"seg-btn active\" id=\"cov-btn-cross\" onclick=\"setCovMode('cross')\">Crossings ({pairCrossings.Count})</button>");
                sb.AppendLine($"      <button type=\"button\" class=\"seg-btn\" id=\"cov-btn-skips\" onclick=\"setCovMode('skips')\">Skips &amp; Gaps ({gapsAndSkips.Length})</button>");
                sb.AppendLine($"      <button type=\"button\" class=\"seg-btn\" id=\"cov-btn-all\" onclick=\"setCovMode('all')\">All Pairs ({allPairs.Count})</button>");
                sb.AppendLine($"      <button type=\"button\" class=\"seg-btn\" id=\"cov-btn-raw\" onclick=\"setCovMode('raw')\">Raw Log ({safeCoverage.Length})</button>");
                sb.AppendLine("    </div>");

                sb.AppendLine("    <div id=\"cov-cross\" class=\"cov-pane list-stack\">");
                if (pairCrossings.Count == 0)
                    sb.AppendLine("      <div class=\"meta\">No intersecting surface pairs recorded.</div>");
                else foreach (var p in pairCrossings.Take(300))
                {
                    string pn = PoseName(p.Pose), gn = Friendly(p.Garment);
                    string pTone = p.Segs >= 250 ? "t-vis" : "t-acc";
                    sb.AppendLine($"      <button type=\"button\" class=\"row-card row-click cov-row\" onclick=\"filterByGarment({JsonStr(gn)})\" data-cq=\"{HtmlEsc((gn + " " + pn + " " + p.Pose).ToLowerInvariant())}\"><div class=\"rc-main\"><strong>{HtmlEsc(gn)}</strong><span class=\"meta\">{HtmlEsc(pn)}</span></div><div class=\"rc-right\"><span class=\"meta num\">{HtmlEsc(CompactHtmlTriCount(p.Tris))}</span><span class=\"pill {pTone} num\">{p.Segs.ToString("N0", ic)} segs</span></div></button>");
                }
                if (pairCrossings.Count > 300) sb.AppendLine($"      <div class=\"meta\">Showing first 300 of {pairCrossings.Count} crossing pairs.</div>");
                sb.AppendLine("    </div>");

                sb.AppendLine("    <div id=\"cov-skips\" class=\"cov-pane list-stack\" hidden>");
                if (gapsAndSkips.Length == 0)
                    sb.AppendLine("      <div class=\"callout t-ok\">No exclusions, skips, or coverage gaps recorded.</div>");
                else foreach (var item in gapsAndSkips)
                {
                    string cntPill = item.Count > 1 ? $"<span class=\"pill t-neu num\" title=\"Recorded across {item.Count} tested states\">×{item.Count}</span>" : "";
                    sb.AppendLine($"      <div class=\"row-card cov-row\" data-cq=\"{HtmlEsc((item.Badge + " " + item.Text).ToLowerInvariant())}\"><div class=\"rc-left\"><span class=\"pill {item.Tone}\">{HtmlEsc(item.Badge)}</span><span>{HtmlEsc(item.Text)}</span></div><div class=\"rc-right\">{cntPill}</div></div>");
                }
                sb.AppendLine("    </div>");

                sb.AppendLine("    <div id=\"cov-all\" class=\"cov-pane list-stack\" hidden>");
                foreach (var p in allPairs.Take(400))
                {
                    string pn = PoseName(p.Pose), gn = Friendly(p.Garment);
                    string segBadge = p.Segs > 0
                        ? $"<span class=\"pill {(p.Segs >= 250 ? "t-vis" : "t-acc")} num\">{p.Segs.ToString("N0", ic)} segs</span>"
                        : "<span class=\"pill t-ok\">Clean</span>";
                    sb.AppendLine($"      <div class=\"row-card cov-row\" data-cq=\"{HtmlEsc((gn + " " + pn + " " + p.Pose).ToLowerInvariant())}\"><div class=\"rc-main\"><strong>{HtmlEsc(gn)}</strong><span class=\"meta\">{HtmlEsc(pn)}</span></div><div class=\"rc-right\"><span class=\"meta num\">{HtmlEsc(CompactHtmlTriCount(p.Tris))}</span>{segBadge}</div></div>");
                }
                if (allPairs.Count > 400) sb.AppendLine($"      <div class=\"meta\">Showing first 400 of {allPairs.Count} pairs.</div>");
                sb.AppendLine("    </div>");

                sb.AppendLine("    <div id=\"cov-raw\" class=\"cov-pane\" hidden>");
                sb.AppendLine("      <pre class=\"raw-log\">");
                foreach (var line in safeCoverage.Take(500)) sb.AppendLine(HtmlEsc(line));
                if (safeCoverage.Length > 500) sb.AppendLine($"... ({safeCoverage.Length - 500} more lines omitted)");
                sb.AppendLine("      </pre>");
                sb.AppendLine("    </div>");
                sb.AppendLine("  </div>");

                // Controls Card (when Play Mode auto-sweep data exists)
                if (groupedControls.Length > 0 || !string.IsNullOrEmpty(planLine))
                {
                    sb.AppendLine("  <div class=\"card\" style=\"margin-bottom:14px\">");
                    sb.AppendLine("    <h2 class=\"sec-h\" style=\"margin:0 0 6px\">Menu &amp; Toggle Controls Sweep</h2>");
                    sb.AppendLine("    <div class=\"pill-row\" style=\"margin-bottom:6px\">");
                    sb.AppendLine($"      <span class=\"pill t-acc num\">{ctlTested} tested</span>");
                    sb.AppendLine($"      <span class=\"pill t-neu num\">{ctlSkipped} skipped / reused</span>");
                    sb.AppendLine($"      <span class=\"pill {(ctlDeferred > 0 ? "t-vis" : "t-ok")} num\">{ctlDeferred} deferred / gaps</span>");
                    sb.AppendLine("    </div>");
                    if (!string.IsNullOrEmpty(planLine)) sb.AppendLine($"    <div class=\"meta\">{HtmlEsc(planLine)}</div>");
                    if (!string.IsNullOrEmpty(sweepSummary)) sb.AppendLine($"    <div class=\"meta\" style=\"margin-bottom:8px\">{HtmlEsc(sweepSummary)}</div>");
                    sb.AppendLine("    <div class=\"seg\" style=\"margin:8px 0 10px\">");
                    sb.AppendLine($"      <button type=\"button\" class=\"seg-btn active\" id=\"ctl-btn-all\" onclick=\"setCtlMode('all')\">All ({groupedControls.Length})</button>");
                    sb.AppendLine($"      <button type=\"button\" class=\"seg-btn\" id=\"ctl-btn-tested\" onclick=\"setCtlMode('tested')\">Tested ({ctlTested})</button>");
                    sb.AppendLine($"      <button type=\"button\" class=\"seg-btn\" id=\"ctl-btn-skipped\" onclick=\"setCtlMode('skipped')\">Skipped ({ctlSkipped})</button>");
                    sb.AppendLine($"      <button type=\"button\" class=\"seg-btn\" id=\"ctl-btn-deferred\" onclick=\"setCtlMode('deferred')\">Deferred ({ctlDeferred})</button>");
                    sb.AppendLine("    </div>");
                    sb.AppendLine("    <div class=\"list-stack\" id=\"ctl-list\">");
                    foreach (var item in groupedControls)
                    {
                        string grpCat = (item.Badge == "TESTED" || item.Badge == "COMBO" || item.Badge == "ISOLATED" || item.Badge == "SELF-RESET")
                            ? "tested"
                            : ((item.Badge == "SKIPPED" || item.Badge == "EQUIV") ? "skipped" : "deferred");
                        string cntPill = item.Count > 1 ? $"<span class=\"pill t-neu num\">×{item.Count}</span>" : "";
                        sb.AppendLine($"      <div class=\"row-card ctl-row\" data-cg=\"{grpCat}\"><div class=\"rc-left\"><span class=\"pill {item.Tone}\">{HtmlEsc(item.Badge)}</span><span>{HtmlEsc(item.Text)}</span></div><div class=\"rc-right\">{cntPill}</div></div>");
                    }
                    sb.AppendLine("    </div>");
                    sb.AppendLine("  </div>");
                }

                // Skipped Renderers & Near-Misses
                if (d.skippedRenderers != null && d.skippedRenderers.Length > 0)
                {
                    sb.AppendLine($"  <details class=\"card det\"><summary>Skipped / Excluded Renderers ({d.skippedRenderers.Length})</summary><div class=\"tbl-wrap\" style=\"margin-top:10px\"><table class=\"data-tbl\"><thead><tr><th>Renderer Path</th><th>Reason</th></tr></thead><tbody>");
                    foreach (var sr in d.skippedRenderers)
                        sb.AppendLine($"    <tr><td>{HtmlEsc(sr.path)}</td><td>{HtmlEsc(sr.reason)}</td></tr>");
                    sb.AppendLine("  </tbody></table></div></details>");
                }

                if (d.nearMissNotes != null && d.nearMissNotes.Length > 0)
                {
                    sb.AppendLine($"  <details class=\"card det\"><summary>Z-Fighting / Near-Miss Warnings ({d.nearMissNotes.Length})</summary><pre class=\"raw-log\" style=\"margin-top:10px\">");
                    foreach (var nm in d.nearMissNotes.Take(200)) sb.AppendLine(HtmlEsc(nm));
                    if (d.nearMissNotes.Length > 200) sb.AppendLine($"... ({d.nearMissNotes.Length - 200} more omitted)");
                    sb.AppendLine("  </pre></details>");
                }

                if (d.embeddedNotes != null && d.embeddedNotes.Length > 0)
                {
                    sb.AppendLine($"  <details class=\"card det\"><summary>Embedded Protrusions ({d.embeddedNotes.Length})</summary><pre class=\"raw-log\" style=\"margin-top:10px\">");
                    foreach (var em in d.embeddedNotes.Take(200)) sb.AppendLine(HtmlEsc(em));
                    sb.AppendLine("  </pre></details>");
                }

                sb.AppendLine("</section>");
                sb.AppendLine("</main>");

                // Lightbox with Prev/Next navigation
                sb.AppendLine("<div id=\"lb\" class=\"lb\" onclick=\"if(event.target===this)closeLb()\">");
                sb.AppendLine("  <div class=\"lb-box\">");
                sb.AppendLine("    <div class=\"lb-bar\"><span id=\"lb-cnt\" class=\"pill t-neu num\"></span><div class=\"lb-nav\"><button type=\"button\" class=\"btn btn-sec btn-xs\" onclick=\"stepLb(-1)\" title=\"Previous preview (←)\">‹ Prev</button><button type=\"button\" class=\"btn btn-sec btn-xs\" onclick=\"stepLb(1)\" title=\"Next preview (→)\">Next ›</button><button type=\"button\" class=\"btn btn-sec btn-xs\" onclick=\"closeLb()\" title=\"Close preview (Esc)\">Close (Esc)</button></div></div>");
                sb.AppendLine("    <img id=\"lbi\" src=\"\" alt=\"Spot preview\">");
                sb.AppendLine("    <div id=\"lbc\" class=\"lb-cap\"></div>");
                sb.AppendLine("  </div>");
                sb.AppendLine("</div>");
                sb.AppendLine("<div id=\"toast\" class=\"toast\" role=\"status\" aria-live=\"polite\"></div>");

                // Safe JSON payload for Blender scripts & text summaries (zero XSS risk)
                sb.AppendLine("<script id=\"report-payload\" type=\"application/json\">");
                sb.Append("{\"key\":").Append(JsonStr(reportKey)).Append(",\"blender\":{");
                bool firstB = true;
                foreach (var kv in blenderScripts)
                {
                    if (!firstB) sb.Append(',');
                    firstB = false;
                    sb.Append('"').Append(kv.Key).Append("\":").Append(JsonStr(kv.Value));
                }
                sb.Append("},\"summary\":{");
                bool firstS = true;
                foreach (var kv in summaryTexts)
                {
                    if (!firstS) sb.Append(',');
                    firstS = false;
                    sb.Append('"').Append(kv.Key).Append("\":").Append(JsonStr(kv.Value));
                }
                sb.AppendLine("}}");
                sb.AppendLine("</script>");

                sb.AppendLine("<script>");
                AppendHtmlScript(sb);
                sb.AppendLine("</script>");
                sb.AppendLine("</body></html>");

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                long kb = new FileInfo(path).Length / 1024;
                int pCnt = spotJpgBase64 != null ? spotJpgBase64.Count : 0;
                if (interactive) Application.OpenURL(new Uri(path).AbsoluteUri);
                CrossingRigSupport.Log.Info($"Exported HTML report ({kb:N0} KB, {pCnt} embedded previews): {Path.GetFileName(path)}");
                return path;
            }
            catch (Exception ex)
            {
                CrossingRigSupport.Log.Warn("HTML export failed: " + ex.Message);
                if (interactive) EditorUtility.DisplayDialog("HTML Export Failed", "Could not write or open the HTML report:\n" + ex.Message, "OK");
                return null;
            }
        }

        static void AppendHtmlStyles(StringBuilder sb)
        {
            sb.AppendLine(@"
:root{
  --bg:#1B1E23;--header:#16191D;--surface:#242830;--surface-hov:#2B313C;--track:#15181C;
  --border:#323946;--border-hov:#454F61;--div:#2B313C;
  --text:#EDF1F7;--text-sec:#9BA6B6;--text-dim:#737F91;
  --accent:#1F9E89;--accent-text:#63E2CB;
  --major:#FF8585;--major-bg:rgba(219,71,71,.16);--major-bd:rgba(219,71,71,.46);
  --vis:#F7C668;--vis-bg:rgba(232,168,56,.16);--vis-bd:rgba(232,168,56,.46);
  --shal:#F5A46C;--shal-bg:rgba(232,128,61,.15);--shal-bd:rgba(232,128,61,.42);
  --ok:#5CE0B2;--ok-bg:rgba(46,184,138,.16);--ok-bd:rgba(46,184,138,.45);
  --acc-bg:rgba(31,158,137,.16);--acc-bd:rgba(31,158,137,.45);
  --neu-bg:rgba(148,163,184,.12);--neu-bd:rgba(148,163,184,.28);--neu-fg:#C6CFDB;
  --btn-bg:#2D333E;--btn-hov:#373F4D;--btn-bd:#3F4858;--seg-act:#2F3643;--seg-act-bd:#465164;
  color-scheme:dark;
}
html[data-theme='light']{
  --bg:#ECEFF3;--header:#E2E6EC;--surface:#F8F9FB;--surface-hov:#EDF1F6;--track:#DCE1E9;
  --border:#CDD5E0;--border-hov:#AEB9C8;--div:#D7DEE8;
  --text:#171C24;--text-sec:#4A5568;--text-dim:#6B778C;
  --accent:#128270;--accent-text:#0D6B5B;
  --major:#A81E1E;--major-bg:rgba(196,43,43,.11);--major-bd:rgba(196,43,43,.38);
  --vis:#8F5404;--vis-bg:rgba(181,112,13,.12);--vis-bd:rgba(181,112,13,.40);
  --shal:#9E3E0B;--shal-bg:rgba(194,82,23,.11);--shal-bd:rgba(194,82,23,.38);
  --ok:#116B47;--ok-bg:rgba(20,128,87,.12);--ok-bd:rgba(20,128,87,.38);
  --acc-bg:rgba(18,130,112,.12);--acc-bd:rgba(18,130,112,.38);
  --neu-bg:rgba(74,85,104,.09);--neu-bd:rgba(74,85,104,.25);--neu-fg:#3B4554;
  --btn-bg:#FFFFFF;--btn-hov:#F1F4F8;--btn-bd:#C2CBD8;--seg-act:#FFFFFF;--seg-act-bd:#BAC5D4;
  color-scheme:light;
}
*{box-sizing:border-box}
::selection{background:var(--accent);color:#fff}
body{margin:0;background:var(--bg);color:var(--text);font-family:system-ui,-apple-system,'Segoe UI',Roboto,Inter,sans-serif;font-size:13.5px;line-height:1.48;-webkit-font-smoothing:antialiased}
.num{font-variant-numeric:tabular-nums}
.ico{width:14px;height:14px;display:inline-flex;align-items:center;justify-content:center;flex-shrink:0}
.topbar{position:sticky;top:0;z-index:40;background:var(--header);border-bottom:1px solid var(--border)}
.topbar-in{max-width:1200px;margin:0 auto;padding:10px 20px;display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap}
.brand{display:flex;align-items:center;gap:10px;min-width:0}
.brand h1{margin:0;font-size:17px;font-weight:700;letter-spacing:-.015em;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.top-actions{display:flex;align-items:center;gap:6px}
.wrap{max-width:1200px;margin:0 auto;padding:18px 20px 44px}
.card{background:var(--surface);border:1px solid var(--border);border-radius:8px;padding:14px 16px}
.summary-card{margin-bottom:14px}
.sum-head{display:flex;align-items:flex-start;justify-content:space-between;gap:12px;flex-wrap:wrap}
.verdict{font-size:18px;font-weight:700;letter-spacing:-.015em;margin-bottom:3px}
.v-ok{color:var(--ok)}.v-warn{color:var(--text)}
.meta{color:var(--text-sec);font-size:12px}
.sum-alerts{display:flex;align-items:center;gap:6px;flex-wrap:wrap}
.vis-bar{height:7px;background:var(--track);border-radius:4px;overflow:hidden;display:flex;margin:12px 0 10px}
.vb-open{background:var(--accent)}.vb-unc{background:var(--vis)}.vb-hid{background:var(--border)}
.stat-strip{display:flex;flex-wrap:wrap;gap:16px;padding-top:2px}
.stat{display:flex;align-items:center;gap:6px;font-size:12.5px;color:var(--text-sec)}
.stat strong{color:var(--text);font-size:14px}
.dot{width:8px;height:8px;border-radius:50%;display:inline-block}
.d-open{background:var(--accent)}.d-unc{background:var(--vis)}.d-hid{background:var(--border-hov)}
.btn{display:inline-flex;align-items:center;gap:5px;border-radius:6px;padding:0 11px;height:30px;font-size:12px;font-weight:500;cursor:pointer;border:1px solid transparent;font-family:inherit;transition:background .12s,border-color .12s}
.btn:focus-visible,.flt:focus-visible,.seg-btn:focus-visible,.row-click:focus-visible,.thumb-btn:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
.btn-sec{background:var(--btn-bg);color:var(--text);border-color:var(--btn-bd)}
.btn-sec:hover{background:var(--btn-hov);border-color:var(--border-hov)}
.btn-subtle{background:transparent;color:var(--text-sec);border-color:transparent}
.btn-subtle:hover{background:var(--surface-hov);color:var(--text)}
.btn-xs{height:26px;padding:0 9px;font-size:11.5px}
.seg{display:flex;background:var(--track);border:1px solid var(--border);border-radius:7px;padding:3px;gap:3px}
.seg-sm{padding:2px;gap:2px}
.seg-btn{flex:1;height:28px;border:1px solid transparent;border-radius:5px;background:transparent;color:var(--text-sec);font-size:12px;font-weight:500;cursor:pointer;font-family:inherit;padding:0 10px;white-space:nowrap}
.seg-sm .seg-btn{height:26px;padding:0 10px;font-size:11.5px}
.seg-btn:hover:not(.active){background:var(--surface-hov);color:var(--text)}
.seg-btn.active{background:var(--seg-act);border-color:var(--seg-act-bd);color:var(--text);font-weight:600}
.seg-accent .seg-btn{height:32px;font-size:12.5px}
.seg-accent .seg-btn.active{background:var(--accent);border-color:var(--accent);color:#fff;font-weight:700}
.vis-tabs{margin-bottom:8px}
.pair-tabs{margin-bottom:10px}
.main-tabs{margin-bottom:14px}
.pane{display:none}.pane.active{display:block}
.pill,.pill-btn{display:inline-flex;align-items:center;gap:4px;padding:2px 8px;border-radius:4px;font-size:11px;font-weight:600;border:1px solid transparent;white-space:nowrap;line-height:1.4}
.pill-btn{cursor:pointer;font-family:inherit}
.pill-row{display:flex;flex-wrap:wrap;gap:5px;align-items:center}
.t-major{background:var(--major-bg);border-color:var(--major-bd);color:var(--major)}
.t-vis{background:var(--vis-bg);border-color:var(--vis-bd);color:var(--vis)}
.t-shal{background:var(--shal-bg);border-color:var(--shal-bd);color:var(--shal)}
.t-ok{background:var(--ok-bg);border-color:var(--ok-bd);color:var(--ok)}
.t-acc{background:var(--acc-bg);border-color:var(--acc-bd);color:var(--accent-text)}
.t-neu{background:var(--neu-bg);border-color:var(--neu-bd);color:var(--neu-fg)}
.toolbar{display:flex;flex-wrap:wrap;gap:7px;align-items:center;margin-bottom:8px}
.search-wrap{position:relative;flex:1;min-width:210px;display:flex;align-items:center}
.s-ico{position:absolute;left:9px;color:var(--text-dim);pointer-events:none}
.search-wrap .flt{width:100%;padding-left:29px}
.flt{height:32px;background:var(--surface);border:1px solid var(--border);color:var(--text);border-radius:6px;padding:0 10px;font-size:12.5px;font-family:inherit}
.flt-sm{height:28px;font-size:12px;min-width:170px}
select.flt{cursor:pointer}
.chk-inline{display:inline-flex;align-items:center;gap:5px;font-size:12px;color:var(--text-sec);cursor:pointer;padding:0 4px;user-select:none}
.subbar{display:flex;justify-content:space-between;align-items:center;gap:10px;flex-wrap:wrap;margin-bottom:10px}
.notice{background:var(--acc-bg);border:1px solid var(--acc-bd);color:var(--accent-text);border-radius:6px;padding:8px 12px;font-size:12px;margin-bottom:10px}
.spot-list{display:flex;flex-direction:column;gap:8px}
.spot-card{display:flex;gap:14px;background:var(--surface);border:1px solid var(--border);border-radius:8px;padding:12px 14px;transition:border-color .12s,opacity .15s}
.spot-card:hover{border-color:var(--border-hov)}
.spot-card.is-fixed{opacity:.52}
.spot-card.is-fixed .spot-title strong{text-decoration:line-through}
.thumb-btn{position:relative;flex-shrink:0;width:192px;height:96px;padding:0;border:1px solid var(--border);border-radius:6px;overflow:hidden;background:var(--track);cursor:zoom-in;align-self:flex-start}
.thumb-btn:hover{border-color:var(--accent)}
.thumb{width:100%;height:100%;object-fit:cover;display:block}
.thumb-tag{position:absolute;left:4px;bottom:4px;background:rgba(14,17,22,.82);color:#e6edf3;font-size:9.5px;font-weight:600;padding:1px 5px;border-radius:3px}
.spot-body{flex:1;min-width:0;display:flex;flex-direction:column;gap:6px}
.spot-top{display:flex;align-items:center;gap:8px;flex-wrap:wrap}
.fix-chk{display:inline-flex;align-items:center;cursor:pointer}
.fix-chk input{width:15px;height:15px;accent-color:var(--accent);cursor:pointer;margin:0}
.spot-title{flex:1;min-width:160px;font-size:14px}
.spot-title .sep{color:var(--text-dim);margin:0 2px}
.site-id{color:var(--text-dim);font-size:12px;font-weight:500;margin-left:4px}
.spot-pills{display:flex;gap:5px;flex-wrap:wrap;align-items:center}
.spot-meta{display:flex;gap:6px;flex-wrap:wrap;align-items:center}
.pose-lbl{font-size:12.5px;color:var(--text-sec);font-weight:500}
.callout{border:1px solid transparent;border-radius:5px;padding:6px 10px;font-size:12px;line-height:1.45}
.spot-foot{display:flex;gap:6px;flex-wrap:wrap;align-items:center;padding-top:2px}
.occ-drawer{margin-top:4px;background:var(--track);border:1px solid var(--border);border-radius:6px;padding:6px 8px;overflow-x:auto}
.mini-tbl,.data-tbl{width:100%;border-collapse:collapse;font-size:12px}
.mini-tbl th,.mini-tbl td,.data-tbl th,.data-tbl td{padding:6px 8px;text-align:left;border-bottom:1px solid var(--div)}
.mini-tbl th,.data-tbl th{color:var(--text-sec);font-weight:600;font-size:11.5px}
.mini-tbl tr:last-child td,.data-tbl tr:last-child td{border-bottom:none}
.tbl-wrap{background:var(--surface);border:1px solid var(--border);border-radius:8px;overflow-x:auto}
.data-tbl thead th{background:var(--header)}
.data-tbl tr.is-fixed{opacity:.5}
.th-sm{width:96px;height:48px;object-fit:cover;border-radius:4px;border:1px solid var(--border);cursor:zoom-in;display:block;background:var(--track)}
.th-sm:hover{border-color:var(--accent)}
.gp-grid{display:grid;grid-template-columns:minmax(280px,1fr) minmax(320px,1.4fr);gap:14px;align-items:start}
.sec-h{margin:0 0 4px;font-size:15px;font-weight:700}
.row-head{display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap}
.list-stack{display:flex;flex-direction:column;gap:5px}
.row-card{display:flex;align-items:center;justify-content:space-between;gap:10px;background:var(--track);border:1px solid var(--border);border-radius:6px;padding:8px 11px;width:100%;text-align:left;color:var(--text);font-family:inherit;font-size:12.5px}
.row-click{cursor:pointer;transition:background .12s,border-color .12s}
.row-click:hover{background:var(--surface-hov);border-color:var(--border-hov)}
.rc-main{display:flex;flex-direction:column;gap:1px;min-width:0;flex:1}
.rc-main strong{font-size:13px;overflow:hidden;text-overflow:ellipsis}
.rc-left{display:flex;align-items:center;gap:8px;min-width:0;flex:1;word-break:break-word}
.rc-right{display:flex;align-items:center;gap:6px;flex-shrink:0;flex-wrap:wrap;justify-content:flex-end}
.grp-lbl{font-size:11.5px;font-weight:700;color:var(--accent-text);margin:10px 0 4px}
.pose-grp:first-child .grp-lbl{margin-top:0}
.raw-log{background:var(--track);border:1px solid var(--border);border-radius:6px;padding:12px;margin:0;overflow:auto;max-height:520px;font-size:11.5px;line-height:1.5;color:var(--text-sec);font-family:ui-monospace,SFMono-Regular,Consolas,monospace}
.det{margin-bottom:10px}
.det summary{cursor:pointer;font-weight:600;font-size:13.5px;list-style:none;display:flex;align-items:center;gap:6px}
.det summary::-webkit-details-marker{display:none}
.det summary::before{content:'▸';color:var(--text-dim);font-size:12px}
.det[open] summary::before{content:'▾'}
.lb{display:none;position:fixed;inset:0;background:rgba(10,12,16,.88);z-index:200;align-items:center;justify-content:center;padding:24px}
.lb.open{display:flex}
.lb-box{max-width:min(94vw,860px);background:var(--surface);border:1px solid var(--border-hov);border-radius:10px;padding:12px;display:flex;flex-direction:column;gap:10px;box-shadow:0 20px 56px rgba(0,0,0,.55)}
.lb-bar{display:flex;align-items:center;justify-content:space-between;gap:10px}
.lb-nav{display:flex;gap:6px;align-items:center}
.lb-box img{max-width:100%;max-height:72vh;border-radius:6px;border:1px solid var(--border);display:block;margin:0 auto;background:#0b0e13}
.lb-cap{color:var(--text-sec);font-size:12.5px;text-align:center}
.toast{position:fixed;right:20px;bottom:20px;z-index:300;background:#101318;color:#F3F6FA;border:1px solid #4C586D;border-radius:6px;padding:8px 14px;font-size:12.5px;font-weight:500;opacity:0;transform:translateY(8px);pointer-events:none;transition:opacity .16s,transform .16s}
.toast.show{opacity:1;transform:translateY(0)}
.empty-pass{text-align:center;padding:28px 18px}
@media(max-width:860px){.gp-grid{grid-template-columns:1fr}.spot-card{flex-direction:column}.thumb-btn{width:100%;height:160px}}
@media print{
  html,html[data-theme='dark']{--bg:#fff;--header:#fff;--surface:#fff;--track:#f6f7f9;--border:#d0d7de;--div:#e5e7eb;--text:#111;--text-sec:#444;--text-dim:#666}
  .topbar,.main-tabs,.toolbar,.spot-foot,.top-actions,.lb,.toast,.fix-chk{display:none!important}
  .pane{display:block!important}.spot-card{break-inside:avoid}
}");
        }

        static void AppendHtmlScript(StringBuilder sb)
        {
            sb.AppendLine(@"
(function(){
  var payload={key:'vrc_clip',blender:{},summary:{}};
  try{payload=JSON.parse(document.getElementById('report-payload').textContent);}catch(e){}
  var fixedMap={};
  try{fixedMap=JSON.parse(localStorage.getItem(payload.key)||'{}')||{};}catch(e){}
  var viewMode='cards',statusFilter='all',pairFilter='all',lbItems=[],lbCur=0,toastTimer=null;
  var sunSvg='<svg viewBox=""0 0 16 16"" fill=""none"" stroke=""currentColor"" stroke-width=""1.5""><circle cx=""8"" cy=""8"" r=""3""/><path d=""M8 1.5v1.6M8 12.9v1.6M1.5 8h1.6M12.9 8h1.6M3.4 3.4l1.1 1.1M11.5 11.5l1.1 1.1M12.6 3.4l-1.1 1.1M4.5 11.5l-1.1 1.1""/></svg>';
  var moonSvg='<svg viewBox=""0 0 16 16"" fill=""none"" stroke=""currentColor"" stroke-width=""1.5""><path d=""M13 9.8A5.5 5.5 0 0 1 6.2 3a5.5 5.5 0 1 0 6.8 6.8z""/></svg>';

  function setTheme(t){
    document.documentElement.setAttribute('data-theme',t);
    var lbl=document.getElementById('themeLbl'),ico=document.getElementById('themeIco');
    if(lbl)lbl.textContent=(t==='light'?'Dark':'Light');
    if(ico)ico.innerHTML=(t==='light'?moonSvg:sunSvg);
    try{localStorage.setItem('vrc_clipping_theme',t);}catch(e){}
  }
  window.toggleTheme=function(){setTheme(document.documentElement.getAttribute('data-theme')==='light'?'dark':'light');};
  try{var savedT=localStorage.getItem('vrc_clipping_theme');setTheme(savedT==='light'?'light':'dark');}catch(e){setTheme('dark');}

  function showToast(msg){
    var el=document.getElementById('toast'); if(!el)return;
    el.textContent=msg; el.classList.add('show');
    clearTimeout(toastTimer); toastTimer=setTimeout(function(){el.classList.remove('show');},2200);
  }
  function copyText(txt,msg){
    if(navigator.clipboard&&navigator.clipboard.writeText){
      navigator.clipboard.writeText(txt).then(function(){showToast(msg);},function(){fallbackCopy(txt,msg);});
    }else fallbackCopy(txt,msg);
  }
  function fallbackCopy(txt,msg){
    var ta=document.createElement('textarea'); ta.value=txt; ta.style.position='fixed'; ta.style.opacity='0';
    document.body.appendChild(ta); ta.select(); try{document.execCommand('copy');showToast(msg);}catch(e){}
    document.body.removeChild(ta);
  }
  window.copyBlender=function(site,btn){
    var sc=payload.blender&&payload.blender[String(site)]; if(!sc)return;
    copyText(sc,'Copied Blender script for Site #'+site);
    if(btn){var old=btn.textContent;btn.textContent='Copied!';setTimeout(function(){btn.textContent=old;},1200);}
  };
  window.copySummary=function(site,btn){
    var sm=payload.summary&&payload.summary[String(site)]; if(!sm)return;
    copyText(sm,'Copied summary for Site #'+site);
    if(btn){var old=btn.textContent;btn.textContent='Copied!';setTimeout(function(){btn.textContent=old;},1200);}
  };
  window.toggleOccs=function(site,btn){
    var d=document.getElementById('occ-'+site); if(!d)return;
    d.hidden=!d.hidden;
    if(btn)btn.classList.toggle('active',!d.hidden);
  };

  function syncFixedUi(){
    var total=document.querySelectorAll('#spot-cards .spot-card').length,done=0;
    document.querySelectorAll('.site-chk').forEach(function(cb){
      var s=cb.getAttribute('data-site'),v=!!fixedMap[s]; cb.checked=v;
    });
    document.querySelectorAll('#spot-cards .spot-card,#spot-table tbody tr').forEach(function(el){
      var v=!!fixedMap[el.getAttribute('data-site')];
      el.classList.toggle('is-fixed',v);
    });
    document.querySelectorAll('#spot-cards .spot-card').forEach(function(el){if(fixedMap[el.getAttribute('data-site')])done++;});
    var fc=document.getElementById('fixedCounter');
    if(fc)fc.textContent=done+' / '+total+' fixed';
  }
  window.toggleFixed=function(site,checked){
    if(checked)fixedMap[String(site)]=1; else delete fixedMap[String(site)];
    try{localStorage.setItem(payload.key,JSON.stringify(fixedMap));}catch(e){}
    syncFixedUi(); applySpotFilter();
  };

  window.openTab=function(id){
    ['spots','gp','cov'].forEach(function(k){
      var p=document.getElementById('pane-'+k),b=document.getElementById('tab-'+k);
      if(p)p.classList.toggle('active',k===id);
      if(b)b.classList.toggle('active',k===id);
    });
  };
  window.filterByGarment=function(name){
    openTab('spots');
    var gf=document.getElementById('gf'); if(gf){gf.value=name;applySpotFilter();}
  };
  window.setViewMode=function(m){
    viewMode=m;
    var c=document.getElementById('spot-cards'),t=document.getElementById('spot-table-wrap');
    if(c)c.hidden=(m!=='cards'); if(t)t.hidden=(m!=='table');
    document.getElementById('vm-cards').classList.toggle('active',m==='cards');
    document.getElementById('vm-table').classList.toggle('active',m==='table');
  };

  window.setStatusFilter=function(s){
    statusFilter=s||'all';
    ['all','conf','open','unc'].forEach(function(k){
      var b=document.getElementById('sf-'+k);
      if(b)b.classList.toggle('active',k===statusFilter);
    });
    applySpotFilter();
  };
  window.setPairFilter=function(p){
    pairFilter=p||'all';
    ['all','body','c2c'].forEach(function(k){
      var b=document.getElementById('pf-'+k);
      if(b)b.classList.toggle('active',k===pairFilter);
    });
    applySpotFilter();
  };

  window.applySpotFilter=function(){
    var q=((document.getElementById('q')||{}).value||'').toLowerCase().trim(),
        g=(document.getElementById('gf')||{}).value||'',
        t=(document.getElementById('tf')||{}).value||'all',
        s=statusFilter||'all',
        pf=pairFilter||'all',
        hf=!!(document.getElementById('hideFixed')&&document.getElementById('hideFixed').checked);
    function match(el){
      var tok=(t==='all'||(t==='base'&&el.getAttribute('data-t')==='base')||el.getAttribute('data-pg')===t);
      var sok=(s==='all'||(s==='conf'&&el.getAttribute('data-conf')==='1')||el.getAttribute('data-s')===s);
      var pok=(pf==='all'||el.getAttribute('data-pair')===pf);
      var ok=(!q||(el.getAttribute('data-q')||'').indexOf(q)>=0)&&(!g||el.getAttribute('data-g')===g)&&tok&&sok&&pok&&(!hf||!fixedMap[el.getAttribute('data-site')]);
      return ok;
    }
    var cards=document.querySelectorAll('#spot-cards .spot-card'),shown=0;
    cards.forEach(function(el){var ok=match(el);el.style.display=ok?'':'none';if(ok)shown++;});
    document.querySelectorAll('#spot-table tbody tr').forEach(function(el){el.style.display=match(el)?'':'none';});
    var cnt=document.getElementById('cnt');
    if(cnt)cnt.textContent='Showing '+shown+' of '+cards.length+' spots';
  };

  window.applySpotSort=function(){
    var by=(document.getElementById('sortBy')||{}).value||'prio';
    function cmp(a,b){
      if(by==='depth')return parseFloat(b.getAttribute('data-depth'))-parseFloat(a.getAttribute('data-depth'));
      if(by==='seam')return parseFloat(b.getAttribute('data-seam'))-parseFloat(a.getAttribute('data-seam'));
      if(by==='garment')return (a.getAttribute('data-g')||'').localeCompare(b.getAttribute('data-g')||'');
      if(by==='site')return parseInt(a.getAttribute('data-site'),10)-parseInt(b.getAttribute('data-site'),10);
      return parseInt(a.getAttribute('data-prio'),10)-parseInt(b.getAttribute('data-prio'),10);
    }
    var cl=document.getElementById('spot-cards');
    if(cl){Array.prototype.slice.call(cl.children).sort(cmp).forEach(function(el){cl.appendChild(el);});}
    var tb=document.querySelector('#spot-table tbody');
    if(tb){Array.prototype.slice.call(tb.children).sort(cmp).forEach(function(el){tb.appendChild(el);});}
  };

  window.filterPoses=function(){
    var q=((document.getElementById('poseQ')||{}).value||'').toLowerCase().trim();
    document.querySelectorAll('#pose-list .pose-grp').forEach(function(grp){
      var vis=0;
      grp.querySelectorAll('.pose-item').forEach(function(el){
        var ok=!q||(el.getAttribute('data-pq')||'').indexOf(q)>=0;
        el.style.display=ok?'':'none'; if(ok)vis++;
      });
      grp.style.display=vis>0?'':'none';
    });
  };

  window.setCovMode=function(m){
    ['cross','skips','all','raw'].forEach(function(k){
      var p=document.getElementById('cov-'+k),b=document.getElementById('cov-btn-'+k);
      if(p)p.hidden=(k!==m); if(b)b.classList.toggle('active',k===m);
    });
    filterCov();
  };
  window.filterCov=function(){
    var q=((document.getElementById('covQ')||{}).value||'').toLowerCase().trim();
    document.querySelectorAll('.cov-pane:not([hidden]) .cov-row').forEach(function(el){
      el.style.display=(!q||(el.getAttribute('data-cq')||'').indexOf(q)>=0)?'':'none';
    });
  };
  window.setCtlMode=function(m){
    ['all','tested','skipped','deferred'].forEach(function(k){
      var b=document.getElementById('ctl-btn-'+k); if(b)b.classList.toggle('active',k===m);
    });
    document.querySelectorAll('#ctl-list .ctl-row').forEach(function(el){
      el.style.display=(m==='all'||el.getAttribute('data-cg')===m)?'':'none';
    });
  };

  document.querySelectorAll('.thumb-btn').forEach(function(b){
    var img=b.querySelector('img');
    if(img)lbItems.push({src:img.src,cap:b.getAttribute('data-cap')||''});
  });
  function renderLb(){
    if(!lbItems.length)return;
    var item=lbItems[lbCur];
    document.getElementById('lbi').src=item.src;
    document.getElementById('lbc').textContent=item.cap;
    document.getElementById('lb-cnt').textContent=(lbCur+1)+' / '+lbItems.length;
  }
  window.openLb=function(i){if(!lbItems.length)return;lbCur=Math.max(0,Math.min(i,lbItems.length-1));renderLb();document.getElementById('lb').classList.add('open');};
  window.closeLb=function(){document.getElementById('lb').classList.remove('open');};
  window.stepLb=function(d){if(!lbItems.length)return;lbCur=(lbCur+d+lbItems.length)%lbItems.length;renderLb();};
  document.addEventListener('keydown',function(e){
    var lb=document.getElementById('lb'); if(!lb||!lb.classList.contains('open'))return;
    if(e.key==='Escape')closeLb();
    else if(e.key==='ArrowLeft')stepLb(-1);
    else if(e.key==='ArrowRight')stepLb(1);
  });

  syncFixedUi();
})();");
        }
    }
}
