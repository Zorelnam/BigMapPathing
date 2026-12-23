using System;
using System.Collections.Generic;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using HarmonyLib;
using RimWorldWaylith.Imgui;
using UnityEngine;
using UnityStubs.Gui;
using Waylith.Rendering;

namespace BigMapPathing;

/// <summary>
/// v1.0.60 (ADR-0098). A piece of the interface, kept as the triangles it was made of. The engine turns everything the interface draws into one list of
/// triangles per picture and copies that list for the render thread (ImGuiDrawSnapshot). While a piece is drawn (Begin, End) the places in the
/// list where it starts and stops are noted, and its share of the copy is kept. In a later picture Show notes the place where the piece would have
/// been drawn, nothing is drawn, and the kept triangles are put into the copy at that place: the same triangles, textures and order, so the same
/// picture, for the price of copying them. The textures are asked for in every picture, as drawing does, so the engine neither throws them away nor
/// moves them unseen; a texture that is gone, or letters that moved to another sheet, make Show say no, and the piece is drawn anew.
/// Everything here is on the main thread.
/// </summary>
public sealed class KeptUi
{
    private const int Letters = -1; // a command's texture: >= 0 one of ours, -1 the sheet of letters, <= -2 a draw with a material
    private struct Cmd { public float4 clip; public int from, count, texture; }
    private struct Drawn { public ImGuiMaterialDraw draw; public int texture; }
    private struct Used { public GpuTextureAllocation gpu; public string? path; public nint id; }
    private struct Mark { public KeptUi piece; public bool show; public int index, vertex, endIndex, endVertex; }

    private ImDrawVert[] vertices = Array.Empty<ImDrawVert>();
    private ushort[] indices = Array.Empty<ushort>();
    private Cmd[] commands = new Cmd[64];
    private Drawn[] materials = new Drawn[8];
    private Used[] textures = new Used[64]; // bugcheck: ok R8 the engine's texture handles, no game objects
    private int vertexCount, indexCount, commandCount, materialCount, textureCount;
    private nint sheet; // the texture the letters are on, 0 when the piece has none
    private float left, top, right, bottom;

    /// <summary>There is something to show. Not when nothing was drawn (a hidden bar), nor when it can't be kept (see Why).</summary>
    public bool Valid { get; private set; }
    public string Why = "nothing drawn yet";
    public int Triangles => indexCount / 3;

    // ---------------- the engine: plain memory reads, nothing is called but TryGetTexRef ----------------
    private static AccessTools.FieldRef<ImGuiGuiBackend, ImDrawListPtr>? listOf;
    private static AccessTools.FieldRef<ImGuiGuiBackend, UnityEngine.RenderTexture?>? targetOf;
    private static AccessTools.FieldRef<ImGuiGuiBackend, ImGuiHost>? hostOf;
    private static AccessTools.FieldRef<ImGuiHost, ImGuiIOPtr>? ioOf;
    public static readonly Guard Watch = Guard.ForErrors("Interface pieces kept as triangles");

    private static readonly List<Mark> marks = new();
    private static int markedIn = -1; // the picture the marks are for
    private static KeptUi? drawing;
    private static readonly Dictionary<nint, Used> drawnWith = new(); // bugcheck: ok R8 the engine's texture handles; cleared in every picture that keeps something

    public static void Apply(Harmony h)
    {
        listOf = AccessTools.FieldRefAccess<ImGuiGuiBackend, ImDrawListPtr>("drawList");
        targetOf = AccessTools.FieldRefAccess<ImGuiGuiBackend, UnityEngine.RenderTexture?>("drawTarget");
        hostOf = AccessTools.FieldRefAccess<ImGuiGuiBackend, ImGuiHost>("host");
        ioOf = AccessTools.FieldRefAccess<ImGuiHost, ImGuiIOPtr>("io");
        var copy = AccessTools.Method(typeof(ImGuiDrawSnapshot), nameof(ImGuiDrawSnapshot.CopyFrom), new[] { typeof(ImDrawDataPtr), typeof(IReadOnlyList<ImGuiMaterialDraw>) });
        var texture = AccessTools.Method(typeof(ImGuiVulkanRenderer), nameof(ImGuiVulkanRenderer.TryGetTexRef));
        CopyPins.Require("interface pieces kept as triangles", copy, AccessTools.Method(typeof(ImGuiDrawSnapshot), "Append"), texture);
        h.Patch(copy, postfix: new HarmonyMethod(typeof(KeptUi), nameof(Copied_Postfix)));
        h.Patch(texture, postfix: new HarmonyMethod(typeof(KeptUi), nameof(Texture_Postfix)));
    }

    private static ImGuiGuiBackend? Screen()
    {
        if (listOf == null || !Watch.Active || GuiBackend.Current is not ImGuiGuiBackend b || targetOf!(b) is not null) return null;
        if (markedIn != Time.frameCount) { markedIn = Time.frameCount; marks.Clear(); drawnWith.Clear(); drawing = null; } // a new picture; the last one may never have been finished
        return b;
    }

    private static nint Sheet(ImGuiGuiBackend b) => ioOf!(hostOf!(b)).Fonts.TexData.TexID.Value;

    /// <summary>What is drawn from here to End is this piece.</summary>
    public void Begin()
    {
        Valid = false;
        if (Screen() is not { } b || drawing != null) return;
        drawing = this;
        marks.Add(new Mark { piece = this, index = listOf!(b).IdxBuffer.Count, vertex = listOf(b).VtxBuffer.Count });
    }

    public void End()
    {
        if (!ReferenceEquals(drawing, this)) return;
        drawing = null;
        int i = marks.Count - 1;
        if (Screen() is not { } b || i < 0 || !ReferenceEquals(marks[i].piece, this)) { marks.Clear(); return; }
        var m = marks[i];
        m.endIndex = listOf!(b).IdxBuffer.Count; m.endVertex = listOf(b).VtxBuffer.Count;
        marks[i] = m;
    }

    /// <summary>Shows the piece here instead of drawing it. False: it can't be, draw it.</summary>
    public bool Show()
    {
        if (!Valid || Screen() is not { } b || drawing != null) return false;
        if (sheet != 0 && Sheet(b) != sheet) { Why = "the letters moved"; return false; }
        var renderer = hostOf!(b).Renderer;
        for (int i = 0; i < textureCount; i++)
        {
            ref var t = ref textures[i];
            if (!renderer.TryGetTexRef(t.gpu, t.path, out var now)) { Why = "a texture is gone"; Valid = false; return false; }
            t.id = now._TexID.Value;
        }
        marks.Add(new Mark { piece = this, show = true, index = listOf!(b).IdxBuffer.Count });
        return true;
    }

    /// <summary>The mouse is over the piece, or not further from it than this many pixels.</summary>
    public bool Under(Vector2 mouse, float margin)
    {
        if (!Valid || GuiBackend.Current is not { } b) return false;
        var p = b.GuiToDevicePoint(mouse);
        return p.x >= left - margin && p.x <= right + margin && p.y >= top - margin && p.y <= bottom + margin;
    }

    public static void Texture_Postfix(GpuTextureAllocation allocation, string? sourcePath, ImTextureRef texRef, bool __result)
    {
        if (drawing != null && __result) drawnWith[texRef._TexID.Value] = new Used { gpu = allocation, path = sourcePath };
    }

    /// <summary>The engine has copied the picture's triangles: keep the new pieces, put in the kept ones. Never throws: an error here would end the game.</summary>
    public static void Copied_Postfix(ImGuiDrawSnapshot __instance)
    {
        if (marks.Count == 0) return;
        try
        {
            if (markedIn != Time.frameCount) return;
            int own = __instance.IndexCount; // what lies behind was put in by us
            foreach (var m in marks) if (!m.show) m.piece.Keep(__instance, m);
            foreach (var m in marks) if (m.show) m.piece.Put(__instance, m.index, own);
        }
        catch (Exception e) { Watch.Failed(e); }
        finally { marks.Clear(); drawing = null; }
    }

    private void Keep(ImGuiDrawSnapshot s, Mark m)
    {
        vertexCount = m.endVertex - m.vertex; indexCount = commandCount = materialCount = textureCount = 0; sheet = 0;
        left = top = float.MaxValue; right = bottom = float.MinValue;
        if (m.endIndex <= m.index || vertexCount <= 0) { Why = "nothing drawn"; return; }
        if (vertexCount > ushort.MaxValue) { Why = "too much for one piece"; return; }
        if (vertices.Length < vertexCount) vertices = new ImDrawVert[vertexCount * 3 / 2];
        if (indices.Length < m.endIndex - m.index) indices = new ushort[(m.endIndex - m.index) * 3 / 2];
        Array.Copy(s.Vertices, m.vertex, vertices, 0, vertexCount);
        nint letters = GuiBackend.Current is ImGuiGuiBackend b ? Sheet(b) : 0;
        for (int c = 0; c < s.CommandCount; c++)
        {
            ref var cmd = ref s.Commands[c];
            int from = Math.Max(cmd.IdxOffset, m.index), to = Math.Min(cmd.IdxOffset + (int)cmd.ElemCount, m.endIndex);
            if (from >= to) continue;
            int texture;
            if (cmd.TexId < 0)
            {
                var draw = s.MaterialDraws[(int)-cmd.TexId - 1];
                int main = TextureOf(draw.FallbackTextureId, letters);
                if (main < 0) { Why = "a texture that can't be kept"; return; }
                if (materialCount == materials.Length) Array.Resize(ref materials, materialCount * 2);
                materials[materialCount] = new Drawn { draw = draw, texture = main };
                texture = -2 - materialCount++;
            }
            else if ((texture = TextureOf(cmd.TexId, letters)) < Letters) { Why = "a texture that can't be kept"; return; }
            if (commandCount == commands.Length) Array.Resize(ref commands, commandCount * 2);
            commands[commandCount++] = new Cmd { clip = cmd.ClipRect, from = indexCount, count = to - from, texture = texture };
            for (int i = from; i < to; i++)
            {
                int v = cmd.VtxOffset + s.Indices[i] - m.vertex;
                if ((uint)v >= (uint)vertexCount) { Why = "its triangles use others' corners"; return; }
                indices[indexCount++] = (ushort)v;
                ref var p = ref vertices[v].pos;
                float x = Math.Clamp(p.X, cmd.ClipRect.X, Math.Max(cmd.ClipRect.X, cmd.ClipRect.Z)), y = Math.Clamp(p.Y, cmd.ClipRect.Y, Math.Max(cmd.ClipRect.Y, cmd.ClipRect.W));
                if (x < left) left = x; if (x > right) right = x; if (y < top) top = y; if (y > bottom) bottom = y;
            }
        }
        Valid = true;
        Why = "";
    }

    // the piece's own number for a texture id of this picture; -1: the letters; -2: none we know
    private int TextureOf(nint id, nint letters)
    {
        for (int i = 0; i < textureCount; i++) if (textures[i].id == id) return i;
        if (drawnWith.TryGetValue(id, out var used))
        {
            if (textureCount == textures.Length) Array.Resize(ref textures, textureCount * 2);
            used.id = id;
            textures[textureCount] = used;
            return textureCount++;
        }
        if (id != letters || letters == 0) return -2;
        sheet = letters;
        return Letters;
    }

    // before the first of the picture's own commands that goes on behind `at`; a command that starts before it is cut in two there
    private void Put(ImGuiDrawSnapshot s, int at, int own)
    {
        int v0 = s.VertexCount, i0 = s.IndexCount, m0 = s.MaterialDrawCount;
        Room(ref s.Vertices, v0, vertexCount); Array.Copy(vertices, 0, s.Vertices, v0, vertexCount);
        Room(ref s.Indices, i0, indexCount); Array.Copy(indices, 0, s.Indices, i0, indexCount);
        Room(ref s.MaterialDraws, m0, materialCount);
        for (int k = 0; k < materialCount; k++) s.MaterialDraws[m0 + k] = materials[k].draw with { FallbackTextureId = textures[materials[k].texture].id };
        int c = 0;
        while (c < s.CommandCount && (s.Commands[c].IdxOffset >= own || s.Commands[c].IdxOffset + (int)s.Commands[c].ElemCount <= at)) c++;
        int cut = c < s.CommandCount && s.Commands[c].IdxOffset < at ? 1 : 0, more = commandCount + cut;
        Room(ref s.Commands, s.CommandCount, more);
        Array.Copy(s.Commands, c, s.Commands, c + more, s.CommandCount - c);
        if (cut == 1)
        {
            uint before = (uint)(at - s.Commands[c].IdxOffset);
            s.Commands[c].ElemCount = before;
            s.Commands[c + more].IdxOffset = at;
            s.Commands[c + more].ElemCount -= before;
            c++;
        }
        for (int k = 0; k < commandCount; k++)
        {
            ref var from = ref commands[k];
            s.Commands[c + k] = new ImGuiDrawCommand
            {
                ClipRect = from.clip, ElemCount = (uint)from.count, IdxOffset = i0 + from.from, VtxOffset = v0,
                TexId = from.texture >= 0 ? textures[from.texture].id : from.texture == Letters ? sheet : -(m0 + (-2 - from.texture)) - 1,
            };
        }
        s.CommandCount += more; s.VertexCount += vertexCount; s.IndexCount += indexCount; s.MaterialDrawCount += materialCount;
    }

    private static void Room<T>(ref T[] array, int used, int more) { if (array.Length < used + more) Array.Resize(ref array, Math.Max(used + more, array.Length * 2)); }
}
