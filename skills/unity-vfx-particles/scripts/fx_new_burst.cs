// FX scaffold: creates ONE particle FX prefab with every ParticleSystem default replaced on purpose.
// Run once. From then on the prefab is the source of truth: tweak it in the Inspector, or with LoadPrefabContents
// (see SKILL.md) — never by re-running this, which would wipe the artist's edits (it refuses if the prefab exists).
// Copy to <repo>/Tools/, edit the params, then:  utk exec --file Tools/fx_new_burst.cs --timeout 60000
// Delete the copy afterwards. Only UnityEngine / UnityEditor are in scope (no LINQ). Game-agnostic.
//
// Params — edit before running:
const string PrefabPath = "Assets/Game/FX/FX_ClaimSparkle.prefab";
const string MaterialPath = "Assets/Game/FX/Materials/FX_Additive.mat"; // one per blend mode, shared; created if missing
const string TexturePath = "";        // soft dot / star already in the project; needed (and used) only when creating the material
const bool Additive = true;           // only applies when creating the material: glow/sparkle additive, smoke/confetti alpha
const string SortLayer = "UI";        // a sorting layer that exists in this project
const int SortingOrder = 2010;        // above the canvas/renderer it plays over (unity-layer-audit)
// Units of the parent: canvas px under a Screen Space - Camera canvas (scalingMode Hierarchy), world units otherwise.
const int Count = 12;
const float Life = 0.6f, Size = 40f, Speed = 300f, Radius = 20f;

if (System.IO.File.Exists(PrefabPath)) return "ABORT: " + PrefabPath + " exists - edit the prefab, do not regenerate it";
bool layerFound = false;
foreach (var l in SortingLayer.layers) if (l.name == SortLayer) layerFound = true;
if (!layerFound) return "ABORT: sorting layer " + SortLayer + " does not exist";

var mat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
if (mat == null)
{
    var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
    if (sh == null) return "ABORT: URP Particles/Unlit not found (is URP installed?)";
    var tex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
    if (tex == null) return "ABORT: TexturePath '" + TexturePath + "' is not a texture - without one every particle is a white square";
    mat = new Material(sh);
    mat.SetTexture("_BaseMap", tex);
    mat.SetFloat("_Surface", 1);
    mat.SetFloat("_Blend", Additive ? 2 : 0);
    mat.SetFloat("_SrcBlend", 5);
    mat.SetFloat("_DstBlend", Additive ? 1 : 10);
    mat.SetFloat("_SrcBlendAlpha", 1);
    mat.SetFloat("_DstBlendAlpha", Additive ? 1 : 10);
    mat.SetFloat("_ZWrite", 0);
    mat.SetFloat("_Cull", 0);
    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
    mat.SetOverrideTag("RenderType", "Transparent");
    mat.renderQueue = 3000;
    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(MaterialPath));
    UnityEditor.AssetDatabase.CreateAsset(mat, MaterialPath);
}

var go = new GameObject(System.IO.Path.GetFileNameWithoutExtension(PrefabPath));
var ps = go.AddComponent<ParticleSystem>();
ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); // duration can only be set on a stopped system

// AddComponent defaults: looping, 5 s life, 10/s emission, cone along +Z (away from a UI camera), no material.
var main = ps.main;
main.duration = Life;
main.loop = false;
main.playOnAwake = true;
main.startLifetime = new ParticleSystem.MinMaxCurve(Life * 0.7f, Life);
main.startSpeed = new ParticleSystem.MinMaxCurve(Speed * 0.5f, Speed);
main.startSize = new ParticleSystem.MinMaxCurve(Size * 0.5f, Size);
main.startRotation = new ParticleSystem.MinMaxCurve(0f, 2f * Mathf.PI);
main.simulationSpace = ParticleSystemSimulationSpace.Local; // World only for trails behind a moving parent
main.scalingMode = ParticleSystemScalingMode.Hierarchy;      // follows the canvas scale
main.stopAction = ParticleSystemStopAction.Destroy;
main.maxParticles = Count;

var emission = ps.emission;
emission.rateOverTime = 0f;
emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Count) });

var shape = ps.shape;
shape.shapeType = ParticleSystemShapeType.Circle; // local XY plane = facing the camera
shape.radius = Radius;

var sizeOverLife = ps.sizeOverLifetime;
sizeOverLife.enabled = true;
sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));

var colorOverLife = ps.colorOverLifetime;
colorOverLife.enabled = true;
var fade = new Gradient();
fade.SetKeys(
    new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
    new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(0f, 1f) });
colorOverLife.color = fade;

var r = go.GetComponent<ParticleSystemRenderer>();
r.renderMode = ParticleSystemRenderMode.Billboard;
r.sharedMaterial = mat;
r.sortingLayerName = SortLayer;
r.sortingOrder = SortingOrder;

System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PrefabPath));
UnityEditor.PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
UnityEngine.Object.DestroyImmediate(go);
UnityEditor.AssetDatabase.SaveAssets();
return "created " + PrefabPath + " (material " + MaterialPath + ")";
