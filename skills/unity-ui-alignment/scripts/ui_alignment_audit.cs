// UI alignment audit: measures where each uGUI picture is DRAWN (its opaque pixels, after layout,
// preserveAspect, scale and mesh modifiers) instead of where its rect is.
// Run: utk exec --file ui_alignment_audit.cs --timeout 300000
// Scans every active Canvas in the loaded scenes (Play mode: the live layout; run it on the state you fixed).
// Positions are in root-canvas units (the CanvasScaler reference resolution). Any line is a finding to judge.
const float TOL = 2f;            // canvas px a position may be off
const float SIZE_TOL = 0.12f;    // same sprite drawn at heights this share apart
const float MIN_TAP = 80f;       // smallest tap target, canvas px (≈ 9 mm on a phone at a 1080-wide reference)
const string ITEM = "Icon";      // name token of the pictures a cell holds (items, icons); "|" separates several
const string ONLY = "";          // hierarchy path substring to limit the scan; "" = everything
var sb = new System.Text.StringBuilder();
var tokens = ITEM.Split('|');
var opaque = new System.Collections.Generic.Dictionary<Sprite, Rect>();
string PathOf(Transform t) { var s = t.name; while (t.parent != null) { t = t.parent; s = t.name + "/" + s; } return s; }
bool IsItem(Transform t) { foreach (var k in tokens) if (k != "" && t.name.Contains(k)) return true; return false; }
string Frame(Transform cell) { foreach (var i in cell.GetComponentsInChildren<UnityEngine.UI.Image>(false)) if (!IsItem(i.transform) && i.sprite != null) return i.sprite.name; return ""; }
string Base(string n) => System.Text.RegularExpressions.Regex.Replace(n.Replace("(Clone)", ""), @"[\s_\-]*\(?\d+\)?$", "").Trim();
// opaque bbox of the sprite as UVs of its texture (alpha > 16); textures need not be readable
Rect OpaqueUV(Sprite s)
{
    if (opaque.TryGetValue(s, out var u)) return u;
    var tex = s.texture; var tr = s.textureRect;
    var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
    Graphics.Blit(tex, rt);
    var prev = RenderTexture.active; RenderTexture.active = rt;
    var t2 = new Texture2D((int)tr.width, (int)tr.height, TextureFormat.RGBA32, false);
    t2.ReadPixels(new Rect(tr.x, tr.y, tr.width, tr.height), 0, 0); t2.Apply();
    RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
    var px = t2.GetPixels32(); int w = t2.width, h = t2.height, x0 = w, y0 = h, x1 = -1, y1 = -1;
    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (px[y * w + x].a > 16) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
    UnityEngine.Object.DestroyImmediate(t2);
    u = x1 < 0 ? Rect.zero : Rect.MinMaxRect((tr.x + x0) / tex.width, (tr.y + y0) / tex.height, (tr.x + x1 + 1) / tex.width, (tr.y + y1 + 1) / tex.height);
    return opaque[s] = u;
}
// rect of t in root-canvas units (bbox of its corners)
Rect InCanvas(Transform root, Vector3[] world)
{
    float a = float.MaxValue, b = float.MaxValue, c = float.MinValue, d = float.MinValue;
    foreach (var w in world) { var p = root.InverseTransformPoint(w); a = Mathf.Min(a, p.x); b = Mathf.Min(b, p.y); c = Mathf.Max(c, p.x); d = Mathf.Max(d, p.y); }
    return Rect.MinMaxRect(a, b, c, d);
}
Rect RectIn(Transform root, RectTransform rt) { var c = new Vector3[4]; rt.GetWorldCorners(c); return InCanvas(root, c); }
// where the opaque pixels of a Simple image are drawn: its own mesh (layout, preserveAspect, modifiers), uv mapped to the opaque bbox
bool Drawn(UnityEngine.UI.Image img, Transform root, out Rect r)
{
    r = default;
    var s = img.sprite; var uv = OpaqueUV(s);
    if (uv.width <= 0f) return false;
    var vh = new UnityEngine.UI.VertexHelper();
    typeof(UnityEngine.UI.Graphic).GetMethod("OnPopulateMesh", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(UnityEngine.UI.VertexHelper) }, null).Invoke(img, new object[] { vh });
    foreach (var m in img.GetComponents<UnityEngine.UI.IMeshModifier>()) if (!(m is Behaviour bh) || bh.enabled) m.ModifyMesh(vh);
    if (vh.currentVertCount == 0) { vh.Dispose(); return false; }
    var v = new UIVertex(); float px0 = float.MaxValue, py0 = float.MaxValue, px1 = float.MinValue, py1 = float.MinValue, u0 = float.MaxValue, v0 = float.MaxValue, u1 = float.MinValue, v1 = float.MinValue;
    for (int i = 0; i < vh.currentVertCount; i++)
    {
        vh.PopulateUIVertex(ref v, i);
        px0 = Mathf.Min(px0, v.position.x); px1 = Mathf.Max(px1, v.position.x); py0 = Mathf.Min(py0, v.position.y); py1 = Mathf.Max(py1, v.position.y);
        u0 = Mathf.Min(u0, v.uv0.x); u1 = Mathf.Max(u1, v.uv0.x); v0 = Mathf.Min(v0, v.uv0.y); v1 = Mathf.Max(v1, v.uv0.y);
    }
    vh.Dispose();
    float X(float uu) => u1 > u0 ? Mathf.Lerp(px0, px1, Mathf.Clamp01((uu - u0) / (u1 - u0))) : px0;
    float Y(float vv) => v1 > v0 ? Mathf.Lerp(py0, py1, Mathf.Clamp01((vv - v0) / (v1 - v0))) : py0;
    var t = img.transform;
    r = InCanvas(root, new[] { t.TransformPoint(new Vector3(X(uv.xMin), Y(uv.yMin))), t.TransformPoint(new Vector3(X(uv.xMax), Y(uv.yMin))),
                               t.TransformPoint(new Vector3(X(uv.xMin), Y(uv.yMax))), t.TransformPoint(new Vector3(X(uv.xMax), Y(uv.yMax))) });
    return true;
}
string Sides(Rect c, Rect box)
{
    var s = "";
    if (c.yMax - box.yMax > TOL) s += $" top +{c.yMax - box.yMax:F0}"; if (box.yMin - c.yMin > TOL) s += $" bottom +{box.yMin - c.yMin:F0}";
    if (box.xMin - c.xMin > TOL) s += $" left +{box.xMin - c.xMin:F0}"; if (c.xMax - box.xMax > TOL) s += $" right +{c.xMax - box.xMax:F0}";
    return s;
}
var sizes = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<(float h, string where)>>();
foreach (var canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
{
    if (!canvas.isRootCanvas || !canvas.isActiveAndEnabled) continue;
    var root = canvas.transform; var screen = ((RectTransform)root).rect;
    var safe = Screen.safeArea; var sr = InCanvas(root, new[] { (Vector3)safe.min, (Vector3)safe.max }); // ScreenSpace-Overlay: screen px = world
    bool overlay = canvas.renderMode == RenderMode.ScreenSpaceOverlay;
    var drawn = new System.Collections.Generic.Dictionary<UnityEngine.UI.Image, Rect>();
    foreach (var img in root.GetComponentsInChildren<UnityEngine.UI.Image>(false))
    {
        if (!img.isActiveAndEnabled || img.sprite == null || img.type != UnityEngine.UI.Image.Type.Simple || img.canvasRenderer.GetInheritedAlpha() * img.color.a < 0.05f) continue;
        var path = PathOf(img.transform);
        if (ONLY != "" && !path.Contains(ONLY)) continue;
        if (!Drawn(img, root, out var c)) continue;
        drawn[img] = c;
        if (c.xMax < screen.xMin || c.xMin > screen.xMax || c.yMax < screen.yMin || c.yMin > screen.yMax) continue; // off screen on purpose (pooled, parked)
        if (IsItem(img.transform) && img.transform.parent is RectTransform p)   // backgrounds may bleed past the screen and their parent on purpose
        {
            var cut = Sides(c, screen); if (cut != "") sb.AppendLine($"{path} [{img.sprite.name}] OFF-SCREEN{cut}");
            var o = Sides(c, RectIn(root, p)); if (o != "") sb.AppendLine($"{path} [{img.sprite.name}] OUT of {p.name}{o}");
            var key = UnityEditor.AssetDatabase.GetAssetPath(img.sprite) + ":" + img.sprite.name; if (!sizes.ContainsKey(key)) sizes[key] = new System.Collections.Generic.List<(float, string)>();
            sizes[key].Add((c.height, path));
        }
    }
    // CELL-DRIFT: sibling cells of one kind (same base name, 2+) must hold their items at the same spot relative to the cell
    foreach (var parent in root.GetComponentsInChildren<RectTransform>(false))
    {
        var groups = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<RectTransform>>();
        // cells of one kind: same base name and the same own picture (frame, body); items are not cells
        foreach (Transform t in parent) if (t is RectTransform ch && ch.gameObject.activeInHierarchy && !IsItem(ch)) { var b = Base(ch.name) + "|" + Frame(ch); if (!groups.ContainsKey(b)) groups[b] = new System.Collections.Generic.List<RectTransform>(); groups[b].Add(ch); }
        foreach (var g in groups)
        {
            if (g.Value.Count < 2) continue;
            var rows = new System.Collections.Generic.List<(string cell, float bottom, float cy, float cx)>();
            foreach (var cell in g.Value)
            {
                var cr = RectIn(root, cell); var u = Rect.zero; var any = false;
                foreach (var img in cell.GetComponentsInChildren<UnityEngine.UI.Image>(false))
                    if (IsItem(img.transform) && drawn.TryGetValue(img, out var c)) { u = any ? Rect.MinMaxRect(Mathf.Min(u.xMin, c.xMin), Mathf.Min(u.yMin, c.yMin), Mathf.Max(u.xMax, c.xMax), Mathf.Max(u.yMax, c.yMax)) : c; any = true; }
                if (any) rows.Add((cell.name, u.yMin - cr.yMin, u.center.y - cr.center.y, u.center.x - cr.center.x));
            }
            if (rows.Count < 2) continue;
            float Spread(System.Func<(string cell, float bottom, float cy, float cx), float> f) { float a = float.MaxValue, b = float.MinValue; foreach (var r in rows) { a = Mathf.Min(a, f(r)); b = Mathf.Max(b, f(r)); } return b - a; }
            float sb0 = Spread(r => r.bottom), sc = Spread(r => r.cy), sx = Spread(r => r.cx);
            if ((sb0 > TOL && sc > TOL) || sx > TOL)
            {
                sb.Append($"{PathOf(parent)}/{g.Key.Split('|')[0]}* [{g.Key.Split('|')[1]}] CELL-DRIFT bottoms ±{sb0 / 2:F0} centres ±{sc / 2:F0} x ±{sx / 2:F0}:");
                foreach (var r in rows) sb.Append($" {r.cell}(b{r.bottom:F0} c{r.cy:F0} x{r.cx:F0})");
                sb.AppendLine();
            }
        }
    }
    // tap targets (text, overlap and rect-level checks: unity-ui-build's ui_audit.cs)
    foreach (var sel in root.GetComponentsInChildren<UnityEngine.UI.Selectable>(false))
    {
        if (!sel.isActiveAndEnabled || !sel.interactable) continue;
        if (!(sel.transform is RectTransform srt)) continue;
        var r = RectIn(root, srt);
        if (r.width < MIN_TAP || r.height < MIN_TAP) sb.AppendLine($"{PathOf(sel.transform)} TAP-SMALL {r.width:F0}x{r.height:F0}");
        if (overlay && Application.isPlaying && (r.xMin < sr.xMin - TOL || r.xMax > sr.xMax + TOL || r.yMin < sr.yMin - TOL || r.yMax > sr.yMax + TOL)) sb.AppendLine($"{PathOf(sel.transform)} OUT-OF-SAFE-AREA");
    }
}
// SIZE-MISMATCH: one picture drawn at different sizes (a tool vs a slot, a grid cell vs a card)
foreach (var kv in sizes)
{
    float a = float.MaxValue, b = 0f; foreach (var x in kv.Value) { a = Mathf.Min(a, x.h); b = Mathf.Max(b, x.h); }
    if (kv.Value.Count > 1 && b > a * (1f + SIZE_TOL)) { sb.Append($"[{kv.Key}] SIZE-MISMATCH {a:F0}..{b:F0}:"); foreach (var x in kv.Value) sb.Append($" {x.where}={x.h:F0}"); sb.AppendLine(); }
}
return sb.Length == 0 ? "clean" : sb.ToString();
