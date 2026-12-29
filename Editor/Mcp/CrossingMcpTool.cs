using System;
using System.Text;
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Editor.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace VRChatTools.Crossings.Mcp
{
    /// <summary>
    /// Optional zero-dependency Unity MCP bridge for Avatar Clipping Utility.
    /// Compiled only when both com.vrchat.avatars >= 3.5.0 and com.coplaydev.unity-mcp are installed;
    /// auto-registers the native `clipping_utility` tool via MCPForUnity's CommandRegistry.
    /// </summary>
    [McpForUnityTool(
        "clipping_utility",
        Description = "Nondestructive VRChat SDK3 Avatar Clipping Utility. Actions: list_avatars, inspect_avatar, audit, start_play_mode, play_status, cancel_play_mode, last_report, spot_detail, capture_spot, focus_spot, exit_review, blender_script, mute, unmute, rules, coverage, export_html, save_baseline, compare_baseline, diagnostics.",
        AutoRegister = true,
        Group = "core")]
    public static class CrossingMcpTool
    {
        public class Parameters
        {
            [ToolParameter("Action to run: list_avatars, inspect_avatar, audit, start_play_mode, play_status, cancel_play_mode, last_report, spot_detail, capture_spot, focus_spot, exit_review, blender_script, mute, unmute, rules, coverage, export_html, save_baseline, compare_baseline, diagnostics.", Required = true)]
            public string action { get; set; }

            [ToolParameter("Target avatar GameObject name in the active scene (optional when only one active avatar exists).", Required = false)]
            public string avatarName { get; set; }

            [ToolParameter("Optional single SkinnedMeshRenderer layer name to test.", Required = false)]
            public string onlyLayerName { get; set; }

            [ToolParameter("Pair-type filter for audit/last_report: 'all' (default), 'body' (body-to-clothes), or 'clothes' (clothes-to-clothes).", Required = false, DefaultValue = "all")]
            public string pairFilter { get; set; }

            [ToolParameter("Spot category for audit/last_report: 'external' (default), 'unsure', 'internal', 'contacts', or 'all'.", Required = false, DefaultValue = "external")]
            public string category { get; set; }

            [ToolParameter("Optional garment name/path substring filter for last_report/audit.", Required = false)]
            public string garment { get; set; }

            [ToolParameter("Site ID (1-based) for spot_detail, capture_spot, focus_spot, blender_script, mute, or unmute.", Required = false)]
            public int? site { get; set; }

            [ToolParameter("Mute scope for 'mute' action: 'spot' (default), 'pair', 'cloth_pair', 'bone', or 'garment'.", Required = false, DefaultValue = "spot")]
            public string scope { get; set; }

            [ToolParameter("Substring filter for 'coverage' action.", Required = false)]
            public string filter { get; set; }

            [ToolParameter("Optional output PNG file path for 'capture_spot' (defaults to system temp directory).", Required = false)]
            public string outputPath { get; set; }

            [ToolParameter("Use Extended 22-pose suite (true, default) or Core 7-pose suite (false).", Required = false, DefaultValue = "true")]
            public bool? extended { get; set; }

            [ToolParameter("Sweep avatar expression menu toggles/sliders (default true).", Required = false, DefaultValue = "true")]
            public bool? sweepMenu { get; set; }

            [ToolParameter("Also check clothing-to-clothing clipping pairs (default false).", Required = false, DefaultValue = "false")]
            public bool? checkClothingToClothing { get; set; }

            [ToolParameter("Also warn on near-miss / Z-fighting clearances (default false).", Required = false, DefaultValue = "false")]
            public bool? checkNearMiss { get; set; }

            [ToolParameter("Include 'Unsure' spots alongside External spots in audit/last_report (default false).", Required = false, DefaultValue = "false")]
            public bool? includeUncertain { get; set; }

            [ToolParameter("Include full raw coverage lines in audit/last_report (default false; use coverageHighlights or action='coverage' to stay compact).", Required = false, DefaultValue = "false")]
            public bool? includeCoverage { get; set; }

            [ToolParameter("Respect saved per-avatar mute rules & exclusions (default true).", Required = false, DefaultValue = "true")]
            public bool? respectSavedRules { get; set; }

            [ToolParameter("Export interactive HTML report on audit (default false).", Required = false, DefaultValue = "false")]
            public bool? exportHtml { get; set; }

            [ToolParameter("Open exported HTML report in browser for export_html (default false).", Required = false, DefaultValue = "false")]
            public bool? openBrowser { get; set; }

            [ToolParameter("Focus Scene View after Play Mode audit finishes (default false).", Required = false, DefaultValue = "false")]
            public bool? focusScene { get; set; }

            [ToolParameter("Use High-Contrast preview material for focus_spot (default false).", Required = false, DefaultValue = "false")]
            public bool? highContrast { get; set; }

            [ToolParameter("Use X-Ray preview material for focus_spot (default false).", Required = false, DefaultValue = "false")]
            public bool? xray { get; set; }

            [ToolParameter("Render side-by-side Real | High-Contrast split PNG for capture_spot (default true).", Required = false, DefaultValue = "true")]
            public bool? highContrastSplit { get; set; }

            [ToolParameter("Minimum penetration depth threshold in millimeters (default 0.15).", Required = false, DefaultValue = "0.15")]
            public float? minDepthMm { get; set; }

            [ToolParameter("Maximum number of spots returned in audit/last_report (default 50).", Required = false, DefaultValue = "50")]
            public int? maxSpots { get; set; }

            [ToolParameter("Maximum lines returned for 'coverage' action (default 100).", Required = false, DefaultValue = "100")]
            public int? maxLines { get; set; }

            [ToolParameter("Maximum menu states to sweep in Play Mode (default 200).", Required = false, DefaultValue = "200")]
            public int? maxMenuStates { get; set; }

            [ToolParameter("Frames to wait for avatar settle in Play Mode (default 60).", Required = false, DefaultValue = "60")]
            public int? waitFrames { get; set; }

            [ToolParameter("Output PNG width in pixels for capture_spot (default 1024).", Required = false, DefaultValue = "1024")]
            public int? width { get; set; }

            [ToolParameter("Output PNG height in pixels for capture_spot (default 512).", Required = false, DefaultValue = "512")]
            public int? height { get; set; }
        }

        static string ToCamelCase(string key)
        {
            if (string.IsNullOrEmpty(key) || key.IndexOf('_') < 0) return key;
            var sb = new StringBuilder(key.Length);
            bool upperNext = false;
            for (int i = 0; i < key.Length; i++)
            {
                char c = key[i];
                if (c == '_') { upperNext = sb.Length > 0; continue; }
                sb.Append(upperNext ? char.ToUpperInvariant(c) : c);
                upperNext = false;
            }
            return sb.ToString();
        }

        public static object HandleCommand(JObject @params)
        {
            if (@params == null)
                return new ErrorResponse("Parameters cannot be null. Provide {\"action\":\"list_avatars\"} or another supported action.");

            try
            {
                // Normalize snake_case parameter names to camelCase so any MCP client casing convention works seamlessly
                var normalized = new JObject();
                foreach (var prop in @params.Properties())
                    normalized[ToCamelCase(prop.Name)] = prop.Value;

                string rawJson = CrossingApi.ExecuteJson(normalized.ToString(Formatting.None));
                if (string.IsNullOrEmpty(rawJson))
                    return new ErrorResponse("CrossingApi returned an empty response.");

                var parsed = JObject.Parse(rawJson);
                bool hasOk = parsed.TryGetValue("ok", StringComparison.OrdinalIgnoreCase, out var okTok);
                if (hasOk && okTok.Type == JTokenType.Boolean && !okTok.Value<bool>())
                {
                    string err = parsed["error"]?.ToString() ?? parsed["detail"]?.ToString() ?? "Clipping utility action failed.";
                    return new ErrorResponse(err, parsed);
                }

                string act = normalized["action"]?.ToString() ?? "clipping_utility";
                return new SuccessResponse($"clipping_utility:{act} succeeded", parsed);
            }
            catch (Exception ex)
            {
                return new ErrorResponse($"clipping_utility error: {ex.GetBaseException().Message}");
            }
        }
    }
}
