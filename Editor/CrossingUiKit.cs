using System;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace VRChatTools.Crossings
{
    /// <summary>
    /// Pure C# UI Toolkit design system for the unified Avatar Clipping Utility workbench.
    /// Zero external .uss/.uxml asset dependencies so both .unitypackage and UPM installs work identically.
    /// </summary>
    internal static class CrossingUiKit
    {
        internal enum Tone { Neutral, Accent, Success, Major, Visible, Shallow, Warning }
        internal enum BtnVariant { Primary, Secondary, Subtle, Danger }

        const string LightModePrefKey = "VRChatTools.Crossings.Insp.v2.LightMode";
        static bool? lightModeCached;
        internal static bool IsLightMode
        {
            get
            {
                if (!lightModeCached.HasValue) lightModeCached = EditorPrefs.GetBool(LightModePrefKey, false);
                return lightModeCached.Value;
            }
            set
            {
                lightModeCached = value;
                EditorPrefs.SetBool(LightModePrefKey, value);
            }
        }

        // Dynamic palette (Dark default; Light mode for heathens — >= 4.5:1 text contrast in both)
        internal static Color CanvasBg      => IsLightMode ? Hex(0xECEFF3) : Hex(0x1B1E23);
        internal static Color HeaderBg      => IsLightMode ? Hex(0xE2E6EC) : Hex(0x16191D);
        internal static Color SurfaceBg     => IsLightMode ? Hex(0xF8F9FB) : Hex(0x242830);
        internal static Color SurfaceHover  => IsLightMode ? Hex(0xEDF1F6) : Hex(0x2B313C);
        internal static Color TrackBg       => IsLightMode ? Hex(0xDCE1E9) : Hex(0x15181C);
        internal static Color Border        => IsLightMode ? Hex(0xCDD5E0) : Hex(0x323946);
        internal static Color BorderHover   => IsLightMode ? Hex(0xAEB9C8) : Hex(0x454F61);
        internal static Color DividerCol    => IsLightMode ? Hex(0xD7DEE8) : Hex(0x2B313C);

        internal static Color TextPrimary   => IsLightMode ? Hex(0x171C24) : Hex(0xEDF1F7);
        internal static Color TextSecondary => IsLightMode ? Hex(0x4A5568) : Hex(0x9BA6B6);
        internal static Color TextDim       => IsLightMode ? Hex(0x6B778C) : Hex(0x737F91);

        internal static Color Accent        => IsLightMode ? Hex(0x128270) : Hex(0x1F9E89);
        internal static Color AccentHover   => IsLightMode ? Hex(0x169682) : Hex(0x25B59D);
        internal static Color AccentActive  => IsLightMode ? Hex(0x0E6B5C) : Hex(0x18806E);
        internal static Color AccentText    => IsLightMode ? Hex(0x0D6B5B) : Hex(0x63E2CB);

        internal static Color MajorCol      => IsLightMode ? Hex(0xA81E1E) : Hex(0xFF8585);
        internal static Color VisibleCol    => IsLightMode ? Hex(0x8F5404) : Hex(0xF7C668);
        internal static Color ShallowCol    => IsLightMode ? Hex(0x9E3E0B) : Hex(0xF5A46C);
        internal static Color SuccessCol    => IsLightMode ? Hex(0x116B47) : Hex(0x5CE0B2);

        static Color Hex(int rgb, float a = 1f) =>
            new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a);

        internal static void GetToneColors(Tone tone, out Color bg, out Color border, out Color fg)
        {
            if (IsLightMode)
            {
                switch (tone)
                {
                    case Tone.Accent:
                        bg = new Color(0.07f, 0.51f, 0.44f, 0.12f);
                        border = new Color(0.07f, 0.51f, 0.44f, 0.38f);
                        fg = Hex(0x0B6657);
                        return;
                    case Tone.Success:
                        bg = new Color(0.08f, 0.50f, 0.34f, 0.12f);
                        border = new Color(0.08f, 0.50f, 0.34f, 0.38f);
                        fg = SuccessCol;
                        return;
                    case Tone.Major:
                        bg = new Color(0.77f, 0.17f, 0.17f, 0.11f);
                        border = new Color(0.77f, 0.17f, 0.17f, 0.38f);
                        fg = MajorCol;
                        return;
                    case Tone.Visible:
                    case Tone.Warning:
                        bg = new Color(0.71f, 0.44f, 0.05f, 0.12f);
                        border = new Color(0.71f, 0.44f, 0.05f, 0.40f);
                        fg = VisibleCol;
                        return;
                    case Tone.Shallow:
                        bg = new Color(0.76f, 0.32f, 0.09f, 0.11f);
                        border = new Color(0.76f, 0.32f, 0.09f, 0.38f);
                        fg = ShallowCol;
                        return;
                    default:
                        bg = new Color(0.29f, 0.34f, 0.41f, 0.09f);
                        border = new Color(0.29f, 0.34f, 0.41f, 0.25f);
                        fg = Hex(0x3B4554);
                        return;
                }
            }
            switch (tone)
            {
                case Tone.Accent:
                    bg = new Color(0.12f, 0.62f, 0.54f, 0.16f);
                    border = new Color(0.12f, 0.62f, 0.54f, 0.45f);
                    fg = AccentText;
                    return;
                case Tone.Success:
                    bg = new Color(0.18f, 0.72f, 0.54f, 0.16f);
                    border = new Color(0.18f, 0.72f, 0.54f, 0.45f);
                    fg = SuccessCol;
                    return;
                case Tone.Major:
                    bg = new Color(0.86f, 0.28f, 0.28f, 0.16f);
                    border = new Color(0.86f, 0.28f, 0.28f, 0.46f);
                    fg = MajorCol;
                    return;
                case Tone.Visible:
                case Tone.Warning:
                    bg = new Color(0.91f, 0.66f, 0.22f, 0.16f);
                    border = new Color(0.91f, 0.66f, 0.22f, 0.46f);
                    fg = VisibleCol;
                    return;
                case Tone.Shallow:
                    bg = new Color(0.91f, 0.50f, 0.24f, 0.15f);
                    border = new Color(0.91f, 0.50f, 0.24f, 0.42f);
                    fg = ShallowCol;
                    return;
                default:
                    bg = new Color(0.58f, 0.64f, 0.72f, 0.12f);
                    border = new Color(0.58f, 0.64f, 0.72f, 0.28f);
                    fg = Hex(0xC6CFDB);
                    return;
            }
        }

        internal static Tone SeverityTone(float depthMm) =>
            depthMm >= 2.0f ? Tone.Major : (depthMm >= 0.5f ? Tone.Visible : (depthMm > 0f ? Tone.Shallow : Tone.Neutral));

        internal static string SeverityLabel(float depthMm) =>
            depthMm >= 2.0f ? FormattableString.Invariant($"Major · {depthMm:F1} mm")
            : (depthMm >= 0.5f ? FormattableString.Invariant($"Medium · {depthMm:F1} mm")
            : (depthMm > 0f ? FormattableString.Invariant($"Small · {depthMm:F2} mm") : "Grazing"));

        internal static void SetBorder(IStyle s, float width, Color color)
        {
            s.borderTopWidth = s.borderBottomWidth = s.borderLeftWidth = s.borderRightWidth = width;
            s.borderTopColor = s.borderBottomColor = s.borderLeftColor = s.borderRightColor = color;
        }

        internal static void SetRadius(IStyle s, float r)
        {
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = r;
        }

        internal static void SetPadding(IStyle s, float v, float h)
        {
            s.paddingTop = s.paddingBottom = v;
            s.paddingLeft = s.paddingRight = h;
        }

        internal static void SetMargin(IStyle s, float top, float right, float bottom, float left)
        {
            s.marginTop = top;
            s.marginRight = right;
            s.marginBottom = bottom;
            s.marginLeft = left;
        }

        internal static void StyleCanvas(VisualElement el)
        {
            el.style.backgroundColor = CanvasBg;
            el.style.flexGrow = 1;
            el.style.flexDirection = FlexDirection.Column;
            el.style.color = TextPrimary;
        }

        internal static VisualElement Card(float padV = 12f, float padH = 14f, float marginBottom = 10f)
        {
            var v = new VisualElement();
            v.style.backgroundColor = SurfaceBg;
            SetBorder(v.style, 1f, Border);
            SetRadius(v.style, 6f);
            SetPadding(v.style, padV, padH);
            v.style.marginBottom = marginBottom;
            v.style.flexShrink = 0;
            return v;
        }

        internal static VisualElement Row(float gap = 6f, bool wrap = false, Align align = Align.Center)
        {
            var r = new VisualElement();
            r.style.flexDirection = FlexDirection.Row;
            r.style.alignItems = align;
            r.style.flexWrap = wrap ? Wrap.Wrap : Wrap.NoWrap;
            return r;
        }

        internal static VisualElement Col(float gap = 4f)
        {
            var c = new VisualElement();
            c.style.flexDirection = FlexDirection.Column;
            return c;
        }

        internal static VisualElement Divider(float marginV = 8f)
        {
            var d = new VisualElement();
            d.style.height = 1f;
            d.style.backgroundColor = DividerCol;
            d.style.marginTop = marginV;
            d.style.marginBottom = marginV;
            d.style.flexShrink = 0;
            return d;
        }

        internal static Label Heading(string text, float size = 14f, Color? color = null)
        {
            var l = new Label(text);
            l.style.fontSize = size;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.color = color ?? TextPrimary;
            l.style.whiteSpace = WhiteSpace.Normal;
            SetMargin(l.style, 0, 0, 0, 0);
            SetPadding(l.style, 0, 0);
            return l;
        }

        internal static Label Body(string text, float size = 12f, Color? color = null, bool bold = false)
        {
            var l = new Label(text);
            l.style.fontSize = size;
            l.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            l.style.color = color ?? TextPrimary;
            l.style.whiteSpace = WhiteSpace.Normal;
            SetMargin(l.style, 0, 0, 0, 0);
            SetPadding(l.style, 0, 0);
            return l;
        }

        internal static Label Subtle(string text, float size = 11f) => Body(text, size, TextSecondary, false);

        internal static Label Pill(string text, Tone tone, string tooltip = null)
        {
            GetToneColors(tone, out var bg, out var border, out var fg);
            var l = new Label(text);
            l.tooltip = tooltip ?? "";
            l.style.fontSize = 10.5f;
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.color = fg;
            l.style.backgroundColor = bg;
            SetBorder(l.style, 1f, border);
            SetRadius(l.style, 4f);
            SetPadding(l.style, 2f, 7f);
            l.style.flexShrink = 0;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            return l;
        }

        internal static VisualElement StepHeader(int stepNumber, string title, string subtitle, bool complete, bool active)
        {
            var row = Row(8f, false, Align.Center);
            row.style.marginBottom = 8f;

            var badge = new Label(complete ? "✓" : stepNumber.ToString());
            badge.style.width = 22f;
            badge.style.height = 22f;
            badge.style.fontSize = complete ? 12f : 11f;
            badge.style.unityFontStyleAndWeight = FontStyle.Bold;
            badge.style.unityTextAlign = TextAnchor.MiddleCenter;
            badge.style.flexShrink = 0;
            badge.style.marginRight = 8f;
            SetRadius(badge.style, 11f);
            if (complete)
            {
                GetToneColors(Tone.Success, out var bg, out var bd, out var fg);
                badge.style.backgroundColor = bg;
                SetBorder(badge.style, 1f, bd);
                badge.style.color = fg;
            }
            else if (active)
            {
                badge.style.backgroundColor = Accent;
                SetBorder(badge.style, 1f, AccentHover);
                badge.style.color = Color.white;
            }
            else
            {
                badge.style.backgroundColor = TrackBg;
                SetBorder(badge.style, 1f, Border);
                badge.style.color = TextSecondary;
            }
            row.Add(badge);

            var txt = Col();
            txt.style.flexGrow = 1;
            txt.style.flexShrink = 1;
            txt.Add(Heading(title, 13f));
            if (!string.IsNullOrEmpty(subtitle))
            {
                var sub = Subtle(subtitle, 11f);
                sub.style.marginTop = 1f;
                txt.Add(sub);
            }
            row.Add(txt);
            return row;
        }

        internal static Button Btn(string text, Action onClick, BtnVariant variant = BtnVariant.Secondary, string tooltip = null, float height = 28f, float fontSize = 12f)
        {
            var b = new Button(onClick) { text = text, tooltip = tooltip ?? "" };
            b.style.height = height;
            b.style.fontSize = fontSize;
            b.style.unityFontStyleAndWeight = variant == BtnVariant.Primary ? FontStyle.Bold : FontStyle.Normal;
            SetRadius(b.style, 5f);
            SetPadding(b.style, 0f, 10f);
            SetMargin(b.style, 0, 0, 0, 0);
            b.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.style.whiteSpace = WhiteSpace.NoWrap;

            Color bg, hoverBg, activeBg, border, fg;
            switch (variant)
            {
                case BtnVariant.Primary:
                    bg = Accent; hoverBg = AccentHover; activeBg = AccentActive;
                    border = AccentHover; fg = Color.white;
                    break;
                case BtnVariant.Danger:
                    GetToneColors(Tone.Major, out bg, out border, out fg);
                    hoverBg = new Color(0.86f, 0.28f, 0.28f, 0.26f);
                    activeBg = new Color(0.86f, 0.28f, 0.28f, 0.34f);
                    break;
                case BtnVariant.Subtle:
                    bg = Color.clear;
                    hoverBg = IsLightMode ? new Color(0f, 0f, 0f, 0.06f) : new Color(1f, 1f, 1f, 0.06f);
                    activeBg = IsLightMode ? new Color(0f, 0f, 0f, 0.11f) : new Color(1f, 1f, 1f, 0.11f);
                    border = Color.clear; fg = TextSecondary;
                    break;
                default:
                    bg = IsLightMode ? Hex(0xFFFFFF) : Hex(0x2D333E);
                    hoverBg = IsLightMode ? Hex(0xF1F4F8) : Hex(0x373F4D);
                    activeBg = IsLightMode ? Hex(0xE3E8F0) : Hex(0x242933);
                    border = IsLightMode ? Hex(0xC2CBD8) : Hex(0x3F4858);
                    fg = TextPrimary;
                    break;
            }

            b.style.backgroundColor = bg;
            b.style.color = fg;
            SetBorder(b.style, 1f, border);

            b.RegisterCallback<PointerEnterEvent>(_ => { if (b.enabledInHierarchy) b.style.backgroundColor = hoverBg; });
            b.RegisterCallback<PointerLeaveEvent>(_ => { b.style.backgroundColor = bg; });
            b.RegisterCallback<PointerDownEvent>(_ => { if (b.enabledInHierarchy) b.style.backgroundColor = activeBg; });
            b.RegisterCallback<PointerUpEvent>(_ => { if (b.enabledInHierarchy) b.style.backgroundColor = hoverBg; });
            return b;
        }

        internal static VisualElement Segmented(string[] labels, string[] tooltips, int selectedIndex, Action<int> onSelect, float height = 28f, bool accentActive = false)
        {
            var track = new VisualElement();
            track.style.flexDirection = FlexDirection.Row;
            track.style.backgroundColor = TrackBg;
            SetBorder(track.style, 1f, accentActive ? BorderHover : Border);
            SetRadius(track.style, 6f);
            SetPadding(track.style, 2f, 2f);
            track.style.flexShrink = 0;

            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                bool active = idx == selectedIndex;
                var seg = new Button(() => onSelect?.Invoke(idx))
                {
                    text = labels[i],
                    tooltip = (tooltips != null && i < tooltips.Length) ? (tooltips[i] ?? "") : ""
                };
                seg.style.flexGrow = 1;
                seg.style.flexBasis = 0;
                seg.style.minWidth = 0f;
                seg.style.height = height - 6f;
                seg.style.fontSize = accentActive ? 11.5f : 11.5f;
                seg.style.unityFontStyleAndWeight = active ? FontStyle.Bold : FontStyle.Normal;
                SetRadius(seg.style, 4f);
                SetPadding(seg.style, 0f, 6f);
                SetMargin(seg.style, 0, i < labels.Length - 1 ? 2f : 0f, 0, 0);
                if (active && accentActive)
                {
                    seg.style.backgroundColor = Accent;
                    seg.style.color = Color.white;
                    SetBorder(seg.style, 1f, AccentHover);
                }
                else
                {
                    seg.style.backgroundColor = active ? (IsLightMode ? Hex(0xFFFFFF) : Hex(0x2F3643)) : Color.clear;
                    seg.style.color = active ? TextPrimary : TextSecondary;
                    SetBorder(seg.style, 1f, active ? (IsLightMode ? Hex(0xBAC5D4) : Hex(0x465164)) : Color.clear);
                }

                if (!active)
                {
                    Color hov = IsLightMode ? new Color(0f, 0f, 0f, 0.05f) : new Color(1f, 1f, 1f, 0.05f);
                    seg.RegisterCallback<PointerEnterEvent>(_ => seg.style.backgroundColor = hov);
                    seg.RegisterCallback<PointerLeaveEvent>(_ => seg.style.backgroundColor = Color.clear);
                }
                track.Add(seg);
            }
            return track;
        }

        internal static VisualElement Banner(string text, Tone tone, string actionLabel = null, Action onAction = null)
        {
            GetToneColors(tone, out var bg, out var border, out var fg);
            var box = Row(8f, true, Align.Center);
            box.style.backgroundColor = bg;
            SetBorder(box.style, 1f, border);
            SetRadius(box.style, 5f);
            SetPadding(box.style, 7f, 10f);
            box.style.marginBottom = 8f;
            box.style.flexShrink = 0;

            var lbl = Body(text, 11.5f, fg, false);
            lbl.style.flexGrow = 1;
            lbl.style.flexShrink = 1;
            box.Add(lbl);

            if (!string.IsNullOrEmpty(actionLabel) && onAction != null)
            {
                var btn = Btn(actionLabel, onAction, BtnVariant.Secondary, actionLabel, 24f, 11f);
                btn.style.marginLeft = 8f;
                btn.style.flexShrink = 0;
                box.Add(btn);
            }
            return box;
        }

        internal static VisualElement ProgressBar(float fraction, float height = 4f)
        {
            var track = new VisualElement();
            track.style.height = height;
            track.style.backgroundColor = TrackBg;
            SetRadius(track.style, height * 0.5f);
            track.style.overflow = Overflow.Hidden;
            track.style.flexShrink = 0;

            var fill = new VisualElement();
            fill.style.height = Length.Percent(100f);
            fill.style.width = Length.Percent(Mathf.Clamp01(fraction) * 100f);
            fill.style.backgroundColor = Accent;
            track.Add(fill);
            return track;
        }

        internal static VisualElement Disclosure(string title, bool expanded, Action<bool> onToggle, out VisualElement contentHost, string badgeText = null, bool inline = false)
        {
            var wrap = Col();
            if (inline)
            {
                wrap.style.borderTopWidth = 1f;
                wrap.style.borderTopColor = DividerCol;
                wrap.style.marginTop = 8f;
                wrap.style.paddingTop = 4f;
            }
            else
            {
                wrap.style.backgroundColor = SurfaceBg;
                SetBorder(wrap.style, 1f, Border);
                SetRadius(wrap.style, 6f);
                wrap.style.marginBottom = 8f;
            }
            wrap.style.flexShrink = 0;

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            SetPadding(header.style, inline ? 5f : 8f, inline ? 2f : 12f);

            var arrow = Body(expanded ? "▾" : "▸", 11f, TextSecondary, true);
            arrow.style.width = 14f;
            header.Add(arrow);

            var lbl = Body(title, 12f, TextPrimary, true);
            lbl.style.flexGrow = 1;
            header.Add(lbl);

            if (!string.IsNullOrEmpty(badgeText))
                header.Add(Pill(badgeText, Tone.Neutral));

            header.RegisterCallback<PointerEnterEvent>(_ => header.style.backgroundColor = SurfaceHover);
            header.RegisterCallback<PointerLeaveEvent>(_ => header.style.backgroundColor = Color.clear);
            header.RegisterCallback<ClickEvent>(_ => onToggle?.Invoke(!expanded));
            wrap.Add(header);

            contentHost = Col();
            if (expanded)
            {
                SetPadding(contentHost.style, 4f, inline ? 4f : 12f);
                contentHost.style.paddingBottom = inline ? 4f : 10f;
                if (!inline)
                {
                    contentHost.style.borderTopWidth = 1f;
                    contentHost.style.borderTopColor = DividerCol;
                }
                wrap.Add(contentHost);
            }
            return wrap;
        }

        internal static VisualElement LabeledRow(string label, VisualElement control, float labelWidth = 110f, string tooltip = null)
        {
            var row = Row(6f, false, Align.Center);
            row.style.marginBottom = 6f;
            if (!string.IsNullOrEmpty(tooltip)) row.tooltip = tooltip;
            var lbl = Body(label, 11.5f, TextSecondary, false);
            lbl.tooltip = tooltip ?? "";
            lbl.style.width = labelWidth;
            lbl.style.flexShrink = 0;
            row.Add(lbl);
            control.style.flexGrow = 1;
            control.style.flexShrink = 1;
            row.Add(control);
            return row;
        }

        internal static void StyleField(VisualElement field)
        {
            if (field == null) return;
            field.style.color = TextPrimary;
            if (!IsLightMode)
            {
                if (field is TextField)
                {
                    var tfIn = field.Q(className: "unity-base-field__input");
                    if (tfIn != null)
                    {
                        tfIn.style.backgroundColor = TrackBg;
                        tfIn.style.color = TextPrimary;
                        SetBorder(tfIn.style, 1f, Border);
                        SetRadius(tfIn.style, 4f);
                    }
                }
                return;
            }
            foreach (var lbl in field.Query<Label>().Build())
                lbl.style.color = TextPrimary;
            var input = field.Q(className: "unity-base-field__input");
            if (input != null)
            {
                input.style.backgroundColor = Hex(0xFFFFFF);
                input.style.color = TextPrimary;
                SetBorder(input.style, 1f, Hex(0xC2CBD8));
                SetRadius(input.style, 4f);
            }
            var popInput = field.Q(className: "unity-base-popup-field__input");
            if (popInput != null)
            {
                popInput.style.backgroundColor = Hex(0xFFFFFF);
                popInput.style.color = TextPrimary;
                SetBorder(popInput.style, 1f, Hex(0xC2CBD8));
                SetRadius(popInput.style, 4f);
            }
            var txtEl = field.Q<TextElement>(className: "unity-text-element");
            if (txtEl != null) txtEl.style.color = TextPrimary;
        }

        internal static Toggle Check(string label, bool value, Action<bool> onChange, string tooltip = null)
        {
            var t = new Toggle { value = value, text = label, tooltip = tooltip ?? "" };
            t.style.marginTop = 2f;
            t.style.marginBottom = 2f;
            t.style.color = TextPrimary;
            t.style.fontSize = 11.5f;
            t.style.flexShrink = 1f;
            t.style.minWidth = 0f;
            foreach (var txtLbl in t.Query<Label>().Build())
            {
                txtLbl.style.whiteSpace = WhiteSpace.Normal;
                txtLbl.style.flexShrink = 1f;
                txtLbl.style.color = TextPrimary;
            }
            if (IsLightMode)
            {
                var chk = t.Q(className: "unity-toggle__checkmark");
                if (chk != null)
                {
                    chk.style.backgroundColor = Hex(0xFFFFFF);
                    SetBorder(chk.style, 1f, Hex(0x9AA6B8));
                }
            }
            t.RegisterValueChangedCallback(ev => onChange?.Invoke(ev.newValue));
            return t;
        }

        internal static ObjectField ObjField<T>(T value, bool allowSceneObjects, Action<T> onChange, string tooltip = null) where T : UnityEngine.Object
        {
            var f = new ObjectField { objectType = typeof(T), allowSceneObjects = allowSceneObjects, value = value, tooltip = tooltip ?? "" };
            SetMargin(f.style, 0, 0, 0, 0);
            f.style.flexGrow = 1f;
            f.style.flexShrink = 1f;
            f.style.minWidth = 0f;
            StyleField(f);
            f.RegisterValueChangedCallback(ev => onChange?.Invoke(ev.newValue as T));
            return f;
        }

        internal static ScrollView Scroller()
        {
            var sv = new ScrollView(ScrollViewMode.Vertical);
            sv.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            sv.style.flexGrow = 1f;
            sv.style.flexShrink = 1f;
            sv.contentContainer.style.width = Length.Percent(100f);
            sv.contentContainer.style.maxWidth = Length.Percent(100f);
            sv.contentContainer.style.flexShrink = 0f;
            return sv;
        }

        // Fast, reliable UI Toolkit tooltip overlay (replaces Unity 2022.3's slow/flaky native tooltip timer
        // where nested Labels/Buttons swallow TooltipEvent or reset the ~1s delay on 1px mouse movement).
        internal sealed class TooltipHost
        {
            readonly VisualElement root;
            readonly VisualElement box;
            readonly Label text;
            readonly ConditionalWeakTable<VisualElement, string> tips = new ConditionalWeakTable<VisualElement, string>();
            VisualElement activeTarget;
            IVisualElementScheduledItem pending;
            Vector2 lastLocalPos;
            double lastVisibleTime;

            internal TooltipHost(VisualElement root)
            {
                this.root = root;
                box = new VisualElement { pickingMode = PickingMode.Ignore };
                box.style.position = Position.Absolute;
                box.style.maxWidth = 310f;
                box.style.display = DisplayStyle.None;
                SetRadius(box.style, 5f);
                SetPadding(box.style, 6f, 9f);

                text = new Label { pickingMode = PickingMode.Ignore };
                text.style.fontSize = 11.5f;
                text.style.whiteSpace = WhiteSpace.Normal;
                SetMargin(text.style, 0, 0, 0, 0);
                SetPadding(text.style, 0, 0);
                box.Add(text);
                ApplyTheme();

                box.RegisterCallback<GeometryChangedEvent>(_ =>
                {
                    if (box.style.display == DisplayStyle.Flex) PlaceNear(lastLocalPos);
                });
                root.Add(box);

                // Belt-and-suspenders: suppress Unity's native TooltipEvent even before a harvest pass
                root.RegisterCallback<TooltipEvent>(ev =>
                {
                    ev.tooltip = "";
                    ev.StopImmediatePropagation();
                }, TrickleDown.TrickleDown);

                root.RegisterCallback<PointerMoveEvent>(OnPointerMove, TrickleDown.TrickleDown);
                root.RegisterCallback<PointerDownEvent>(_ => Hide(), TrickleDown.TrickleDown);
                root.RegisterCallback<WheelEvent>(_ => Hide(), TrickleDown.TrickleDown);
                root.RegisterCallback<PointerLeaveEvent>(_ => Hide());
            }

            void ApplyTheme()
            {
                box.style.backgroundColor = IsLightMode ? Hex(0x1E2430, 0.97f) : Hex(0x101318, 0.97f);
                SetBorder(box.style, 1f, IsLightMode ? Hex(0x334155) : Hex(0x4C586D));
                text.style.color = Hex(0xF3F6FA);
            }

            internal void HideAndRefreshTheme()
            {
                Hide();
                ApplyTheme();
            }

            // Moves every VisualElement.tooltip in the tree into our weak table and clears the native
            // Unity tooltip property so Unity's OS/IMGUI tooltip popup can never appear or overlap.
            internal void HarvestNativeTooltips()
            {
                HarvestSubtree(root);
            }

            void HarvestSubtree(VisualElement el)
            {
                if (el == null || el == box) return;
                if (!string.IsNullOrEmpty(el.tooltip))
                {
                    tips.Remove(el);
                    tips.Add(el, el.tooltip);
                    el.tooltip = "";
                }
                int count = el.childCount;
                for (int i = 0; i < count; i++) HarvestSubtree(el[i]);
            }

            string GetTip(VisualElement el)
            {
                if (el == null) return null;
                if (!string.IsNullOrEmpty(el.tooltip))
                {
                    string moved = el.tooltip;
                    tips.Remove(el);
                    tips.Add(el, moved);
                    el.tooltip = "";
                    return moved;
                }
                return tips.TryGetValue(el, out string stored) ? stored : null;
            }

            VisualElement FindTooltipOwner(VisualElement leaf, out string tipText)
            {
                for (var cur = leaf; cur != null && cur != root; cur = cur.parent)
                {
                    string t = GetTip(cur);
                    if (!string.IsNullOrEmpty(t)) { tipText = t; return cur; }
                }
                tipText = null;
                return null;
            }

            void OnPointerMove(PointerMoveEvent ev)
            {
                var owner = FindTooltipOwner(ev.target as VisualElement, out string tipText);
                if (owner == null)
                {
                    Hide();
                    return;
                }
                lastLocalPos = root.WorldToLocal(ev.position);
                if (owner == activeTarget)
                {
                    if (box.style.display == DisplayStyle.Flex)
                    {
                        if (text.text != tipText) text.text = tipText;
                        PlaceNear(lastLocalPos);
                    }
                    return;
                }

                pending?.Pause();
                pending = null;
                activeTarget = owner;
                bool warm = (EditorApplication.timeSinceStartup - lastVisibleTime) < 0.45;
                if (box.style.display == DisplayStyle.Flex) box.style.display = DisplayStyle.None;
                long delayMs = warm ? 40 : 150;
                pending = root.schedule.Execute(() => ShowFor(owner)).StartingIn(delayMs);
            }

            void ShowFor(VisualElement owner)
            {
                pending = null;
                string tipText = GetTip(owner);
                if (owner == null || owner != activeTarget || owner.panel == null || string.IsNullOrEmpty(tipText))
                {
                    Hide();
                    return;
                }
                ApplyTheme();
                text.text = tipText;
                box.BringToFront();
                box.style.display = DisplayStyle.Flex;
                lastVisibleTime = EditorApplication.timeSinceStartup;
                PlaceNear(lastLocalPos);
            }

            void PlaceNear(Vector2 pos)
            {
                float rootW = root.layout.width;
                float rootH = root.layout.height;
                if (float.IsNaN(rootW) || rootW <= 0f) rootW = 480f;
                if (float.IsNaN(rootH) || rootH <= 0f) rootH = 480f;
                float w = box.layout.width;
                float h = box.layout.height;
                if (float.IsNaN(w) || w <= 0f) w = Mathf.Min(310f, Mathf.Max(120f, text.text.Length * 6.5f + 22f));
                if (float.IsNaN(h) || h <= 0f) h = 30f;

                float x = Mathf.Clamp(pos.x + 10f, 8f, Mathf.Max(8f, rootW - w - 8f));
                float y = pos.y + 18f;
                if (y + h > rootH - 8f) y = pos.y - h - 10f;
                y = Mathf.Clamp(y, 8f, Mathf.Max(8f, rootH - h - 8f));

                box.style.left = x;
                box.style.top = y;
            }

            internal void Hide()
            {
                pending?.Pause();
                pending = null;
                if (box.style.display == DisplayStyle.Flex)
                {
                    box.style.display = DisplayStyle.None;
                    lastVisibleTime = EditorApplication.timeSinceStartup;
                }
                activeTarget = null;
            }
        }

        internal static TooltipHost AttachTooltipHost(VisualElement root) => new TooltipHost(root);
    }
}
