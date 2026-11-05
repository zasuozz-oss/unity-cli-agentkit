// Sprite distortion audit: every uGUI Image drawn off its sprite's shape.
// Run: utk exec --file sprite_distortion_audit.cs --timeout 300000
// Scans prefabs under ROOT plus the scenes already open (never opens a scene).
// In Play mode it also sees runtime sizes — set fill bars to a tiny progress first.
// CANVAS lines are context (scaler settings), not faults; any other line is a finding.
// MINIFY-NO-MIP needs real screen sizes, so it is measured only in the open scenes (Image and
// Spine SkeletonGraphic): run it in Play, with the Game view at the smallest target display size.
const string ROOT = "Assets";   // narrow to the UI folder you touched
var sb = new System.Text.StringBuilder();
int unresolved = 0; var unresolvedSample = new System.Collections.Generic.List<string>();
string PathOf(Transform t) { var s = t.name; while (t.parent != null) { t = t.parent; s = t.name + "/" + s; } return s; }
Vector2 ToScreen(Canvas cv, Vector3 w) { return RectTransformUtility.WorldToScreenPoint(cv.renderMode == RenderMode.ScreenSpaceOverlay ? null : cv.worldCamera, w); }
float Cross(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }
// Below 0.5 screen px per texel a texture without mipmaps drops texels: blurry/shimmering when drawn small.
void MeshMinify(string where, Transform t, Canvas cv, Mesh mesh, Texture tex, string label)
{
    if (mesh == null || tex == null || tex.mipmapCount > 1) return;
    var v = mesh.vertices; var uv = mesh.uv; var col = mesh.colors32; var tri = mesh.triangles;
    if (uv.Length != v.Length) return;
    var s = new Vector2[v.Length]; for (int i = 0; i < v.Length; i++) s[i] = ToScreen(cv, t.TransformPoint(v[i]));
    var size = new Vector2(tex.width, tex.height); var dens = new System.Collections.Generic.List<float>();
    for (int i = 0; i + 2 < tri.Length; i += 3)
    {
        int a = tri[i], b = tri[i + 1], c = tri[i + 2];
        if (col.Length == v.Length && col[a].a < 13 && col[b].a < 13 && col[c].a < 13) continue;   // hidden slot
        float tx = Mathf.Abs(Cross(Vector2.Scale(uv[b] - uv[a], size), Vector2.Scale(uv[c] - uv[a], size)));
        if (tx < 32f) continue;   // < 16 texel² triangle: too small to measure
        // Area ratio, so rotated atlas regions read right (a per-axis bbox swaps their width and height).
        dens.Add(Mathf.Sqrt(Mathf.Abs(Cross(s[b] - s[a], s[c] - s[a])) / tx));
    }
    if (dens.Count == 0) return;
    dens.Sort();
    // ponytail: judged on the 10th percentile, so one squashed frame (a blink, a scale-to-0 pop) does not flip the gate;
    // a part under 10 % of the triangles drawn far smaller than the rest can slip — go to the min if that bites.
    float p10 = dens[dens.Count / 10];
    if (p10 < 0.5f) sb.AppendLine($"{where} {PathOf(t)} [{label} page {tex.name} {tex.width}x{tex.height} mips={tex.mipmapCount}] MINIFY-NO-MIP {p10:F2} px/texel (min {dens[0]:F2}; enable mipmaps on the page, or a smaller source)");
}
void SpineMinify(GameObject root, string where)
{
    // Reflection, so this file still compiles in projects without spine-unity.
    foreach (var g in root.GetComponentsInChildren<UnityEngine.UI.MaskableGraphic>(false))
    {
        var ty = g.GetType();
        if (ty.FullName != "Spine.Unity.SkeletonGraphic" || !g.isActiveAndEnabled || g.canvas == null) continue;
        try
        {
            if ((bool)ty.GetField("allowMultipleCanvasRenderers").GetValue(g))
            {
                var crs = (System.Collections.Generic.List<CanvasRenderer>)ty.GetField("canvasRenderers").GetValue(g);
                var ms = ty.GetProperty("MeshesMultipleCanvasRenderers").GetValue(g); var ts = ty.GetProperty("TexturesMultipleCanvasRenderers").GetValue(g);
                var mi = (System.Array)ms.GetType().GetField("Items").GetValue(ms); var ti = (System.Array)ts.GetType().GetField("Items").GetValue(ts);
                int n = (int)ms.GetType().GetField("Count").GetValue(ms);
                for (int i = 0; i < n && i < crs.Count; i++) MeshMinify(where, crs[i].transform, g.canvas, mi.GetValue(i) as Mesh, ti.GetValue(i) as Texture, "SkeletonGraphic");
            }
            else MeshMinify(where, g.transform, g.canvas, ty.GetMethod("GetLastMesh").Invoke(g, null) as Mesh, g.mainTexture, "SkeletonGraphic");
        }
        catch (System.Exception e) { sb.AppendLine($"{where} {PathOf(g.transform)} SPINE-UNREAD {e.GetBaseException().Message} (mesh not built yet: run in Play)"); }
    }
}
string Driver(RectTransform rt)
{
    // A layout group or fitter that sets this rect's size is where a stretch really comes from.
    var p = rt.parent;
    if (p == null) return "";
    var hv = p.GetComponent<UnityEngine.UI.HorizontalOrVerticalLayoutGroup>();
    if (hv != null && (hv.childControlWidth || hv.childControlHeight)) return " (size set by " + hv.GetType().Name + " on parent)";
    if (p.GetComponent<UnityEngine.UI.GridLayoutGroup>() != null) return " (size set by GridLayoutGroup cellSize)";
    if (rt.GetComponent<UnityEngine.UI.AspectRatioFitter>() == null && (rt.anchorMin.x != rt.anchorMax.x || rt.anchorMin.y != rt.anchorMax.y)) return " (stretch anchors: size follows parent)";
    return "";
}
// A one-axis cap only distorts when its pixels change along both axes (a round end). A fade band
// (soft line, gradient) is constant along one of them, so stretching it changes nothing.
var capShape = new System.Collections.Generic.Dictionary<Sprite, bool>();
bool CapsHaveShape(Sprite sp, bool capsX)
{
    if (capShape.TryGetValue(sp, out var has)) return has;
    has = true;
    var path = UnityEditor.AssetDatabase.GetAssetPath(sp);
    var tex = new Texture2D(2, 2);
    if (path.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase) && tex.LoadImage(System.IO.File.ReadAllBytes(path)))
    {
        float f = (float)tex.width / sp.texture.width;
        int x0 = (int)(sp.rect.x * f), y0 = (int)(sp.rect.y * f), w = (int)(sp.rect.width * f), h = (int)(sp.rect.height * f);
        var bd = sp.border * f;
        var regions = capsX
            ? new[] { new RectInt(0, 0, (int)bd.x, h), new RectInt(w - (int)bd.z, 0, (int)bd.z, h) }
            : new[] { new RectInt(0, 0, w, (int)bd.y), new RectInt(0, h - (int)bd.w, w, (int)bd.w) };
        float alongX = 0, alongY = 0;
        Vector4 P(int x, int y) { var c = tex.GetPixel(x0 + x, y0 + y); return new Vector4(c.r * c.a, c.g * c.a, c.b * c.a, c.a); }
        float D(Vector4 a, Vector4 b) { var d = a - b; return Mathf.Max(Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y)), Mathf.Max(Mathf.Abs(d.z), Mathf.Abs(d.w))); }
        foreach (var g in regions)
        {
            for (int y = g.yMin; y < g.yMax; y++) { var a = P(g.xMin, y); for (int x = g.xMin + 1; x < g.xMax; x++) alongX = Mathf.Max(alongX, D(a, P(x, y))); }
            for (int x = g.xMin; x < g.xMax; x++) { var a = P(x, g.yMin); for (int y = g.yMin + 1; y < g.yMax; y++) alongY = Mathf.Max(alongY, D(a, P(x, y))); }
        }
        has = alongX > 0.06f && alongY > 0.06f;
    }
    UnityEngine.Object.DestroyImmediate(tex);
    capShape[sp] = has;
    return has;
}
void Check(GameObject root, string where, bool live)
{
    if (live) SpineMinify(root, where);
    foreach (var rt in root.GetComponentsInChildren<RectTransform>(true))
    {
        var cs = rt.GetComponent<UnityEngine.UI.CanvasScaler>();
        if (cs != null) sb.AppendLine($"{where} {PathOf(rt)} CANVAS ref {cs.referenceResolution} match {cs.matchWidthOrHeight} mode {cs.uiScaleMode}");
        var ls = rt.localScale;
        if (Mathf.Abs(Mathf.Abs(ls.x) - Mathf.Abs(ls.y)) > 0.01f) sb.AppendLine($"{where} {PathOf(rt)} SCALE {ls}");
        var img = rt.GetComponent<UnityEngine.UI.Image>();
        if (img == null || img.sprite == null) continue;
        var r = rt.rect.size; var sp = img.sprite; var ss = sp.rect.size;
        bool sliced = img.type == UnityEngine.UI.Image.Type.Sliced || img.type == UnityEngine.UI.Image.Type.Tiled;
        var b = sp.border / (img.pixelsPerUnitMultiplier * sp.pixelsPerUnit / 100f);   // canvas units, ref PPU 100
        bool wOk = r.x > 0.5f, hOk = r.y > 0.5f;
        if (!wOk || !hOk)
        {
            // A fitter/layout group has not run (prefab asset outside a canvas) — typical for content-sized pills.
            // Check the axis that is known; never skip silently: those are exactly where squashed caps hide.
            if (sliced && ((hOk && b.y + b.w > r.y + 0.5f) || (wOk && b.x + b.z > r.x + 0.5f)))
                sb.AppendLine($"{where} {PathOf(rt)} [{sp.name} {ss.x}x{ss.y} -> {r.x:F0}x{r.y:F0} {img.type}] SLICE-SQUASH border {sp.border} ppum {img.pixelsPerUnitMultiplier} (rect narrower than its two caps; other axis unresolved)");
            else { unresolved++; if (unresolvedSample.Count < 5) unresolvedSample.Add($"{where} {PathOf(rt)}"); }
            continue;
        }
        float d = (r.x / r.y) / (ss.x / ss.y);       // rect aspect vs sprite aspect; 1 = same shape
        bool offShape = d > 1.04f || d < 0.96f;
        string shrunk = "", issue = "";
        if (UnityEditor.AssetImporter.GetAtPath(UnityEditor.AssetDatabase.GetAssetPath(sp)) is UnityEditor.TextureImporter ti
            && ti.spriteImportMode == UnityEditor.SpriteImportMode.Single)
        { ti.GetSourceTextureWidthAndHeight(out int w, out int h); if (w > ss.x + 1 || h > ss.y + 1) shrunk = $" SHRUNK src {w}x{h}"; }
        if (img.type == UnityEngine.UI.Image.Type.Simple && !img.preserveAspect && offShape) issue = $" STRETCH x{d:F2}" + Driver(rt);
        if (sliced)
        {
            // Caps on one axis only (pill with border L/R, T/B = 0): caps scale by the ppum across, by rect/sprite along.
            // Both caps >= 4 px: a one-sided border is a gradient/fade band, not a round end.
            var sb4 = sp.border;
            bool capsX = sb4.x >= 4 && sb4.z >= 4 && sb4.y + sb4.w == 0, capsY = sb4.y >= 4 && sb4.w >= 4 && sb4.x + sb4.z == 0;
            if ((capsX || capsY) && CapsHaveShape(sp, capsX))
            {
                float k = 100f / (img.pixelsPerUnitMultiplier * sp.pixelsPerUnit);   // canvas units per sprite px
                float c = capsX ? k / (r.y / ss.y) : k / (r.x / ss.x);
                if (c > 1.1f || c < 0.9f) issue = $" CAP-STRETCH x{c:F2} border {sp.border} ppum {img.pixelsPerUnitMultiplier} (round ends drawn off their shape; ppum {img.pixelsPerUnitMultiplier * c:F3} fixes it)";
            }
            if (b.x + b.z > r.x + 0.5f || b.y + b.w > r.y + 0.5f) issue = $" SLICE-SQUASH border {sp.border} ppum {img.pixelsPerUnitMultiplier} (rect narrower than its two caps)";
            if (sp.border == Vector4.zero && img.type == UnityEngine.UI.Image.Type.Sliced && offShape) issue = $" SLICED-NO-BORDER x{d:F2} (stretches like Simple)";
        }
        if (img.type == UnityEngine.UI.Image.Type.Filled && !img.preserveAspect && offShape) issue = $" FILLED-STRETCH x{d:F2} (Filled draws like Simple: sprite stretched to the full rect)";
        if (live && img.isActiveAndEnabled && img.canvas != null && sp.texture != null && sp.texture.mipmapCount <= 1
            && (img.type == UnityEngine.UI.Image.Type.Simple || img.type == UnityEngine.UI.Image.Type.Filled))
        {
            var c = new Vector3[4]; rt.GetWorldCorners(c);
            float dens = Mathf.Min(Vector2.Distance(ToScreen(img.canvas, c[0]), ToScreen(img.canvas, c[3])) / ss.x, Vector2.Distance(ToScreen(img.canvas, c[0]), ToScreen(img.canvas, c[1])) / ss.y);
            if (dens < 0.5f) issue += $" MINIFY-NO-MIP {dens:F2} px/texel (enable mipmaps, or a smaller source)";
        }
        if (issue != "" || shrunk != "") sb.AppendLine($"{where} {PathOf(rt)} [{sp.name} {ss.x}x{ss.y} -> {r.x:F0}x{r.y:F0} {img.type}]{issue}{shrunk}");
    }
}
foreach (var g in UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { ROOT }))
{
    var p = UnityEditor.AssetDatabase.GUIDToAssetPath(g);
    Check(UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(p), System.IO.Path.GetFileNameWithoutExtension(p), false);
}
for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
{
    var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
    if (scene.isLoaded) foreach (var go in scene.GetRootGameObjects()) Check(go, scene.name, true);
}
if (Application.isPlaying)
{
    // Popups and runtime UI often live in DontDestroyOnLoad, which sceneCount does not list.
    var probe = new GameObject("__ddol_probe"); UnityEngine.Object.DontDestroyOnLoad(probe);
    foreach (var go in probe.scene.GetRootGameObjects()) if (go != probe) Check(go, "DontDestroyOnLoad", true);
    UnityEngine.Object.DestroyImmediate(probe);
}
if (unresolved > 0)
    sb.AppendLine($"UNRESOLVED {unresolved} image(s) with no resolved size (layout/fitter not run, e.g. {string.Join("; ", unresolvedSample)}) — NOT checked: open that screen in Play (every tab/state, list items spawned) and run again");
return sb.Length == 0 ? "clean" : sb.ToString();
