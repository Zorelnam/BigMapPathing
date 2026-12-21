using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.12 GUI: Text.CalcSize / Text.CalcHeight strip rich-text tags (a new string each
/// time) and run the font's text layout on every call, and the UI asks for the same labels' sizes
/// every frame. Results are remembered per (font style, font size, word wrap, text, width).
/// Measuring the same text with the same style always gives the same size, so nothing on screen changes.
/// </summary>
public static class TextCache
{
    private readonly struct Key : IEquatable<Key>
    {
        private readonly GUIStyle style; private readonly Font? font; private readonly int size; private readonly bool wrap;
        private readonly string text; private readonly float width;
        public Key(GUIStyle style, string text, float width)
        {
            this.style = style; font = style.font; size = style.fontSize; wrap = style.wordWrap; this.text = text; this.width = width;
        }
        public bool Equals(Key o) => ReferenceEquals(style, o.style) && ReferenceEquals(font, o.font) && size == o.size && wrap == o.wrap && width == o.width && string.Equals(text, o.text);
        public override bool Equals(object? o) => o is Key k && Equals(k);
        public override int GetHashCode() => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(style), size, wrap, width, text);
    }

    private const int MaxEntries = 40000;
    private static readonly Dictionary<Key, Vector2> sizes = new();
    private static readonly Dictionary<Key, float> heights = new();
    public static long Hits, Misses;

    public static void Apply(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(Text), nameof(Text.CalcSize), new[] { typeof(string) }),
            prefix: new HarmonyMethod(typeof(TextCache), nameof(CalcSize_Prefix)),
            postfix: new HarmonyMethod(typeof(TextCache), nameof(CalcSize_Postfix)));
        h.Patch(AccessTools.Method(typeof(Text), nameof(Text.CalcHeight), new[] { typeof(string), typeof(float) }),
            prefix: new HarmonyMethod(typeof(TextCache), nameof(CalcHeight_Prefix)),
            postfix: new HarmonyMethod(typeof(TextCache), nameof(CalcHeight_Postfix)));
    }

    public static bool CalcSize_Prefix(string text, ref Vector2 __result, out bool __state, bool __runOriginal)
    {
        __state = false;
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.guiTextCache || !SelfChecks.Text.Active || Verify.Vanilla || text == null) return true;
        try
        {
            if (sizes.TryGetValue(new Key(Text.CurFontStyle, text, -1f), out __result))
            {
                Hits++;
                if (Verify.Sample()) VerifySize(text, __result); // v1.0.25 (audit E9 and an IL scan of every method): a lambda capturing a parameter makes the compiler allocate its closure at the method's start, i.e. on every call; the check is in its own method
                return false;
            }
            __state = true; Misses++;
            return true;
        }
        catch (System.Exception e) { __state = false; return SelfChecks.Text.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void VerifySize(string text, Vector2 fast)
    {
        Vector2 vanilla = Verify.AsVanilla(() => Text.CalcSize(text));
        if (Math.Abs(fast.x - vanilla.x) > 0.5f || Math.Abs(fast.y - vanilla.y) > 0.5f) Verify.Bad("text size cache", $"'{Short(text)}': fast {fast}, vanilla {vanilla}");
        else Verify.Ok("text size cache");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void VerifyHeight(string text, float width, float fast)
    {
        float vanilla = Verify.AsVanilla(() => Text.CalcHeight(text, width));
        if (Math.Abs(fast - vanilla) > 0.5f) Verify.Bad("text height cache", $"'{Short(text)}' width {width}: fast {fast}, vanilla {vanilla}");
        else Verify.Ok("text height cache");
    }

    public static void CalcSize_Postfix(string text, Vector2 __result, bool __state)
    {
        if (!__state) return;
        if (sizes.Count >= MaxEntries) sizes.Clear();
        sizes[new Key(Text.CurFontStyle, text, -1f)] = __result;
    }

    public static bool CalcHeight_Prefix(string text, float width, ref float __result, out bool __state, bool __runOriginal)
    {
        __state = false;
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.guiTextCache || !SelfChecks.Text.Active || Verify.Vanilla || text == null) return true;
        try
        {
            if (heights.TryGetValue(new Key(Text.CurFontStyle, text, width), out __result))
            {
                Hits++;
                if (Verify.Sample()) VerifyHeight(text, width, __result);
                return false;
            }
            __state = true; Misses++;
            return true;
        }
        catch (System.Exception e) { __state = false; return SelfChecks.Text.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static void CalcHeight_Postfix(string text, float width, float __result, bool __state)
    {
        if (!__state) return;
        if (heights.Count >= MaxEntries) heights.Clear();
        heights[new Key(Text.CurFontStyle, text, width)] = __result;
    }

    public static void Clear() { sizes.Clear(); heights.Clear(); }

    private static string Short(string s) => s.Length <= 40 ? s : s.Substring(0, 40) + "...";
}
