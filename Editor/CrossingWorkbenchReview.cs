using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;
using UI = VRChatTools.Crossings.CrossingUiKit;

namespace VRChatTools.Crossings
{
    public sealed partial class CrossingInspector
    {
        [SerializeField] int detailsSubTab = 0; // 0=Overview, 1=Sites, 2=Poses, 3=Layers, 4=Coverage, 5=Controls
        [SerializeField] int detailsPage = 0;
        [SerializeField] int detailsSelectedSite = 0;
        [SerializeField] int detailsFocusSite = 0;
        [SerializeField] int coverageFilterMode = 0; // 0=Crossings, 1=Skips & Gaps, 2=All Pairs, 3=Raw Log
        [SerializeField] int controlsFilterMode = 0; // 0=Tested, 1=Skipped, 2=Deferred/Gaps, 3=All
        [SerializeField] int detailsPairFilter = 0;  // 0=All, 1=Body to Clothes, 2=Clothes to Clothes
        [SerializeField] bool reviewFiltersExpanded = false;
        string detailsQuery = "";

        static readonly string[] DetailsTabLabels = { "Overview", "Sites", "Poses", "Layers", "Coverage", "Controls" };

        static string AmountText(int n, string singular, string plural) => n == 1 ? $"1 {singular}" : $"{n} {plural}";

        // ==================== TAB 2: REVIEW & FIX ====================

        void BuildReviewTab(VisualElement host)
        {
            var r = reviewHost;
            var data = r != null ? r.UiData : null;
            if (data == null)
            {
                var emptyWrap = UI.Col();
                UI.SetPadding(emptyWrap.style, 20f, 16f);
                var card = UI.Card(16f, 16f, 0f);
                card.Add(UI.StepHeader(3, "Review & Fix Clipping",
                    "Run a scan in Step 1 & 2 first. Your poses, severity rings, root-cause hints, and 1-click Blender scripts will appear here.",
                    complete: false, active: false));
                var goBtn = UI.Btn("Go to Setup & Scan", () => { activeWorkbenchTab = 0; RebuildUi(); }, UI.BtnVariant.Primary, "Switch to Step 1 & 2 to pick your avatar and run a scan.", 34f, 12.5f);
                goBtn.style.marginTop = 8f;
                card.Add(goBtn);
                emptyWrap.Add(card);
                host.Add(emptyWrap);
                return;
            }

            // Sticky, hard-to-miss Visibility Category bar pinned at the top of 2. Review (both Overview & Spot Walkthrough)
            var counts = r.UiCounts;
            int cat = r.UiCategory;
            if (counts != null && counts.Length >= 4)
            {
                var visBar = new VisualElement();
                visBar.style.backgroundColor = UI.HeaderBg;
                visBar.style.borderBottomWidth = 1f;
                visBar.style.borderBottomColor = UI.Border;
                UI.SetPadding(visBar.style, 7f, 12f);
                visBar.style.flexShrink = 0;

                var visSeg = UI.Segmented(
                    new[]
                    {
                        $"External ({counts[0]})",
                        $"Unsure ({counts[1]})",
                        $"Internal ({counts[2]})",
                        $"Contacts ({counts[3]})"
                    },
                    new[]
                    {
                        "Confirmed or likely external clipping visible from outside (fix these first).",
                        "Partial, grazing, or translucent clips — unsure whether visible from outside.",
                        "Likely internal intersections covered behind another solid outfit layer.",
                        "Incidental body-to-body or adjacent limb contacts."
                    },
                    Mathf.Clamp(cat, 0, 3),
                    idx => { if (idx != cat) r.UiSetCategory(idx); },
                    34f,
                    accentActive: true);
                visBar.Add(visSeg);

                var ptCounts = r.UiPairTypeCounts;
                var pairSeg = UI.Segmented(
                    new[]
                    {
                        $"All ({ptCounts[0]})",
                        $"Body to Clothes ({ptCounts[1]})",
                        $"Clothes to Clothes ({ptCounts[2]})"
                    },
                    new[]
                    {
                        "Show both Body-to-Clothes and Clothes-to-Clothes spots.",
                        "Show only Body-to-Clothes clipping spots (skin poking through garments).",
                        "Show only Clothes-to-Clothes clipping spots (one garment poking through another)."
                    },
                    Mathf.Clamp(r.UiPairTypeFilter, 0, 2),
                    idx => { if (idx != r.UiPairTypeFilter) r.UiSetPairTypeFilter(idx); },
                    26f);
                pairSeg.style.marginTop = 6f;
                visBar.Add(pairSeg);

                host.Add(visBar);
            }

            if (r.UiSelectedItem >= 0 && r.UiSelectedItem < r.UiItems.Length && r.UiVariants.Length > 0)
                BuildSpotWalkthrough(host, r, data);
            else
                BuildReviewOverview(host, r, data);
        }

        void BuildReviewOverview(VisualElement host, CrossingReport r, CrossingReport.Data data)
        {
            var scroll = UI.Scroller();
            UI.SetPadding(scroll.contentContainer.style, 12f, 12f);
            host.Add(scroll);

            var items = r.UiItems;
            var counts = r.UiCounts;
            int cat = r.UiCategory;

            // --- Summary Header ---
            bool allClean = !r.UiShowMuted && items.Length == 0 && cat == 0 && data.gaps == 0 && counts[1] == 0 && data.pairs > 0;
            string headingText = r.UiShowMuted
                ? (items.Length == 0 ? "No muted spots in this filter" : $"Muted spots — {AmountText(items.Length, "garment", "garments")}")
                : (items.Length == 0
                    ? (allClean ? "No visible clipping spots found" : (cat == 0 ? "No external spots in this filter" : "No spots in this group"))
                    : $"{AmountText(counts[cat], "spot", "spots")} across {AmountText(items.Length, "garment", "garments")}");

            var headRow = UI.Row(8f, true, Align.Center);
            headRow.style.marginBottom = 2f;
            headRow.Add(UI.Heading(headingText, 17f, allClean ? UI.SuccessCol : UI.TextPrimary));
            var hFlex = new VisualElement(); hFlex.style.flexGrow = 1;
            headRow.Add(hFlex);
            headRow.Add(UI.Pill($"{data.avatar} · {AmountText(data.poses.Length, "pose", "poses")}", UI.Tone.Neutral));
            scroll.Add(headRow);

            var subLine = UI.Subtle($"{data.source} · {data.suite} · {data.milliseconds:N0} ms · {data.pairs} surface pairs");
            subLine.style.marginBottom = 8f;
            scroll.Add(subLine);

            // Session progress delta
            if (r.UiSessionStartVisible >= 0 && counts.Length > 0)
            {
                int remaining = r.UiShowMuted
                    ? r.UiSites.Count(x => !x.contact && x.visibility >= (int)CrossingIndex.Exposure.Open && !r.UiIsMuted(x) && r.UiPassesDepth(x))
                    : counts[0];
                int mutedVis = r.UiSites.Count(x => !x.contact && x.visibility >= (int)CrossingIndex.Exposure.Open && r.UiIsMuted(x));
                int fixedCount = Math.Max(0, r.UiSessionStartVisible - remaining - mutedVis);
                if (fixedCount > 0 || mutedVis > 0 || !string.IsNullOrEmpty(r.UiRescanDelta))
                {
                    string sessTxt = $"Session: {fixedCount} fewer shown · {mutedVis} muted · {remaining} remaining";
                    if (!string.IsNullOrEmpty(r.UiRescanDelta)) sessTxt += $"  ({r.UiRescanDelta})";
                    scroll.Add(UI.Banner(sessTxt, UI.Tone.Accent));
                }
            }

            // Contextual banners
            if (EditorApplication.isPlaying)
                scroll.Add(UI.Banner("Play Mode preview — exit Play Mode before editing meshes or blendshapes.", UI.Tone.Warning));
            else if (string.Equals(data.source, "Edit Mode", StringComparison.Ordinal))
                scroll.Add(UI.Banner("Edit Mode scans pre-build meshes with active clothes stacked. Run Play Mode for post-build outfits & live toggles.", UI.Tone.Neutral));

            if (data.pairs == 0 || data.gaps > 0)
            {
                string gapTxt = data.pairs == 0 ? "No surface pairs were tested." : $"{data.gaps} test(s) hit a budget cap or warmup gap.";
                scroll.Add(UI.Banner(gapTxt, UI.Tone.Warning, "View Coverage", () => { r.UiLeaveReviewMode(); activeWorkbenchTab = 2; detailsSubTab = 4; RebuildUi(); }));
            }
            if (data.embeddedHits > 0)
                scroll.Add(UI.Banner($"{data.embeddedHits} fully embedded protrusion hit(s) detected without a crossing seam.", UI.Tone.Warning, "See Coverage", () => { r.UiLeaveReviewMode(); activeWorkbenchTab = 2; detailsSubTab = 4; RebuildUi(); }));

            if (!string.IsNullOrEmpty(r.UiLocationMessage) || !string.IsNullOrEmpty(r.UiLastMutedRule))
            {
                scroll.Add(UI.Banner(
                    string.IsNullOrEmpty(r.UiLocationMessage) ? "Muted spot saved." : r.UiLocationMessage,
                    UI.Tone.Accent,
                    !string.IsNullOrEmpty(r.UiLastMutedRule) ? "Undo Mute" : null,
                    !string.IsNullOrEmpty(r.UiLastMutedRule) ? (Action)(() => r.UiUndoMute()) : null));
            }

            // --- Scene Preview & Pose Gallery Card ---
            var galCard = UI.Card(10f, 12f, 10f);
            if (r.UiPoseGalleryCount == 0)
            {
                var ctaRow = UI.Row(6f, true, Align.Center);
                var spawnBtn = UI.Btn("1. Spawn Poses in Scene", () => { r.UiSetGalleryPage(0); r.UiSpawnGallery(true); }, UI.BtnVariant.Primary,
                    "Spawns static-baked posed copies side-by-side in Scene View with clickable severity rings (live avatar untouched).", 34f, 12.5f);
                spawnBtn.style.flexGrow = 1;
                ctaRow.Add(spawnBtn);

                if (items.Length > 0)
                {
                    var startBtn = UI.Btn("2. Start Spot Review ›", () => r.UiPick(0, 0), UI.BtnVariant.Secondary,
                        "Step through each spot one by one with exterior camera framing (shortcut: Enter).", 34f, 12f);
                    startBtn.style.marginLeft = 6f;
                    ctaRow.Add(startBtn);
                }
                galCard.Add(ctaRow);
            }
            else
            {
                if (items.Length > 0)
                {
                    var startBtn = UI.Btn("2. Start Spot Review ›", () => r.UiPick(0, 0), UI.BtnVariant.Primary,
                        "Step through each spot one by one with exterior camera framing (shortcut: Enter).", 34f, 12.5f);
                    startBtn.style.marginBottom = 6f;
                    galCard.Add(startBtn);
                }
                var galBar = UI.Row(6f, true, Align.Center);
                if (r.UiGalleryTotalPages > 1)
                {
                    var prev = UI.Btn("‹ Prev", () => r.UiSetGalleryPage(r.UiGalleryPage - 1), UI.BtnVariant.Secondary, "Previous Pose Gallery page (←).", 26f, 11f);
                    var next = UI.Btn($"Page {r.UiGalleryPage + 1}/{r.UiGalleryTotalPages} · Next ›", () => r.UiSetGalleryPage(r.UiGalleryPage + 1), UI.BtnVariant.Secondary, "Next Pose Gallery page (→).", 26f, 11f);
                    next.style.marginLeft = 4f; next.style.flexGrow = 1;
                    galBar.Add(prev);
                    galBar.Add(next);
                }
                else
                {
                    var focus = UI.Btn($"Focus Gallery ({r.UiPoseGalleryCount} poses)", () => r.UiFocusGallery(), UI.BtnVariant.Secondary, "Frame all spawned gallery poses in Scene View (G).", 26f, 11f);
                    focus.style.flexGrow = 1;
                    galBar.Add(focus);
                }
                var refBtn = UI.Btn("Refresh", () => r.UiSpawnGallery(false), UI.BtnVariant.Secondary, "Rebuild Pose Gallery with current filters.", 26f, 11f);
                refBtn.style.marginLeft = 4f;
                var clrBtn = UI.Btn("Clear", () => r.UiClearGallery(), UI.BtnVariant.Secondary, "Remove temporary Pose Gallery clones.", 26f, 11f);
                clrBtn.style.marginLeft = 4f;
                galBar.Add(refBtn);
                galBar.Add(clrBtn);
                galCard.Add(galBar);
            }

            // Material preview switcher + Scene toggles
            int curMatMode = r.UiXRayPreview ? 2 : (r.UiHighContrastPreview ? 1 : 0);
            var matSeg = UI.Segmented(
                new[] { "Real Mats", "High-Contrast (H)", "X-Ray" },
                new[] {
                    "Show your avatar's real materials and shaders on preview clones.",
                    "Shades body Magenta and garments Cyan so tiny pinprick clips stand out immediately (shortcut: H).",
                    "Makes garments translucent over real body textures to inspect tight clearance."
                },
                curMatMode,
                idx => r.UiSetShaderMode(idx), 26f);
            matSeg.style.marginTop = 8f;
            galCard.Add(matSeg);

            var togRow = UI.Row(10f, true, Align.Center);
            togRow.style.marginTop = 6f;
            var tOnly = UI.Check("Only poses w/ clips", r.UiGalleryOnlyWithClips, v => r.UiSetGalleryOnlyWithClips(v));
            tOnly.style.marginRight = 8f;
            var tLbls = UI.Check("Scene labels", r.UiGalleryShowLabels, v => r.UiSetGalleryShowLabels(v));
            tLbls.style.marginRight = 8f;
            var tRings = UI.Check("Rings & seams", r.UiSceneHighlight, v => r.UiSetSceneHighlight(v));
            togRow.Add(tOnly);
            togRow.Add(tLbls);
            togRow.Add(tRings);
            galCard.Add(togRow);

            if (r.UiGalleryDedupedPoses.Count > 0)
            {
                var dedup = UI.Subtle($"Deduped {r.UiGalleryDedupedPoses.Count} redundant toggle clone(s) with no new clips.", 10.5f);
                dedup.style.marginTop = 4f;
                galCard.Add(dedup);
            }
            scroll.Add(galCard);

            // --- Compact Filter Strip + Collapsible Depth / Mute / Baseline ---
            var filterCard = UI.Card(8f, 12f, 10f);
            var filterRow = UI.Row(6f, false, Align.Center);

            var garmentPaths = items.Select(it => it.spots[0].path).Distinct(StringComparer.Ordinal).ToList();
            var garmentLabels = new List<string> { "All garments" };
            garmentLabels.AddRange(garmentPaths.Select(p => CrossingReport.Friendly((p ?? "").Split('/').Last())));
            int curGIdx = string.IsNullOrEmpty(r.UiGalleryGarmentFilter) ? 0 : garmentPaths.IndexOf(r.UiGalleryGarmentFilter) + 1;
            if (curGIdx < 0) curGIdx = 0;
            var garPop = new PopupField<string>(garmentLabels, curGIdx);
            UI.StyleField(garPop);
            garPop.style.flexGrow = 1;
            garPop.style.flexShrink = 1;
            garPop.style.flexBasis = 0;
            garPop.style.minWidth = 0f;
            garPop.style.marginLeft = 0f;
            garPop.style.marginRight = (data.poses != null && data.poses.Length > 1) ? 6f : 0f;
            garPop.RegisterValueChangedCallback(ev => r.UiSetGalleryGarment(garPop.index <= 0 ? null : garmentPaths[garPop.index - 1]));
            filterRow.Add(garPop);

            if (data.poses != null && data.poses.Length > 1)
            {
                var groupIds = new List<int> { -2 };
                var groupLabels = new List<string> { $"All pose groups ({data.poses.Length})" };
                int baseCount = data.poses.Count(p => CrossingReport.UiClassifyPoseGroup(p.label) != 5);
                if (baseCount < data.poses.Length) { groupIds.Add(-1); groupLabels.Add($"All base poses ({baseCount})"); }
                var gNames = CrossingReport.UiPoseGroupNames;
                for (int gi = 0; gi < gNames.Length; gi++)
                {
                    int cnt = data.poses.Count(p => CrossingReport.UiClassifyPoseGroup(p.label) == gi);
                    if (cnt > 0) { groupIds.Add(gi); groupLabels.Add($"{gNames[gi]} ({cnt})"); }
                }
                int curGrp = groupIds.IndexOf(r.UiGalleryGroupFilter);
                if (curGrp < 0) curGrp = 0;
                var grpPop = new PopupField<string>(groupLabels, curGrp);
                UI.StyleField(grpPop);
                grpPop.style.flexGrow = 1;
                grpPop.style.flexShrink = 1;
                grpPop.style.flexBasis = 0;
                grpPop.style.minWidth = 0f;
                grpPop.style.marginLeft = 0f;
                grpPop.style.marginRight = 0f;
                grpPop.RegisterValueChangedCallback(ev => { if (grpPop.index >= 0 && grpPop.index < groupIds.Count) r.UiSetGalleryGroup(groupIds[grpPop.index]); });
                filterRow.Add(grpPop);
            }
            filterCard.Add(filterRow);

            // Expandable tuning: Min depth, Poses/page, Muted rules, Baseline diff
            string tuneBadge = r.UiMutedRules.Count > 0 ? $"{r.UiMutedRules.Count} muted" : FormattableString.Invariant($"Min {r.UiMinDepthMm:F2} mm");
            var tuneRow = UI.Row(6f, true, Align.Center);
            tuneRow.style.marginTop = 6f;
            var tuneToggle = UI.Btn(reviewFiltersExpanded ? "▾ Hide Depth, Mute & Baseline" : $"▸ Depth, Mute & Baseline ({tuneBadge})",
                () => { reviewFiltersExpanded = !reviewFiltersExpanded; RebuildUi(); }, UI.BtnVariant.Secondary, "Adjust min depth filter, poses per page, and saved ignore rules.", 22f, 10.5f);
            tuneRow.Add(tuneToggle);
            var bFlex = new VisualElement(); bFlex.style.flexGrow = 1;
            tuneRow.Add(bFlex);
            var saveBaseBtn = UI.Btn("Save Baseline", () =>
            {
                var snap = CrossingReport.SaveBaseline(data);
                ShowNotification(new GUIContent(snap != null ? $"Saved baseline ({snap.sites.Length} sites)" : "Nothing to save"));
                RebuildUi();
            }, UI.BtnVariant.Secondary, "Save current spots as a before-edit baseline to track fixes after rescans.", 22f, 10.5f);
            tuneRow.Add(saveBaseBtn);
            filterCard.Add(tuneRow);

            var diff = CrossingReport.GetCachedBaselineDiff(data);
            if (diff.hasBaseline)
            {
                string dSum = $"vs {diff.baselineTime}:  -{diff.fixedCount} fixed  ·  +{diff.newCount} new  ·  {diff.improvedCount} better  ·  {diff.worsenedCount} worse";
                var diffLbl = UI.Body(dSum, 11f, (diff.newCount > 0 || diff.worsenedCount > 0) ? UI.VisibleCol : UI.AccentText, true);
                diffLbl.style.marginTop = 4f;
                filterCard.Add(diffLbl);
            }

            if (reviewFiltersExpanded)
            {
                filterCard.Add(UI.Divider(6f));
                var depthSlider = new Slider("Min depth (mm)", 0f, 3f) { value = r.UiMinDepthMm, showInputField = true, tooltip = "Hide tiny grazes shallower than this threshold without rescanning." };
                UI.StyleField(depthSlider);
                depthSlider.RegisterValueChangedCallback(ev => r.UiSetMinDepth(ev.newValue));
                filterCard.Add(depthSlider);

                var maxSlider = new SliderInt("Poses per page", 4, 24) { value = r.UiGalleryMaxPoses, showInputField = true };
                UI.StyleField(maxSlider);
                maxSlider.RegisterValueChangedCallback(ev => r.UiSetGalleryMaxPoses(ev.newValue));
                filterCard.Add(maxSlider);

                if (r.UiMutedRules.Count > 0 || r.UiShowMuted)
                {
                    var muteRow = UI.Row(6f, true, Align.Center);
                    muteRow.style.marginTop = 4f;
                    muteRow.Add(UI.Check($"Show muted only ({r.UiMutedRules.Count})", r.UiShowMuted, v => r.UiSetShowMuted(v)));
                    var mFlex = new VisualElement(); mFlex.style.flexGrow = 1;
                    muteRow.Add(mFlex);
                    if (r.UiMutedRules.Count > 0)
                        muteRow.Add(UI.Btn("Clear All Muted", () => r.UiClearMuted(), UI.BtnVariant.Danger, "Remove every saved ignore rule for this avatar.", 22f, 10.5f));
                    filterCard.Add(muteRow);

                    if (r.UiShowMuted)
                    {
                        foreach (var rule in r.UiMutedRules.OrderBy(x => x, StringComparer.Ordinal).ToArray())
                        {
                            string curRule = rule;
                            var rr = UI.Row(4f, false, Align.Center);
                            rr.style.marginTop = 2f;
                            var rl = UI.Subtle(r.UiFormatRule(curRule), 11f);
                            rl.style.flexGrow = 1;
                            rr.Add(rl);
                            rr.Add(UI.Btn("Remove", () => r.UiRemoveMutedRule(curRule), UI.BtnVariant.Secondary, "Remove this ignore rule.", 20f, 10.5f));
                            filterCard.Add(rr);
                        }
                    }
                }
            }
            scroll.Add(filterCard);

            // --- Garment List ---
            if (items.Length == 0)
            {
                var emptyCard = UI.Card(14f, 14f, 0f);
                emptyCard.Add(UI.Body(allClean
                    ? "Great news — no external clipping spots were detected in the tested poses and outfits."
                    : "No spots match the current visibility/depth filter.", 12f, allClean ? UI.SuccessCol : UI.TextSecondary));
                if (counts[1] > 0 && cat != 1)
                {
                    var uncBtn = UI.Btn($"Inspect {counts[1]} Unsure Spot{(counts[1] == 1 ? "" : "s")}", () => r.UiSetCategory(1), UI.BtnVariant.Secondary, "Switch to the Unsure category to review partial or translucent clips.", 28f, 11.5f);
                    uncBtn.style.marginTop = 8f;
                    emptyCard.Add(uncBtn);
                }
                scroll.Add(emptyCard);
                return;
            }

            for (int i = 0; i < items.Length; i++)
            {
                int itemIdx = i;
                var item = items[i];
                float peak = item.spots.Length > 0 ? item.spots.Max(s => s.depth) : 0f;

                var card = UI.Row(8f, false, Align.Center);
                card.style.backgroundColor = UI.SurfaceBg;
                UI.SetBorder(card.style, 1f, UI.Border);
                UI.SetRadius(card.style, 6f);
                UI.SetPadding(card.style, 10f, 12f);
                card.style.marginBottom = 6f;
                card.style.flexShrink = 0;

                var left = UI.Col(2f);
                left.style.flexGrow = 1;
                left.style.flexShrink = 1;
                left.Add(UI.Heading(item.name, 13.5f));
                var hint = UI.Subtle(item.hint, 11f);
                hint.style.marginTop = 2f;
                left.Add(hint);
                card.Add(left);

                var right = UI.Col(4f);
                right.style.alignItems = Align.FlexEnd;
                right.style.flexShrink = 0;
                right.Add(UI.Body(AmountText(item.spots.Length, "spot", "spots"), 12f, UI.AccentText, true));
                if (peak > 0f)
                {
                    var pill = UI.Pill(UI.SeverityLabel(peak), UI.SeverityTone(peak));
                    pill.style.marginTop = 3f;
                    right.Add(pill);
                }
                card.Add(right);

                var chev = UI.Body("›", 16f, UI.TextDim, true);
                chev.style.marginLeft = 8f;
                card.Add(chev);

                card.RegisterCallback<PointerEnterEvent>(_ =>
                {
                    card.style.backgroundColor = UI.SurfaceHover;
                    UI.SetBorder(card.style, 1f, UI.BorderHover);
                });
                card.RegisterCallback<PointerLeaveEvent>(_ =>
                {
                    card.style.backgroundColor = UI.SurfaceBg;
                    UI.SetBorder(card.style, 1f, UI.Border);
                });
                card.RegisterCallback<ClickEvent>(_ => r.UiPick(itemIdx, 0));
                scroll.Add(card);
            }
        }

        void BuildSpotWalkthrough(VisualElement host, CrossingReport r, CrossingReport.Data data)
        {
            var item = r.UiItems[r.UiSelectedItem];
            int spotIdx = Mathf.Clamp(r.UiSpotIndex, 0, item.spots.Length - 1);
            int varIdx = Mathf.Clamp(r.UiVariantIndex, 0, r.UiVariants.Length - 1);
            var row = r.UiVariants[varIdx];

            // Sticky top breadcrumb + progress bar
            var topBar = UI.Col();
            topBar.style.backgroundColor = UI.HeaderBg;
            topBar.style.borderBottomWidth = 1f;
            topBar.style.borderBottomColor = UI.Border;
            UI.SetPadding(topBar.style, 8f, 12f);
            topBar.style.flexShrink = 0;

            var bRow = UI.Row(8f, true, Align.Center);
            bRow.Add(UI.Btn("‹ All Garments", () => r.UiPick(-1, 0), UI.BtnVariant.Secondary, "Return to garment list (Esc).", 24f, 11f));

            string curPoseKey = row.pose ?? "";
            int poseSpotIdx = 0, poseSpotTotal = 0;
            for (int si = 0; si < item.spots.Length; si++)
            {
                var mp = r.UiMatchingPoses(item.spots[si].site);
                string sp = mp.Length > 0 ? (mp[0].pose ?? "") : (item.spots[si].pose ?? "");
                if (string.Equals(sp, curPoseKey, StringComparison.Ordinal))
                {
                    poseSpotTotal++;
                    if (si <= spotIdx) poseSpotIdx++;
                }
            }
            string poseTag = poseSpotTotal > 1 ? $"{CrossingReport.PoseName(curPoseKey)} ({poseSpotIdx}/{poseSpotTotal})" : CrossingReport.PoseName(curPoseKey);
            var crumb = UI.Body($"{item.name}  ·  Spot {spotIdx + 1} of {item.spots.Length}  ·  {poseTag}", 11.5f, UI.AccentText, true);
            crumb.style.marginLeft = 8f;
            crumb.style.flexGrow = 1;
            bRow.Add(crumb);
            topBar.Add(bRow);

            var prog = UI.ProgressBar((float)(spotIdx + 1) / Math.Max(1, item.spots.Length), 4f);
            prog.style.marginTop = 6f;
            topBar.Add(prog);
            host.Add(topBar);

            // Scrollable spot details
            var scroll = UI.Scroller();
            UI.SetPadding(scroll.contentContainer.style, 12f, 12f);
            host.Add(scroll);

            // --- Spot Identity & Diagnosis Card ---
            var spotCard = UI.Card(12f, 14f, 10f);
            spotCard.Add(UI.Heading(CrossingReport.Friendly(row.bone, true), 19f));

            var pills = UI.Row(5f, true, Align.Center);
            pills.style.marginTop = 6f;
            pills.style.marginBottom = 8f;

            string visText = row.contact ? "Contact"
                : row.visibility == (int)CrossingIndex.Exposure.ConfirmedVisible ? "Confirmed External"
                : row.visibility == (int)CrossingIndex.Exposure.Open ? "Likely External"
                : row.visibility == (int)CrossingIndex.Exposure.Uncertain ? "Unsure" : "Likely Internal";
            var pVis = UI.Pill(visText,
                row.contact ? UI.Tone.Neutral
                : row.visibility >= (int)CrossingIndex.Exposure.Open ? UI.Tone.Accent
                : row.visibility == (int)CrossingIndex.Exposure.Uncertain ? UI.Tone.Warning : UI.Tone.Neutral);
            pVis.style.marginRight = 4f; pVis.style.marginBottom = 4f;
            pills.Add(pVis);

            var pSev = UI.Pill(UI.SeverityLabel(row.depth), UI.SeverityTone(row.depth));
            pSev.style.marginRight = 4f; pSev.style.marginBottom = 4f;
            pills.Add(pSev);

            var pSeam = UI.Pill(FormattableString.Invariant($"{row.seam:F1} mm seam ({row.segments} segs)"), UI.Tone.Neutral);
            pSeam.style.marginRight = 4f; pSeam.style.marginBottom = 4f;
            pills.Add(pSeam);

            bool isClothToCloth = !string.IsNullOrEmpty(row.sourcePath);
            string innerName = isClothToCloth ? CrossingReport.Friendly(row.sourcePath.Split('/').Last()) : CrossingReport.Friendly(data.reference);
            if (isClothToCloth)
            {
                var pC2C = UI.Pill($"Cloth ↔ Cloth · {innerName}", UI.Tone.Accent, $"Clothing-to-clothing clip: {innerName} poking through {item.name}.");
                pC2C.style.marginRight = 4f; pC2C.style.marginBottom = 4f;
                pills.Add(pC2C);
            }

            if (row.closedLoop) { var p = UI.Pill("Closed Loop", UI.Tone.Neutral); p.style.marginRight = 4f; p.style.marginBottom = 4f; pills.Add(p); }
            if (row.edgeStrain >= 0.12f) { var p = UI.Pill(FormattableString.Invariant($"Stretch +{row.edgeStrain * 100f:F0}%"), UI.Tone.Warning); p.style.marginRight = 4f; p.style.marginBottom = 4f; pills.Add(p); }
            if (row.aoScore > 0f && row.aoScore < 0.999f) { var p = UI.Pill($"AO {Mathf.RoundToInt(row.aoScore * 100f)}%", UI.Tone.Neutral); p.style.marginRight = 4f; p.style.marginBottom = 4f; pills.Add(p); }
            if (!string.IsNullOrEmpty(row.submeshAttr)) { var p = UI.Pill(row.submeshAttr, UI.Tone.Accent); p.style.marginRight = 4f; p.style.marginBottom = 4f; pills.Add(p); }
            spotCard.Add(pills);

            var toggleAttr = CrossingReport.AttributeToggleCause(data, row);
            if (toggleAttr.HasToggle)
            {
                var tBanner = UI.Banner(toggleAttr.Headline, toggleAttr.IsDefaultAlso ? UI.Tone.Neutral : UI.Tone.Warning);
                if (!string.IsNullOrEmpty(toggleAttr.Tooltip)) tBanner.tooltip = toggleAttr.Tooltip;
                spotCard.Add(tBanner);
            }

            if (row.bodyFoldSelfContact)
                spotCard.Add(UI.Banner("Body fold self-contact — body self-intersects in this deep bend. Prefer an alpha mask over pushing the garment out.", UI.Tone.Warning));
            else if (!string.IsNullOrEmpty(row.rootCauseHint))
                spotCard.Add(UI.Banner($"Diagnosis: {row.rootCauseHint}", UI.Tone.Accent));

            int rowCat = r.UiCategoryOf(row);
            string subjectText = isClothToCloth ? $"{innerName} may poke through {item.name}" : $"Skin ({innerName}) may show through {item.name}";
            string plainDesc = rowCat == 0
                ? $"{subjectText} around the {CrossingReport.Friendly(row.bone, true)} during '{CrossingReport.PoseName(row.pose)}'."
                : rowCat == 1
                    ? $"Possible poke-through on {item.name}{(isClothToCloth ? $" from {innerName}" : "")} — check whether transparency or shading shows this spot."
                    : rowCat == 2
                        ? "Hidden behind another outfit layer. Orbit the camera if you want to inspect it."
                        : "Two surfaces touching in this pose (usually normal incidental contact).";
            spotCard.Add(UI.Body(plainDesc, 12f, UI.TextPrimary));

            // Pose switcher when multiple poses match this site
            if (r.UiVariants.Length > 1)
            {
                var poseOptions = r.UiVariants.Select(x => $"{CrossingReport.PoseName(x.pose)}  ·  {CrossingReport.Filters[r.UiCategoryOf(x)]}").ToList();
                var posePop = new PopupField<string>(poseOptions, varIdx);
                UI.StyleField(posePop);
                posePop.RegisterValueChangedCallback(ev => { if (posePop.index != varIdx) r.UiSelectVariant(posePop.index); });
                var pr = UI.LabeledRow($"Pose ({r.UiVariants.Length})", posePop, 76f, "Switch between poses where this spot clips (shortcuts: ↑ / ↓).");
                pr.style.marginTop = 8f;
                pr.style.marginBottom = 0f;
                spotCard.Add(pr);
            }
            scroll.Add(spotCard);

            // --- Scene Focus & Fix Actions Card ---
            var actCard = UI.Card(10f, 12f, 10f);

            var focusRow = UI.Row(6f, true, Align.Center);
            string focusLabel = r.UiHasSinglePosePreview ? "Focus Pose Preview (F)"
                : (r.UiPoseGalleryCount > 0 ? "Focus Spot in Gallery (F)" : "Preview Pose in Scene (F)");
            var focusBtn = UI.Btn(focusLabel, () => r.UiFocusSpotInPose(row), UI.BtnVariant.Primary,
                "Frame this spot from an unobstructed outside camera angle in Scene View (shortcut: F).", 34f, 12.5f);
            focusBtn.style.flexGrow = 1;
            focusRow.Add(focusBtn);
            if (r.UiHasSinglePosePreview)
            {
                var clr = UI.Btn("Clear Preview", () => r.UiClearSinglePreview(), UI.BtnVariant.Secondary, "Remove the temporary side-by-side pose preview clone.", 34f, 11f);
                clr.style.marginLeft = 6f;
                focusRow.Add(clr);
            }
            actCard.Add(focusRow);

            // Quick creator tools row (4 equally sized outlined buttons)
            var toolsRow = UI.Row(6f, false, Align.Center);
            toolsRow.style.marginTop = 8f;
            var bGar = UI.Btn(isClothToCloth ? "Select Both" : "Select Garment", () => r.UiSelectGarmentOrBone(row, false), UI.BtnVariant.Secondary,
                isClothToCloth ? $"Select both {item.name} and {innerName} in the Hierarchy." : "Select and ping this garment in the Hierarchy.", 26f, 11f);
            var bBone = UI.Btn("Select Bone", () => r.UiSelectGarmentOrBone(row, true), UI.BtnVariant.Secondary, "Select and ping the closest body bone.", 26f, 11f);
            var bBlend = UI.Btn("Copy Blender Script", () =>
            {
                if (string.IsNullOrEmpty(row.layerUv) && string.IsNullOrEmpty(row.layerRestPos))
                    ShowNotification(new GUIContent("No UV/3D data — rescan first."));
                else
                {
                    EditorGUIUtility.systemCopyBuffer = CrossingReport.BuildBlenderSelectScript(row);
                    ShowNotification(new GUIContent("Copied Blender selection script"));
                }
            }, UI.BtnVariant.Secondary, "Copy a Blender Python snippet that selects these exact garment vertices.", 26f, 11f);
            var bCopy = UI.Btn("Copy Text", () =>
            {
                EditorGUIUtility.systemCopyBuffer = FormattableString.Invariant($"{row.path} | {row.bone} | {row.pose} | {row.evidence} | {CrossingReport.UiDepth(row.depth)} depth | {row.seam:F2} mm seam");
                ShowNotification(new GUIContent("Copied spot to clipboard"));
            }, UI.BtnVariant.Secondary, "Copy a one-line text summary of this spot to the clipboard.", 26f, 11f);
            bGar.style.flexGrow = 1; bGar.style.flexBasis = 0; bGar.style.minWidth = 0f; bGar.style.marginRight = 6f;
            bBone.style.flexGrow = 1; bBone.style.flexBasis = 0; bBone.style.minWidth = 0f; bBone.style.marginRight = 6f;
            bBlend.style.flexGrow = 1.25f; bBlend.style.flexBasis = 0; bBlend.style.minWidth = 0f; bBlend.style.marginRight = 6f;
            bCopy.style.flexGrow = 0.85f; bCopy.style.flexBasis = 0; bCopy.style.minWidth = 0f;
            toolsRow.Add(bGar); toolsRow.Add(bBone); toolsRow.Add(bBlend); toolsRow.Add(bCopy);
            actCard.Add(toolsRow);

            // Mute / Ignore row
            var muteRow = UI.Row(6f, false, Align.Center);
            muteRow.style.marginTop = 6f;
            if (r.UiIsMuted(row))
            {
                var unm = UI.Btn("Unmute This Spot", () => r.UiUnmuteRow(row), UI.BtnVariant.Primary, "Remove matching ignore rules so this spot shows up again.", 26f, 11.5f);
                unm.style.flexGrow = 1;
                muteRow.Add(unm);
            }
            else
            {
                var mSpot = UI.Btn("Ignore Spot (I)", () => r.UiMuteAndAdvance(CrossingReport.SpotRule(row), $"this spot on {r.UiItemName(row)} ({CrossingReport.Friendly(row.bone, true)})"), UI.BtnVariant.Secondary, "Mute only this specific spot (within 4.5 cm) across future scans (shortcut: I).", 26f, 11f);
                var mBone = UI.Btn("Ignore Bone", () => r.UiMuteAndAdvance($"B:{row.bone}", $"{CrossingReport.Friendly(row.bone, true)} on all garments"), UI.BtnVariant.Secondary, "Mute this bone across all garments.", 26f, 11f);
                var mGar = isClothToCloth
                    ? UI.Btn("Ignore Pair", () => r.UiMuteAndAdvance(CrossingReport.PairRule(row), $"{r.UiItemName(row)} ↔ {innerName} pair"), UI.BtnVariant.Secondary, $"Mute all cloth-to-cloth spots between {r.UiItemName(row)} and {innerName} (keeps Body checks active).", 26f, 11f)
                    : UI.Btn("Ignore Garment", () => r.UiMuteAndAdvance($"G:{row.path}", $"{r.UiItemName(row)} (entire garment)"), UI.BtnVariant.Secondary, "Mute all spots on this garment.", 26f, 11f);
                mSpot.style.flexGrow = 1; mSpot.style.flexBasis = 0; mSpot.style.minWidth = 0f; mSpot.style.marginRight = 6f;
                mBone.style.flexGrow = 1; mBone.style.flexBasis = 0; mBone.style.minWidth = 0f; mBone.style.marginRight = 6f;
                mGar.style.flexGrow = 1; mGar.style.flexBasis = 0; mGar.style.minWidth = 0f;
                muteRow.Add(mSpot); muteRow.Add(mBone); muteRow.Add(mGar);
            }
            actCard.Add(muteRow);

            if (!string.IsNullOrEmpty(r.UiLocationMessage) || !string.IsNullOrEmpty(r.UiLastMutedRule))
            {
                var mb = UI.Banner(string.IsNullOrEmpty(r.UiLocationMessage) ? "Spot muted." : r.UiLocationMessage, UI.Tone.Neutral,
                    !string.IsNullOrEmpty(r.UiLastMutedRule) ? "Undo Mute" : null,
                    !string.IsNullOrEmpty(r.UiLastMutedRule) ? (Action)(() => r.UiUndoMute()) : null);
                mb.style.marginTop = 8f; mb.style.marginBottom = 0f;
                actCard.Add(mb);
            }

            // Preview shading + Jump to Details measurements
            actCard.Add(UI.Divider(8f));
            int curMode = r.UiXRayPreview ? 2 : (r.UiHighContrastPreview ? 1 : 0);
            actCard.Add(UI.Segmented(
                new[] { "Real Mats", "High-Contrast (H)", "X-Ray" },
                new[] {
                    "Show your avatar's real materials and shaders on preview clones.",
                    "Shades body Magenta and garments Cyan so tiny pinprick clips stand out immediately (shortcut: H).",
                    "Makes garments translucent over real body textures to inspect tight clearance."
                },
                curMode, idx => r.UiSetShaderMode(idx), 25f));

            var botRow = UI.Row(6f, true, Align.Center);
            botRow.style.marginTop = 6f;
            botRow.Add(UI.Check("Highlight spot in Scene View", r.UiSceneHighlight, v => r.UiSetSceneHighlight(v), "Draw severity rings and intersection seams in Scene View."));
            var bf = new VisualElement(); bf.style.flexGrow = 1;
            botRow.Add(bf);
            if (r.UiIsLinkedLive && row.site >= 1 && row.site <= r.UiLiveScan.Results.Count && row.occurrence >= 0 && row.occurrence < r.UiLiveScan.Results[row.site - 1].Occurrences.Count)
            {
                var p3d = UI.Btn("3D Patch", () => Inspect(r.UiLiveScan.Results[row.site - 1].Occurrences[row.occurrence]), UI.BtnVariant.Secondary, "Inspect isolated triangles in 3D.", 22f, 11f);
                p3d.style.marginRight = 6f;
                botRow.Add(p3d);
            }
            botRow.Add(UI.Btn("Measurements ›", () => { r.UiLeaveReviewMode(); activeWorkbenchTab = 2; detailsSubTab = 1; detailsFocusSite = detailsSelectedSite = row.site; RebuildUi(); }, UI.BtnVariant.Secondary, "Jump to full per-pose depth, seam, and segment measurements for this site.", 22f, 11f));
            actCard.Add(botRow);
            scroll.Add(actCard);

            // Sticky Bottom Navigation Footer
            var footer = UI.Row(6f, false, Align.Center);
            footer.style.backgroundColor = UI.HeaderBg;
            footer.style.borderTopWidth = 1f;
            footer.style.borderTopColor = UI.Border;
            UI.SetPadding(footer.style, 8f, 12f);
            footer.style.flexShrink = 0;

            bool hasPrev = spotIdx > 0 || r.UiSelectedItem > 0;
            var prevBtn = UI.Btn("‹ Previous", () =>
            {
                if (spotIdx > 0) r.UiPick(r.UiSelectedItem, spotIdx - 1);
                else if (r.UiSelectedItem > 0) r.UiPick(r.UiSelectedItem - 1, r.UiItems[r.UiSelectedItem - 1].spots.Length - 1);
            }, UI.BtnVariant.Secondary, "Previous spot (←).", 30f, 12f);
            prevBtn.SetEnabled(hasPrev);
            footer.Add(prevBtn);

            var hintLbl = UI.Subtle("←/→ spots · ↑/↓ poses · F focus · H contrast · I mute", 10.5f);
            hintLbl.style.flexGrow = 1;
            hintLbl.style.unityTextAlign = TextAnchor.MiddleCenter;
            hintLbl.style.marginLeft = 6f;
            hintLbl.style.marginRight = 6f;
            footer.Add(hintLbl);

            bool moreInGarment = spotIdx + 1 < item.spots.Length;
            string nextLabel = moreInGarment ? "Next Spot ›" : (r.UiSelectedItem + 1 < r.UiItems.Length ? "Next Garment ›" : "Finish Review");
            var nextBtn = UI.Btn(nextLabel, () =>
            {
                if (moreInGarment) r.UiPick(r.UiSelectedItem, spotIdx + 1);
                else if (r.UiSelectedItem + 1 < r.UiItems.Length) r.UiPick(r.UiSelectedItem + 1, 0);
                else r.UiPick(-1, 0);
            }, UI.BtnVariant.Primary, "Next spot (→).", 30f, 12f);
            footer.Add(nextBtn);
            host.Add(footer);
        }

        // ==================== TAB 3: TECHNICAL DETAILS ====================

        void BuildDetailsTab(VisualElement host)
        {
            var r = reviewHost;
            var data = r != null ? r.UiData : null;
            if (data == null)
            {
                var empty = UI.Col();
                UI.SetPadding(empty.style, 20f, 16f);
                var c = UI.Card(16f, 16f, 0f);
                c.Add(UI.Heading("No scan data yet", 14f));
                c.Add(UI.Subtle("Run a scan in Setup & Scan to inspect Sites, Poses, Layers, Coverage, and Menu Controls."));
                var b = UI.Btn("Go to Setup & Scan", () => { activeWorkbenchTab = 0; RebuildUi(); }, UI.BtnVariant.Primary, "Switch to Step 1 & 2 to pick your avatar and run a scan.", 32f, 12f);
                b.style.marginTop = 10f;
                c.Add(b);
                empty.Add(c);
                host.Add(empty);
                return;
            }

            // Sub-tab bar + compact single-row filter & utility toolbar
            var top = UI.Col();
            top.style.backgroundColor = UI.HeaderBg;
            top.style.borderBottomWidth = 1f;
            top.style.borderBottomColor = UI.Border;
            UI.SetPadding(top.style, 8f, 12f);
            top.style.flexShrink = 0;

            top.Add(UI.Segmented(DetailsTabLabels,
                new[] {
                    "High-level exposure counts, warnings, and top sites to review first.",
                    "Searchable list of all detected clipping sites and their per-pose occurrences.",
                    "Breakdown of every tested pose and menu state grouped by pose family.",
                    "Per-garment crossing counts, peak depths, and clean status.",
                    "Tested surface pairs, deduplicated skips & coverage gaps, and raw log.",
                    "Play Mode Expression Menu sweep results, isolated toggles, and deferred controls."
                },
                detailsSubTab, idx =>
            {
                detailsSubTab = idx; detailsPage = 0; detailsFocusSite = 0; RebuildUi();
            }, 26f));

            var toolRow = UI.Row(6f, false, Align.Center);
            toolRow.style.marginTop = 6f;
            if (detailsSubTab != 0)
            {
                var fLbl = UI.Body("Filter", 11f, UI.TextSecondary, true);
                fLbl.style.marginRight = 6f;
                fLbl.style.flexShrink = 0f;
                toolRow.Add(fLbl);

                var sf = new TextField { value = detailsQuery, tooltip = "Type to filter rows by pose, garment, bone, or control name." };
                UI.StyleField(sf);
                sf.style.flexGrow = 1;
                sf.style.flexShrink = 1;
                sf.style.minWidth = 80f;
                UI.SetMargin(sf.style, 0, 0, 0, 0);
                sf.RegisterValueChangedCallback(ev => { detailsQuery = ev.newValue ?? ""; detailsPage = 0; detailsFocusSite = 0; ScheduleUiRebuild(); });
                toolRow.Add(sf);

                if (!string.IsNullOrEmpty(detailsQuery))
                {
                    var clr = UI.Btn("×", () => { detailsQuery = ""; detailsPage = 0; RebuildUi(); }, UI.BtnVariant.Secondary, "Clear filter text.", 22f, 12f);
                    clr.style.width = 22f;
                    clr.style.marginLeft = 4f;
                    clr.style.flexShrink = 0f;
                    toolRow.Add(clr);
                }
            }
            else
            {
                var meta = UI.Subtle($"{data.avatar} / {data.reference} · {data.time} · {data.milliseconds:N0} ms");
                meta.style.flexGrow = 1;
                toolRow.Add(meta);
            }
            var bCopy = UI.Btn("Copy", () => { EditorGUIUtility.systemCopyBuffer = CrossingReport.TextReport(data); ShowNotification(new GUIContent("Copied full text report")); }, UI.BtnVariant.Secondary, "Copy full text report to clipboard.", 22f, 11f);
            var bDiag = UI.Btn("Diag", () => { EditorGUIUtility.systemCopyBuffer = CrossingRigSupport.Log.BuildDiagnostics(data); ShowNotification(new GUIContent("Copied diagnostics")); }, UI.BtnVariant.Secondary, "Copy version & recent logs for bug reports.", 22f, 11f);
            var bDir = UI.Btn("Folder", () => r.UiOpenReportsFolder(), UI.BtnVariant.Secondary, "Open AvatarClippingAuditReports folder.", 22f, 11f);
            bCopy.style.marginLeft = 6f; bCopy.style.flexShrink = 0f;
            bDiag.style.marginLeft = 4f; bDiag.style.flexShrink = 0f;
            bDir.style.marginLeft = 4f; bDir.style.flexShrink = 0f;
            toolRow.Add(bCopy); toolRow.Add(bDiag); toolRow.Add(bDir);
            top.Add(toolRow);
            host.Add(top);

            var scroll = UI.Scroller();
            UI.SetPadding(scroll.contentContainer.style, 10f, 12f);
            host.Add(scroll);

            bool Matches(string txt) => string.IsNullOrEmpty(detailsQuery) || (txt != null && txt.IndexOf(detailsQuery, StringComparison.OrdinalIgnoreCase) >= 0);

            if (detailsSubTab == 0) BuildDetailsOverview(scroll, r, data);
            else if (detailsSubTab == 1) BuildDetailsSites(scroll, r, data, Matches);
            else if (detailsSubTab == 2) BuildDetailsPoses(scroll, data, Matches);
            else if (detailsSubTab == 3) BuildDetailsLayers(scroll, data, Matches);
            else if (detailsSubTab == 5) BuildDetailsControls(scroll, data, Matches);
            else BuildDetailsCoverage(scroll, data, Matches);
        }

        static VisualElement MakeStatTile(string label, string value, Color valueColor)
        {
            var tile = UI.Col(2f);
            tile.style.flexGrow = 1;
            tile.style.flexBasis = 0;
            tile.style.backgroundColor = UI.TrackBg;
            UI.SetBorder(tile.style, 1f, UI.Border);
            UI.SetRadius(tile.style, 5f);
            UI.SetPadding(tile.style, 8f, 10f);
            tile.Add(UI.Heading(value, 16f, valueColor));
            tile.Add(UI.Subtle(label, 10.5f));
            return tile;
        }

        void BuildDetailsOverview(VisualElement scroll, CrossingReport r, CrossingReport.Data data)
        {
            var review = r.UiSites.Where(x => !x.contact).ToArray();
            int open = review.Count(x => x.visibility >= (int)CrossingIndex.Exposure.Open);
            int unc = review.Count(x => x.visibility == (int)CrossingIndex.Exposure.Uncertain);
            int hidden = Math.Max(0, review.Length - open - unc);
            int contacts = r.UiSites.Length - review.Length;

            var card = UI.Card(12f, 14f, 10f);
            var statRow = UI.Row(6f, false, Align.Stretch);
            var t1 = MakeStatTile("Likely External", open.ToString("N0"), open > 0 ? UI.AccentText : UI.SuccessCol); t1.style.marginRight = 6f;
            var t2 = MakeStatTile("Unsure", unc.ToString("N0"), unc > 0 ? UI.VisibleCol : UI.TextSecondary); t2.style.marginRight = 6f;
            var t3 = MakeStatTile("Likely Internal", hidden.ToString("N0"), UI.TextSecondary); t3.style.marginRight = 6f;
            var t4 = MakeStatTile("Contacts", contacts.ToString("N0"), UI.TextSecondary);
            statRow.Add(t1); statRow.Add(t2); statRow.Add(t3); statRow.Add(t4);
            card.Add(statRow);

            // Stacked proportional visibility bar
            if (review.Length > 0)
            {
                var bar = UI.Row(0f, false, Align.Stretch);
                bar.style.height = 6f;
                bar.style.backgroundColor = UI.TrackBg;
                UI.SetRadius(bar.style, 3f);
                bar.style.overflow = Overflow.Hidden;
                bar.style.marginTop = 10f;
                bar.style.marginBottom = 8f;
                if (open > 0) { var seg = new VisualElement(); seg.style.width = Length.Percent(100f * open / review.Length); seg.style.backgroundColor = UI.Accent; bar.Add(seg); }
                if (unc > 0) { var seg = new VisualElement(); seg.style.width = Length.Percent(100f * unc / review.Length); seg.style.backgroundColor = UI.VisibleCol; bar.Add(seg); }
                if (hidden > 0) { var seg = new VisualElement(); seg.style.flexGrow = 1; seg.style.backgroundColor = UI.Border; bar.Add(seg); }
                card.Add(bar);
            }

            var meta = UI.Subtle($"{data.source} · {data.suite} · {data.poses.Length} poses/states · {data.layers.Length} garments · {data.pairs} pairs ({data.reused} reused) · {data.rows.Length:N0} observations");
            meta.style.marginTop = 4f;
            card.Add(meta);
            if (data.gaps > 0)
            {
                var gb = UI.Banner($"{AmountText(data.gaps, "coverage gap", "coverage gaps")} recorded.", UI.Tone.Warning, "View Coverage", () => { detailsSubTab = 4; coverageFilterMode = 1; detailsPage = 0; RebuildUi(); });
                gb.style.marginTop = 8f; gb.style.marginBottom = 0f;
                card.Add(gb);
            }
            if (data.nearMisses > 0)
            {
                var nm = UI.Banner($"Z-fighting / near-miss warnings: {data.nearMisses:N0} close-clearance hits.", UI.Tone.Warning);
                nm.style.marginTop = 8f; nm.style.marginBottom = 0f;
                card.Add(nm);
            }
            scroll.Add(card);

            var topHead = UI.Heading("Top Sites to Review First", 12.5f, UI.TextSecondary);
            topHead.style.marginBottom = 6f;
            scroll.Add(topHead);
            foreach (var s in review.Take(8))
            {
                int siteId = s.site;
                var row = UI.Row(8f, false, Align.Center);
                row.style.backgroundColor = UI.SurfaceBg;
                UI.SetBorder(row.style, 1f, UI.Border);
                UI.SetRadius(row.style, 6f);
                UI.SetPadding(row.style, 8f, 12f);
                row.style.marginBottom = 5f;
                row.style.flexShrink = 0f;

                var left = UI.Col(1f);
                left.style.flexGrow = 1; left.style.flexShrink = 1;
                string sGar = CrossingReport.Friendly((s.path ?? "").Split('/').Last());
                string sPair = string.IsNullOrEmpty(s.sourcePath) ? sGar : $"{sGar} ↔ {CrossingReport.Friendly(s.sourcePath.Split('/').Last())}";
                left.Add(UI.Body($"{sPair}  ·  {CrossingReport.Friendly(s.bone, true)}", 12.5f, UI.TextPrimary, true));
                left.Add(UI.Subtle($"Site #{s.site}  ·  {CrossingReport.PoseName(s.pose)}  ·  {s.seam:F1} mm seam"));
                row.Add(left);

                var pill = UI.Pill(UI.SeverityLabel(s.depth), UI.SeverityTone(s.depth));
                pill.style.marginRight = 6f;
                row.Add(pill);
                row.Add(UI.Body("›", 15f, UI.TextDim, true));

                row.RegisterCallback<PointerEnterEvent>(_ => { row.style.backgroundColor = UI.SurfaceHover; UI.SetBorder(row.style, 1f, UI.BorderHover); });
                row.RegisterCallback<PointerLeaveEvent>(_ => { row.style.backgroundColor = UI.SurfaceBg; UI.SetBorder(row.style, 1f, UI.Border); });
                row.RegisterCallback<ClickEvent>(_ => { if (r.UiJumpToSite(siteId)) activeWorkbenchTab = 1; RebuildUi(); });
                scroll.Add(row);
            }
            if (review.Length == 0) scroll.Add(UI.Banner("No review sites in the tested surface pairs.", UI.Tone.Success));
        }

        void BuildDetailsSites(VisualElement scroll, CrossingReport r, CrossingReport.Data data, Func<string, bool> matches)
        {
            var baseRows = string.IsNullOrEmpty(detailsQuery)
                ? r.UiSites
                : data.rows.Where(x => matches($"{x.pose} {CrossingReport.PoseName(x.pose)} {x.path} {x.sourcePath} {x.bone} {CrossingReport.Friendly(x.bone, true)} {x.evidence}"))
                    .GroupBy(x => x.site).Select(g => g.OrderByDescending(x => x.visibility).ThenByDescending(x => CrossingReport.DepthBucket(x.depth)).ThenBy(x => CrossingReport.ToggleTermCount(x.pose)).ThenByDescending(x => x.depth).First()).ToArray();
            int dBodyCnt = baseRows.Count(x => string.IsNullOrEmpty(x.sourcePath));
            int dC2CCnt = baseRows.Length - dBodyCnt;
            var dPairSeg = UI.Segmented(
                new[] { $"All ({baseRows.Length})", $"Body to Clothes ({dBodyCnt})", $"Clothes to Clothes ({dC2CCnt})" },
                new[] {
                    "Show all clipping sites.",
                    "Show only Body-to-Clothes sites.",
                    "Show only Clothes-to-Clothes sites."
                },
                Mathf.Clamp(detailsPairFilter, 0, 2),
                idx => { detailsPairFilter = idx; detailsPage = 0; RebuildUi(); },
                25f);
            dPairSeg.style.marginBottom = 8f;
            scroll.Add(dPairSeg);

            var rows = detailsPairFilter == 0 ? baseRows
                : (detailsPairFilter == 1 ? baseRows.Where(x => string.IsNullOrEmpty(x.sourcePath)).ToArray()
                : baseRows.Where(x => !string.IsNullOrEmpty(x.sourcePath)).ToArray());
            if (detailsFocusSite != 0)
            {
                scroll.Add(UI.Banner($"Filtered to Site #{detailsFocusSite}", UI.Tone.Accent, "Show All Sites", () => { detailsFocusSite = 0; RebuildUi(); }));
                rows = rows.Where(x => x.site == detailsFocusSite).ToArray();
            }

            // Embedded live 3D patch preview when inspecting a live scan site
            if (selected != null && scan != null && r.UiIsLinkedLive)
            {
                var pCard = UI.Card(10f, 12f, 10f);
                var pHead = UI.Row(6f, true, Align.Center);
                pHead.Add(UI.Heading($"3D Patch: {CrossingReport.Friendly((selected.Path ?? "").Split('/').Last())} · {CrossingReport.Friendly(selected.Bone, true)}", 12f));
                var pf = new VisualElement(); pf.style.flexGrow = 1; pHead.Add(pf);
                pHead.Add(UI.Btn("Frame", Frame, UI.BtnVariant.Secondary, "Frame this isolated clipping patch in Scene View.", 22f, 10.5f));
                var rBtn = UI.Btn("Recheck", Recheck, UI.BtnVariant.Secondary, "Re-test only this garment and pose to verify an edit.", 22f, 10.5f);
                rBtn.style.marginLeft = 4f; pHead.Add(rBtn);
                pCard.Add(pHead);

                var imgui = new IMGUIContainer(() => DrawPatchGui(GUILayoutUtility.GetRect(1, 210, GUILayout.ExpandWidth(true))));
                imgui.style.height = 212f;
                imgui.style.marginTop = 6f;
                pCard.Add(imgui);
                if (!string.IsNullOrEmpty(recheck)) pCard.Add(UI.Subtle(recheck, 11f));
                scroll.Add(pCard);
            }

            foreach (var row in Paginate(scroll, rows))
            {
                int siteId = row.site;
                bool expanded = detailsSelectedSite == siteId;
                var occs = data.rows.Where(x => x.site == siteId).ToArray();

                var card = UI.Card(8f, 12f, 6f);
                var head = UI.Row(6f, false, Align.Center);
                var left = UI.Col(1f);
                left.style.flexGrow = 1; left.style.flexShrink = 1;
                string rGar = CrossingReport.Friendly((row.path ?? "").Split('/').Last());
                string rPair = string.IsNullOrEmpty(row.sourcePath) ? rGar : $"{rGar} ↔ {CrossingReport.Friendly(row.sourcePath.Split('/').Last())}";
                left.Add(UI.Body($"{(expanded ? "▾" : "▸")}  {rPair}  ·  {CrossingReport.Friendly(row.bone, true)}", 12.5f, UI.TextPrimary, true));
                left.Add(UI.Subtle($"Site #{row.site}  ·  {AmountText(occs.Length, "pose", "poses")}  ·  {row.evidence}"));
                left.RegisterCallback<ClickEvent>(_ => { detailsSelectedSite = expanded ? 0 : siteId; RebuildUi(); });
                head.Add(left);

                head.Add(UI.Pill(UI.SeverityLabel(row.depth), UI.SeverityTone(row.depth)));
                var jump = UI.Btn("Review", () => { if (r.UiJumpToSite(siteId)) activeWorkbenchTab = 1; RebuildUi(); }, UI.BtnVariant.Secondary, "Open this site in the Review tab and frame it in Scene View.", 22f, 10.5f);
                jump.style.marginLeft = 6f;
                jump.style.flexShrink = 0f;
                head.Add(jump);
                card.Add(head);

                if (expanded)
                {
                    card.Add(UI.Divider(6f));
                    foreach (var occ in occs)
                    {
                        var oRow = UI.Row(6f, true, Align.Center);
                        oRow.style.backgroundColor = UI.TrackBg;
                        UI.SetRadius(oRow.style, 4f);
                        UI.SetPadding(oRow.style, 6f, 8f);
                        oRow.style.marginBottom = 4f;

                        var oTxt = UI.Col();
                        oTxt.style.flexGrow = 1;
                        oTxt.Add(UI.Body(CrossingReport.PoseName(occ.pose), 11.5f, UI.TextPrimary, true));
                        oTxt.Add(UI.Subtle($"{occ.evidence} · {occ.segments} segs · {occ.seam:F2} mm seam · {CrossingReport.UiDepth(occ.depth)} depth"));
                        oRow.Add(oTxt);
                        if (r.UiIsLinkedLive && occ.site >= 1 && occ.site <= r.UiLiveScan.Results.Count && occ.occurrence >= 0 && occ.occurrence < r.UiLiveScan.Results[occ.site - 1].Occurrences.Count)
                        {
                            var captured = r.UiLiveScan.Results[occ.site - 1].Occurrences[occ.occurrence];
                            oRow.Add(UI.Btn("3D Patch", () => Inspect(captured), UI.BtnVariant.Secondary, "Inspect the isolated triangle intersection patch in 3D.", 22f, 10.5f));
                        }
                        card.Add(oRow);
                    }
                }
                scroll.Add(card);
            }
        }

        void BuildDetailsPoses(VisualElement scroll, CrossingReport.Data data, Func<string, bool> matches)
        {
            var filtered = data.poses.Where(x => matches(x.label) || matches(CrossingReport.PoseName(x.label)) || matches(CrossingReport.PoseGroupName(x.label))).ToArray();
            if (filtered.Length == 0) { scroll.Add(UI.Banner("No matching poses.", UI.Tone.Neutral)); return; }
            foreach (var grp in filtered.GroupBy(x => CrossingReport.UiClassifyPoseGroup(x.label)).OrderBy(g => g.Key))
            {
                var gNames = CrossingReport.UiPoseGroupNames;
                string gName = grp.Key >= 0 && grp.Key < gNames.Length ? gNames[grp.Key] : "Other";
                var gh = UI.Heading($"{gName} ({grp.Count()})", 12f, UI.AccentText);
                gh.style.marginTop = 8f; gh.style.marginBottom = 5f;
                scroll.Add(gh);
                foreach (var p in grp.OrderByDescending(x => x.external).ThenByDescending(x => x.sites))
                {
                    string filterPose = p.label ?? "";
                    var card = UI.Row(8f, false, Align.Center);
                    card.style.backgroundColor = UI.SurfaceBg;
                    UI.SetBorder(card.style, 1f, UI.Border);
                    UI.SetRadius(card.style, 6f);
                    UI.SetPadding(card.style, 8f, 12f);
                    card.style.marginBottom = 5f;
                    card.style.flexShrink = 0f;

                    var left = UI.Col(1f);
                    left.style.flexGrow = 1; left.style.flexShrink = 1;
                    left.Add(UI.Body(CrossingReport.PoseName(p.label), 12.5f, UI.TextPrimary, true));
                    left.Add(UI.Subtle($"{p.sites} sites · {p.contacts} contacts · {p.pairs} pairs · {p.segments:N0} segs"));
                    card.Add(left);

                    if (p.external > 0)
                    {
                        var extP = UI.Pill($"{p.external} external", UI.Tone.Accent);
                        extP.style.marginRight = 4f;
                        card.Add(extP);
                    }
                    if (p.depth > 0f)
                    {
                        var dp = UI.Pill(UI.SeverityLabel(p.depth), UI.SeverityTone(p.depth));
                        dp.style.marginRight = 4f;
                        card.Add(dp);
                    }
                    else
                    {
                        card.Add(UI.Pill("Clean", UI.Tone.Success));
                    }
                    card.Add(UI.Body("›", 14f, UI.TextDim, true));

                    card.RegisterCallback<PointerEnterEvent>(_ => { card.style.backgroundColor = UI.SurfaceHover; UI.SetBorder(card.style, 1f, UI.BorderHover); });
                    card.RegisterCallback<PointerLeaveEvent>(_ => { card.style.backgroundColor = UI.SurfaceBg; UI.SetBorder(card.style, 1f, UI.Border); });
                    card.RegisterCallback<ClickEvent>(_ => { detailsSubTab = 1; detailsQuery = filterPose; detailsPage = 0; RebuildUi(); });
                    scroll.Add(card);
                }
            }
        }

        void BuildDetailsLayers(VisualElement scroll, CrossingReport.Data data, Func<string, bool> matches)
        {
            foreach (var l in Paginate(scroll, data.layers.Where(x => matches(x.label)).ToArray()))
            {
                string term = l.label ?? "";
                if (term.StartsWith("#", StringComparison.Ordinal)) { int sp = term.IndexOf(' '); if (sp > 0 && sp + 1 < term.Length) term = term.Substring(sp + 1); }

                var card = UI.Row(8f, false, Align.Center);
                card.style.backgroundColor = UI.SurfaceBg;
                UI.SetBorder(card.style, 1f, UI.Border);
                UI.SetRadius(card.style, 6f);
                UI.SetPadding(card.style, 8f, 12f);
                card.style.marginBottom = 5f;
                card.style.flexShrink = 0f;

                var left = UI.Col(1f);
                left.style.flexGrow = 1; left.style.flexShrink = 1;
                left.Add(UI.Body(CrossingReport.Friendly(term), 12.5f, UI.TextPrimary, true));
                left.Add(UI.Subtle($"{l.sites} sites · {l.contacts} contacts · {l.pairs} pairs · {l.segments:N0} segs"));
                card.Add(left);

                if (l.external > 0)
                {
                    var extP = UI.Pill($"{l.external} external", UI.Tone.Accent);
                    extP.style.marginRight = 4f;
                    card.Add(extP);
                }
                if (l.depth > 0f)
                    card.Add(UI.Pill(UI.SeverityLabel(l.depth), UI.SeverityTone(l.depth)));
                else
                    card.Add(UI.Pill("Clean", UI.Tone.Success));
                var ch = UI.Body("›", 14f, UI.TextDim, true);
                ch.style.marginLeft = 4f;
                card.Add(ch);

                card.RegisterCallback<PointerEnterEvent>(_ => { card.style.backgroundColor = UI.SurfaceHover; UI.SetBorder(card.style, 1f, UI.BorderHover); });
                card.RegisterCallback<PointerLeaveEvent>(_ => { card.style.backgroundColor = UI.SurfaceBg; UI.SetBorder(card.style, 1f, UI.Border); });
                card.RegisterCallback<ClickEvent>(_ => { detailsSubTab = 1; detailsQuery = term; detailsPage = 0; RebuildUi(); });
                scroll.Add(card);
            }
        }

        // Structured parser for Coverage lines: "pose | #idx Name | A x B triangles | N segments"
        static bool TryParsePairLine(string line, out string pose, out string garment, out string tris, out int segments)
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

        static string CompactTriCount(string raw)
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

        void BuildDetailsCoverage(VisualElement scroll, CrossingReport.Data data, Func<string, bool> matches)
        {
            var all = data.coverage ?? Array.Empty<string>();
            var rawSkips = new List<(string Badge, UI.Tone Tone, string Text)>();
            var pairCrossings = new List<(string Pose, string Garment, string Tris, int Segs, string Raw)>();
            var allPairs = new List<(string Pose, string Garment, string Tris, int Segs, string Raw)>();
            string timingNote = null;
            string modeNote = null;

            foreach (var line in all)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (TryParsePairLine(line, out string pose, out string garment, out string tris, out int segs))
                {
                    var item = (pose, garment, tris, segs, line);
                    allPairs.Add(item);
                    if (segs > 0) pairCrossings.Add(item);
                }
                else if (line.StartsWith("Incomplete |", StringComparison.Ordinal))
                    rawSkips.Add(("GAP", UI.Tone.Warning, line.Substring("Incomplete |".Length).Trim()));
                else if (line.StartsWith("Anatomy exclusion", StringComparison.Ordinal))
                    rawSkips.Add(("ANATOMY", UI.Tone.Neutral, line));
                else if (line.StartsWith("Inactive or unavailable", StringComparison.Ordinal))
                    rawSkips.Add(("INACTIVE", UI.Tone.Neutral, line));
                else if (line.StartsWith("Excluded ", StringComparison.Ordinal))
                    rawSkips.Add(("EXCLUDED", UI.Tone.Neutral, line));
                else if (line.StartsWith("Skipped ", StringComparison.Ordinal))
                    rawSkips.Add(("SKIPPED", UI.Tone.Neutral, line));
                else if (line.EndsWith("pairs reused", StringComparison.Ordinal))
                    timingNote = line;
                else if (modeNote == null && (line.StartsWith("Play Mode", StringComparison.Ordinal) || line.StartsWith("Edit Mode", StringComparison.Ordinal) || line.StartsWith("Live frame", StringComparison.Ordinal)))
                    modeNote = line;
            }

            // Group identical per-pose notices (e.g. same inactive garment across 22 states) and float GAP entries to the top
            var gapsAndSkips = rawSkips
                .GroupBy(x => (x.Badge, x.Text))
                .Select(g => (Badge: g.Key.Badge, Tone: g.First().Tone, Text: g.Key.Text, Count: g.Count()))
                .OrderBy(x => x.Badge == "GAP" ? 0 : 1)
                .ThenBy(x => x.Badge, StringComparer.Ordinal)
                .ToList();

            // Compact top summary card
            var sumCard = UI.Card(10f, 12f, 8f);
            var sumPills = UI.Row(5f, true, Align.Center);
            var p1 = UI.Pill($"{allPairs.Count} pairs tested", UI.Tone.Neutral); p1.style.marginRight = 4f; p1.style.marginBottom = 4f; sumPills.Add(p1);
            var p2 = UI.Pill($"{pairCrossings.Count} with crossings", pairCrossings.Count > 0 ? UI.Tone.Accent : UI.Tone.Success); p2.style.marginRight = 4f; p2.style.marginBottom = 4f; sumPills.Add(p2);
            var p3 = UI.Pill(data.gaps > 0 ? AmountText(data.gaps, "gap", "gaps") : "0 gaps", data.gaps > 0 ? UI.Tone.Warning : UI.Tone.Success); p3.style.marginRight = 4f; p3.style.marginBottom = 4f; sumPills.Add(p3);
            if (gapsAndSkips.Count > 0) { var p4 = UI.Pill($"{gapsAndSkips.Count} skips/notices", UI.Tone.Neutral); p4.style.marginBottom = 4f; sumPills.Add(p4); }
            sumCard.Add(sumPills);
            if (!string.IsNullOrEmpty(modeNote)) sumCard.Add(UI.Subtle(modeNote + (string.IsNullOrEmpty(timingNote) ? "" : "  ·  " + timingNote)));
            scroll.Add(sumCard);

            // Clean sub-filter segmented strip
            var subSeg = UI.Segmented(
                new[] { $"Crossings ({pairCrossings.Count})", $"Skips & Gaps ({gapsAndSkips.Count})", $"All Pairs ({allPairs.Count})", "Raw Log" },
                new[] {
                    "Surface pairs that had 1 or more intersecting segments (click any row to inspect Sites).",
                    "Deduplicated exclusions, inactive layers, and coverage gaps.",
                    "Every tested body-vs-garment pair including clean 0-segment pairs.",
                    "Unfiltered raw diagnostic lines from the scan."
                },
                coverageFilterMode,
                idx => { coverageFilterMode = idx; detailsPage = 0; RebuildUi(); }, 25f);
            subSeg.style.marginBottom = 8f;
            scroll.Add(subSeg);

            if (coverageFilterMode == 0 || coverageFilterMode == 2)
            {
                var src = (coverageFilterMode == 0 ? pairCrossings : allPairs)
                    .Where(x => matches(x.Pose) || matches(CrossingReport.PoseName(x.Pose)) || matches(x.Garment) || matches(x.Raw))
                    .ToArray();
                if (src.Length == 0)
                {
                    scroll.Add(UI.Banner(coverageFilterMode == 0 ? "No intersecting pairs match this filter." : "No pairs match this filter.", UI.Tone.Neutral));
                    return;
                }
                foreach (var p in Paginate(scroll, src))
                {
                    string filterGarment = p.Garment;
                    var row = UI.Row(8f, false, Align.Center);
                    row.style.backgroundColor = UI.SurfaceBg;
                    UI.SetBorder(row.style, 1f, UI.Border);
                    UI.SetRadius(row.style, 5f);
                    UI.SetPadding(row.style, 7f, 10f);
                    row.style.marginBottom = 4f;
                    row.style.flexShrink = 0f;

                    var left = UI.Col(1f);
                    left.style.flexGrow = 1; left.style.flexShrink = 1;
                    left.Add(UI.Body(CrossingReport.Friendly(p.Garment), 12f, UI.TextPrimary, true));
                    left.Add(UI.Subtle(CrossingReport.PoseName(p.Pose), 11f));
                    row.Add(left);

                    var triLbl = UI.Subtle(CompactTriCount(p.Tris), 10.5f);
                    triLbl.style.marginRight = 8f;
                    triLbl.style.flexShrink = 0f;
                    row.Add(triLbl);

                    var segPill = p.Segs > 0
                        ? UI.Pill($"{p.Segs:N0} segs", p.Segs >= 250 ? UI.Tone.Visible : UI.Tone.Accent)
                        : UI.Pill("Clean", UI.Tone.Success);
                    row.Add(segPill);

                    if (p.Segs > 0)
                    {
                        var ch = UI.Body("›", 14f, UI.TextDim, true);
                        ch.style.marginLeft = 6f;
                        ch.style.flexShrink = 0f;
                        row.Add(ch);
                        row.RegisterCallback<PointerEnterEvent>(_ => { row.style.backgroundColor = UI.SurfaceHover; UI.SetBorder(row.style, 1f, UI.BorderHover); });
                        row.RegisterCallback<PointerLeaveEvent>(_ => { row.style.backgroundColor = UI.SurfaceBg; UI.SetBorder(row.style, 1f, UI.Border); });
                        row.RegisterCallback<ClickEvent>(_ => { detailsSubTab = 1; detailsQuery = filterGarment; detailsPage = 0; RebuildUi(); });
                    }
                    scroll.Add(row);
                }
            }
            else if (coverageFilterMode == 1)
            {
                var src = gapsAndSkips.Where(x => matches(x.Badge) || matches(x.Text)).ToArray();
                if (src.Length == 0)
                {
                    scroll.Add(UI.Banner("No exclusions, skips, or coverage gaps recorded.", UI.Tone.Success));
                    return;
                }
                foreach (var item in Paginate(scroll, src))
                {
                    var row = UI.Row(8f, false, Align.Center);
                    row.style.backgroundColor = UI.SurfaceBg;
                    UI.SetBorder(row.style, 1f, UI.Border);
                    UI.SetRadius(row.style, 5f);
                    UI.SetPadding(row.style, 7f, 10f);
                    row.style.marginBottom = 4f;
                    row.style.flexShrink = 0f;

                    var badge = UI.Pill(item.Badge, item.Tone);
                    badge.style.marginRight = 8f;
                    row.Add(badge);

                    var txt = UI.Body(item.Text, 11.5f, UI.TextPrimary);
                    txt.style.flexGrow = 1; txt.style.flexShrink = 1;
                    row.Add(txt);
                    if (item.Count > 1)
                    {
                        var cnt = UI.Pill($"×{item.Count}", UI.Tone.Neutral, $"Recorded across {item.Count} tested states.");
                        cnt.style.marginLeft = 8f;
                        row.Add(cnt);
                    }
                    scroll.Add(row);
                }
            }
            else
            {
                var rawRows = all.Where(matches).ToArray();
                foreach (var line in Paginate(scroll, rawRows))
                {
                    var lbl = UI.Subtle(line, 11f);
                    lbl.style.marginBottom = 3f;
                    lbl.style.flexShrink = 0f;
                    scroll.Add(lbl);
                }
            }
        }

        void BuildDetailsControls(VisualElement scroll, CrossingReport.Data data, Func<string, bool> matches)
        {
            var rawEntries = new List<(string Badge, UI.Tone Tone, string Text)>();
            string planLine = null;
            string sweepSummary = null;

            foreach (var line in data.coverage ?? Array.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (line.StartsWith("Menu plan:", StringComparison.Ordinal)) { planLine = line; continue; }
                if (line.StartsWith("Play Mode auto-sweep", StringComparison.Ordinal)) { sweepSummary = line; continue; }

                (string Badge, UI.Tone Tone, string Text)? entry = null;
                if (line.StartsWith("Tested control:", StringComparison.Ordinal))
                    entry = ("TESTED", UI.Tone.Accent, line.Substring("Tested control:".Length).Trim());
                else if (line.StartsWith("Tested interaction combo:", StringComparison.Ordinal))
                    entry = ("COMBO", UI.Tone.Accent, line.Substring("Tested interaction combo:".Length).Trim());
                else if (line.StartsWith("Isolated offending toggle(s):", StringComparison.Ordinal))
                    entry = ("ISOLATED", UI.Tone.Accent, line.Substring("Isolated offending toggle(s):".Length).Trim());
                else if (line.StartsWith("Self-reset control", StringComparison.Ordinal))
                    entry = ("SELF-RESET", UI.Tone.Accent, line);
                else if (line.StartsWith("Equivalent ", StringComparison.Ordinal))
                    entry = ("EQUIV", UI.Tone.Success, line);
                else if (line.StartsWith("Skipped ", StringComparison.Ordinal) || line.StartsWith("Cosmetic controls:", StringComparison.Ordinal))
                    entry = ("SKIPPED", UI.Tone.Neutral, line);
                else if (line.StartsWith("Budget deferred:", StringComparison.Ordinal))
                    entry = ("DEFERRED", UI.Tone.Warning, line.Substring("Budget deferred:".Length).Trim());
                else if (line.StartsWith("Incomplete |", StringComparison.Ordinal))
                    entry = ("GAP", UI.Tone.Warning, line.Substring("Incomplete |".Length).Trim());

                if (entry.HasValue) rawEntries.Add(entry.Value);
            }

            var allEntries = rawEntries
                .GroupBy(x => (x.Badge, x.Text))
                .Select(g => (Badge: g.Key.Badge, Tone: g.First().Tone, Text: g.Key.Text, Count: g.Count()))
                .ToList();
            var tested = allEntries.Where(e => e.Badge == "TESTED" || e.Badge == "COMBO" || e.Badge == "ISOLATED" || e.Badge == "SELF-RESET").ToList();
            var skipped = allEntries.Where(e => e.Badge == "SKIPPED" || e.Badge == "EQUIV").ToList();
            var deferred = allEntries.Where(e => e.Badge == "DEFERRED" || e.Badge == "GAP").OrderBy(e => e.Badge == "GAP" ? 0 : 1).ToList();

            if (allEntries.Count == 0 && string.IsNullOrEmpty(planLine))
            {
                scroll.Add(UI.Banner("No menu sweep diagnostics recorded. Run a Play Mode scan with Auto-sweep enabled.", UI.Tone.Neutral));
                return;
            }

            var sumCard = UI.Card(10f, 12f, 8f);
            var pills = UI.Row(5f, true, Align.Center);
            var p1 = UI.Pill($"{tested.Count} tested", UI.Tone.Accent); p1.style.marginRight = 4f; p1.style.marginBottom = 4f; pills.Add(p1);
            var p2 = UI.Pill($"{skipped.Count} skipped / reused", UI.Tone.Neutral); p2.style.marginRight = 4f; p2.style.marginBottom = 4f; pills.Add(p2);
            var p3 = UI.Pill(deferred.Count > 0 ? $"{deferred.Count} deferred / gaps" : "0 deferred", deferred.Count > 0 ? UI.Tone.Warning : UI.Tone.Success); p3.style.marginBottom = 4f; pills.Add(p3);
            sumCard.Add(pills);
            if (!string.IsNullOrEmpty(planLine)) sumCard.Add(UI.Subtle(planLine));
            if (!string.IsNullOrEmpty(sweepSummary)) sumCard.Add(UI.Subtle(sweepSummary));
            scroll.Add(sumCard);

            var seg = UI.Segmented(
                new[] { $"Tested ({tested.Count})", $"Skipped ({skipped.Count})", $"Deferred ({deferred.Count})", $"All ({allEntries.Count})" },
                new[] {
                    "Expression Menu controls, interaction combos, and isolated offending toggles evaluated in Play Mode.",
                    "Purely cosmetic or equivalent controls skipped to save scan time.",
                    "Controls deferred by the trial budget or that failed to hold/settle.",
                    "All recorded menu sweep entries."
                },
                controlsFilterMode,
                idx => { controlsFilterMode = idx; detailsPage = 0; RebuildUi(); }, 25f);
            seg.style.marginBottom = 8f;
            scroll.Add(seg);

            var active = (controlsFilterMode == 0 ? tested : controlsFilterMode == 1 ? skipped : controlsFilterMode == 2 ? deferred : allEntries)
                .Where(x => matches(x.Badge) || matches(x.Text))
                .ToArray();
            if (active.Length == 0)
            {
                scroll.Add(UI.Banner("No menu controls match this filter.", UI.Tone.Neutral));
                return;
            }
            foreach (var item in Paginate(scroll, active))
            {
                var row = UI.Row(8f, false, Align.Center);
                row.style.backgroundColor = UI.SurfaceBg;
                UI.SetBorder(row.style, 1f, UI.Border);
                UI.SetRadius(row.style, 5f);
                UI.SetPadding(row.style, 7f, 10f);
                row.style.marginBottom = 4f;
                row.style.flexShrink = 0f;

                var badge = UI.Pill(item.Badge, item.Tone);
                badge.style.marginRight = 8f;
                row.Add(badge);

                var txt = UI.Body(item.Text, 11.5f, UI.TextPrimary);
                txt.style.flexGrow = 1; txt.style.flexShrink = 1;
                row.Add(txt);
                if (item.Count > 1)
                {
                    var cnt = UI.Pill($"×{item.Count}", UI.Tone.Neutral);
                    cnt.style.marginLeft = 8f;
                    row.Add(cnt);
                }
                scroll.Add(row);
            }
        }

        T[] Paginate<T>(VisualElement scroll, T[] all)
        {
            const int pageSize = 40;
            int pages = Math.Max(1, (all.Length + pageSize - 1) / pageSize);
            detailsPage = Mathf.Clamp(detailsPage, 0, pages - 1);
            var bar = UI.Row(6f, false, Align.Center);
            bar.style.marginBottom = 6f;
            bar.style.flexShrink = 0f;
            var info = UI.Subtle($"{all.Length} result{(all.Length == 1 ? "" : "s")} · Page {detailsPage + 1} / {pages}");
            info.style.flexGrow = 1;
            bar.Add(info);
            var prev = UI.Btn("‹ Prev", () => { detailsPage--; RebuildUi(); }, UI.BtnVariant.Secondary, "Previous page of results.", 22f, 10.5f);
            prev.SetEnabled(detailsPage > 0);
            var next = UI.Btn("Next ›", () => { detailsPage++; RebuildUi(); }, UI.BtnVariant.Secondary, "Next page of results.", 22f, 10.5f);
            next.style.marginLeft = 4f;
            next.SetEnabled(detailsPage + 1 < pages);
            bar.Add(prev); bar.Add(next);
            scroll.Add(bar);
            return all.Skip(detailsPage * pageSize).Take(pageSize).ToArray();
        }
    }
}
