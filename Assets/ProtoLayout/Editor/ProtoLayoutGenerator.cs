using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ProtoLayout.Editor
{
    /// <summary>
    /// ProtoLayout v0 - text definition -> placeholder scenery generator.
    /// Definition format (one object per line):
    ///   cube   &lt;id&gt; at=x,y,z size=w,h,d [rotY=deg] [mat=name] [col=on|off]
    ///   cyl    &lt;id&gt; at=x,y,z r=radius h=height [rotY=deg] [mat=name] [col=on|off]
    ///   sphere &lt;id&gt; at=x,y,z r=radius [mat=name]
    ///   prefab &lt;id&gt; path=Assets/.../X.prefab at=x,y,z [rotY=deg] [scale=s]
    ///   array  &lt;srcId&gt; step=x,y,z n=count        (additional copies: srcId_2 .. srcId_(n+1))
    ///   human  &lt;id&gt; at=x,y,z [h=height] [rotY=deg]
    ///   spawn  &lt;id&gt; at=x,y,z [rotY=deg]
    ///   note   text="free text"
    /// Convention: at= is the FOOT-CENTER point (where the object touches the floor), not the center.
    /// Lines starting with # are comments. Validation reports ALL errors before touching the scene.
    /// </summary>
    public class ProtoLayoutGenerator : EditorWindow
    {
        private TextAsset _definition;
        private ProtoMaterialRegistry _registry;
        private string _report = "";
        private Vector2 _reportScroll;

        private const string RootPrefix = "__Proto_";
        private const string BaseFolder = "Assets/ProtoLayout";
        private const string MaterialsFolder = "Assets/ProtoLayout/Materials";
        private const string RegistryPath = "Assets/ProtoLayout/MaterialRegistry.asset";

        [MenuItem("Tools/ProtoLayout/Generator Window")]
        public static void OpenWindow()
        {
            GetWindow<ProtoLayoutGenerator>("ProtoLayout");
        }

        [MenuItem("Tools/ProtoLayout/Create Default Materials and Registry")]
        public static void CreateDefaults()
        {
            EnsureFolder("Assets", "ProtoLayout");
            EnsureFolder(BaseFolder, "Materials");
            EnsureFolder(BaseFolder, "Definitions");

            CreateRoleMaterial("floor",    new Color(0.23f, 0.23f, 0.23f, 1f), false);
            CreateRoleMaterial("wall",     new Color(0.78f, 0.78f, 0.78f, 1f), false);
            CreateRoleMaterial("prop",     new Color(0.55f, 0.35f, 0.17f, 1f), false);
            CreateRoleMaterial("interact", new Color(1.00f, 0.50f, 0.00f, 1f), false);
            CreateRoleMaterial("trigger",  new Color(1.00f, 0.00f, 0.00f, 0.35f), true);
            CreateRoleMaterial("human",    new Color(0.13f, 0.40f, 1.00f, 1f), false);
            CreateRoleMaterial("spawn",    new Color(0.13f, 0.80f, 0.27f, 1f), false);

            var registry = AssetDatabase.LoadAssetAtPath<ProtoMaterialRegistry>(RegistryPath);
            if (registry == null)
            {
                registry = CreateInstance<ProtoMaterialRegistry>();
                AssetDatabase.CreateAsset(registry, RegistryPath);
            }
            string[] keys = { "floor", "wall", "prop", "interact", "trigger", "human", "spawn" };
            for (int i = 0; i < keys.Length; i++)
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialsFolder + "/" + keys[i] + ".mat");
                if (mat == null) continue;
                bool found = false;
                for (int j = 0; j < registry.entries.Count; j++)
                {
                    if (registry.entries[j].key == keys[i]) { registry.entries[j].material = mat; found = true; }
                }
                if (!found) registry.entries.Add(new ProtoMaterialRegistry.Entry { key = keys[i], material = mat });
            }
            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[ProtoLayout] Default materials and registry are ready under " + BaseFolder);
        }

        private static void EnsureFolder(string parent, string name)
        {
            string path = parent + "/" + name;
            if (!AssetDatabase.IsValidFolder(path))
                AssetDatabase.CreateFolder(parent, name);
        }

        private static void CreateRoleMaterial(string key, Color color, bool transparent)
        {
            string path = MaterialsFolder + "/" + key + ".mat";
            if (AssetDatabase.LoadAssetAtPath<Material>(path) != null) return;
            var shader = Shader.Find("Standard");
            var mat = new Material(shader) { name = key };
            mat.color = color;
            if (transparent)
            {
                mat.SetFloat("_Mode", 3f);
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.EnableKeyword("_ALPHABLEND_ON");
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                mat.renderQueue = 3000;
            }
            AssetDatabase.CreateAsset(mat, path);
        }

        private void OnEnable()
        {
            if (_registry == null)
            {
                var guids = AssetDatabase.FindAssets("t:ProtoMaterialRegistry");
                if (guids.Length > 0)
                    _registry = AssetDatabase.LoadAssetAtPath<ProtoMaterialRegistry>(AssetDatabase.GUIDToAssetPath(guids[0]));
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("ProtoLayout Generator v0", EditorStyles.boldLabel);
            _definition = (TextAsset)EditorGUILayout.ObjectField("Definition (.txt)", _definition, typeof(TextAsset), false);
            _registry = (ProtoMaterialRegistry)EditorGUILayout.ObjectField("Material Registry", _registry, typeof(ProtoMaterialRegistry), false);

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Generate")) Generate();
                if (GUILayout.Button("Clear Generated")) ClearGenerated();
                if (GUILayout.Button("Bake / Detach")) BakeDetach();
            }
            if (GUILayout.Button("Create Default Materials and Registry")) CreateDefaults();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Report", EditorStyles.boldLabel);
            _reportScroll = EditorGUILayout.BeginScrollView(_reportScroll, GUILayout.MinHeight(140));
            EditorGUILayout.TextArea(_report, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        // ---------- definition parsing ----------

        private class Def
        {
            public string Type;
            public string Id;
            public int Line;
            public Dictionary<string, string> Kv = new Dictionary<string, string>();
        }

        private static bool TryParseFloat(string s, out float v)
        {
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        private static bool TryParseVec3(string s, out Vector3 v)
        {
            v = Vector3.zero;
            if (string.IsNullOrEmpty(s)) return false;
            var parts = s.Split(',');
            if (parts.Length != 3) return false;
            float x, y, z;
            if (!TryParseFloat(parts[0], out x) || !TryParseFloat(parts[1], out y) || !TryParseFloat(parts[2], out z))
                return false;
            v = new Vector3(x, y, z);
            return true;
        }

        private List<Def> Parse(string text, List<string> errors)
        {
            var defs = new List<Def>();
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int lineNo = i + 1;
                string raw = lines[i].Trim();
                if (raw.Length == 0 || raw.StartsWith("#")) continue;

                if (raw.StartsWith("note"))
                {
                    defs.Add(new Def { Type = "note", Id = "", Line = lineNo });
                    continue;
                }

                var tokens = raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length < 2)
                {
                    errors.Add("Line " + lineNo + ": expected '<type> <id> [key=value ...]'.");
                    continue;
                }
                var def = new Def { Type = tokens[0], Id = tokens[1], Line = lineNo };
                for (int t = 2; t < tokens.Length; t++)
                {
                    int eq = tokens[t].IndexOf('=');
                    if (eq <= 0)
                    {
                        errors.Add("Line " + lineNo + ": token '" + tokens[t] + "' is not key=value.");
                        continue;
                    }
                    def.Kv[tokens[t].Substring(0, eq)] = tokens[t].Substring(eq + 1);
                }
                defs.Add(def);
            }
            return defs;
        }

        private static string GetStr(Def d, string key, string fallback)
        {
            string v;
            return d.Kv.TryGetValue(key, out v) ? v : fallback;
        }

        private static float GetFloat(Def d, string key, float fallback, List<string> errors)
        {
            string s;
            if (!d.Kv.TryGetValue(key, out s)) return fallback;
            float v;
            if (!TryParseFloat(s, out v))
            {
                errors.Add("Line " + d.Line + ": value of '" + key + "' is not a number: '" + s + "'.");
                return fallback;
            }
            return v;
        }

        private static Vector3 GetVec3(Def d, string key, Vector3 fallback, List<string> errors)
        {
            string s;
            if (!d.Kv.TryGetValue(key, out s)) return fallback;
            Vector3 v;
            if (!TryParseVec3(s, out v))
            {
                errors.Add("Line " + d.Line + ": value of '" + key + "' is not x,y,z: '" + s + "'.");
                return fallback;
            }
            return v;
        }

        // ---------- validation ----------

        private static readonly string[] KnownTypes = { "cube", "cyl", "sphere", "prefab", "array", "human", "spawn", "note" };

        private void ValidateAndExpand(List<Def> defs, List<string> errors)
        {
            var ids = new HashSet<string>();
            var byId = new Dictionary<string, Def>();
            var expanded = new List<Def>();

            for (int i = 0; i < defs.Count; i++)
            {
                var d = defs[i];
                bool known = false;
                for (int k = 0; k < KnownTypes.Length; k++) if (KnownTypes[k] == d.Type) known = true;
                if (!known)
                {
                    errors.Add("Line " + d.Line + ": unknown type '" + d.Type + "'.");
                    continue;
                }
                if (d.Type == "note") { expanded.Add(d); continue; }

                if (d.Type == "array")
                {
                    Def src;
                    if (!byId.TryGetValue(d.Id, out src))
                    {
                        errors.Add("Line " + d.Line + ": array source '" + d.Id + "' is not defined above this line.");
                        continue;
                    }
                    if (src.Type == "human" || src.Type == "spawn" || src.Type == "array")
                    {
                        errors.Add("Line " + d.Line + ": array source must be cube/cyl/sphere/prefab.");
                        continue;
                    }
                    var step = GetVec3(d, "step", Vector3.zero, errors);
                    float nf = GetFloat(d, "n", 0f, errors);
                    int n = Mathf.RoundToInt(nf);
                    if (n < 1)
                    {
                        errors.Add("Line " + d.Line + ": array n must be >= 1.");
                        continue;
                    }
                    var srcAt = GetVec3(src, "at", Vector3.zero, errors);
                    for (int c = 1; c <= n; c++)
                    {
                        var copy = new Def { Type = src.Type, Id = src.Id + "_" + (c + 1), Line = d.Line };
                        foreach (var kv in src.Kv) copy.Kv[kv.Key] = kv.Value;
                        var at = srcAt + step * c;
                        copy.Kv["at"] = at.x.ToString(CultureInfo.InvariantCulture) + "," +
                                        at.y.ToString(CultureInfo.InvariantCulture) + "," +
                                        at.z.ToString(CultureInfo.InvariantCulture);
                        if (!ids.Add(copy.Id))
                        {
                            errors.Add("Line " + d.Line + ": duplicate id '" + copy.Id + "' (from array).");
                            continue;
                        }
                        byId[copy.Id] = copy;
                        expanded.Add(copy);
                    }
                    continue;
                }

                if (!ids.Add(d.Id))
                {
                    errors.Add("Line " + d.Line + ": duplicate id '" + d.Id + "'.");
                    continue;
                }
                byId[d.Id] = d;
                expanded.Add(d);

                // per-type required values
                GetVec3(d, "at", Vector3.zero, errors);
                if (d.Type == "cube") GetVec3(d, "size", Vector3.one, errors);
                if (d.Type == "prefab")
                {
                    string path = GetStr(d, "path", "");
                    if (path.Length == 0)
                        errors.Add("Line " + d.Line + ": prefab requires path=Assets/.../X.prefab.");
                    else if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                        errors.Add("Line " + d.Line + ": prefab not found at '" + path + "'.");
                }
                string matKey = GetStr(d, "mat", DefaultMatFor(d.Type));
                if (matKey.Length > 0 && _registry != null && !_registry.Contains(matKey))
                    errors.Add("Line " + d.Line + ": material '" + matKey + "' is not in the registry.");
            }

            defs.Clear();
            defs.AddRange(expanded);
        }

        private static string DefaultMatFor(string type)
        {
            switch (type)
            {
                case "cube": return "prop";
                case "cyl": return "prop";
                case "sphere": return "interact";
                case "human": return "human";
                case "spawn": return "spawn";
                default: return "";
            }
        }

        // ---------- generation ----------

        private string RootName()
        {
            return RootPrefix + (_definition != null ? _definition.name : "unnamed");
        }

        private GameObject FindRoot()
        {
            var scene = SceneManager.GetActiveScene();
            var roots = scene.GetRootGameObjects();
            string name = RootName();
            for (int i = 0; i < roots.Length; i++)
                if (roots[i].name == name) return roots[i];
            return null;
        }

        private void Generate()
        {
            _report = "";
            if (_definition == null) { _report = "ERROR: No definition file selected."; return; }
            if (_registry == null) { _report = "ERROR: No material registry selected. Run 'Create Default Materials and Registry' first."; return; }

            var errors = new List<string>();
            var defs = Parse(_definition.text, errors);
            ValidateAndExpand(defs, errors);
            if (errors.Count > 0)
            {
                _report = "VALIDATION FAILED (" + errors.Count + " error(s)). Scene was NOT modified.\n" + string.Join("\n", errors.ToArray());
                Debug.LogError("[ProtoLayout] " + _report);
                return;
            }

            Undo.SetCurrentGroupName("ProtoLayout Generate");
            int undoGroup = Undo.GetCurrentGroup();

            var oldRoot = FindRoot();
            if (oldRoot != null) Undo.DestroyObjectImmediate(oldRoot);

            var root = new GameObject(RootName());
            Undo.RegisterCreatedObjectUndo(root, "ProtoLayout root");

            string sourcePath = AssetDatabase.GetAssetPath(_definition);
            var counts = new Dictionary<string, int>();
            var warnings = new List<string>();
            int rendererCount = 0;
            var materialSet = new HashSet<Material>();
            Bounds total = new Bounds();
            bool hasBounds = false;

            for (int i = 0; i < defs.Count; i++)
            {
                var d = defs[i];
                if (d.Type == "note") continue;
                var go = BuildObject(d, warnings);
                if (go == null) continue;
                go.transform.SetParent(root.transform, false);
                var marker = go.AddComponent<ProtoLayoutMarker>();
                marker.specId = d.Id;
                marker.sourceFile = sourcePath;
                Undo.RegisterCreatedObjectUndo(go, "ProtoLayout object");

                int c;
                counts.TryGetValue(d.Type, out c);
                counts[d.Type] = c + 1;

                var rends = go.GetComponentsInChildren<Renderer>();
                rendererCount += rends.Length;
                for (int r = 0; r < rends.Length; r++)
                {
                    if (rends[r].sharedMaterial != null) materialSet.Add(rends[r].sharedMaterial);
                    if (!hasBounds) { total = rends[r].bounds; hasBounds = true; }
                    else total.Encapsulate(rends[r].bounds);
                }
                {
                    // per-object below-floor check uses its own renderers
                    var own = go.GetComponentsInChildren<Renderer>();
                    for (int r = 0; r < own.Length; r++)
                        if (own[r].bounds.min.y < -0.01f)
                            warnings.Add("'" + d.Id + "' extends below y=0 (min y = " + own[r].bounds.min.y.ToString("0.00", CultureInfo.InvariantCulture) + ").");
                }
            }

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            var lines = new List<string>();
            lines.Add("GENERATED from " + sourcePath);
            int totalCount = 0;
            foreach (var kv in counts) { lines.Add("  " + kv.Key + ": " + kv.Value); totalCount += kv.Value; }
            lines.Add("Total objects: " + totalCount + ", renderers: " + rendererCount + ", distinct materials: " + materialSet.Count);
            if (hasBounds)
                lines.Add("Overall bounds (m): W " + total.size.x.ToString("0.00", CultureInfo.InvariantCulture) +
                          " x H " + total.size.y.ToString("0.00", CultureInfo.InvariantCulture) +
                          " x D " + total.size.z.ToString("0.00", CultureInfo.InvariantCulture) +
                          " (center " + total.center.ToString() + ")");
            if (warnings.Count > 0)
            {
                lines.Add("Warnings:");
                for (int i = 0; i < warnings.Count; i++) lines.Add("  - " + warnings[i]);
            }
            _report = string.Join("\n", lines.ToArray());
            Debug.Log("[ProtoLayout] " + _report);
        }

        private Material ResolveMat(Def d)
        {
            string key = GetStr(d, "mat", DefaultMatFor(d.Type));
            if (key.Length == 0 || _registry == null) return null;
            return _registry.Find(key);
        }

        private void ApplyMat(GameObject go, Material mat)
        {
            if (mat == null) return;
            var rends = go.GetComponentsInChildren<Renderer>();
            for (int i = 0; i < rends.Length; i++) rends[i].sharedMaterial = mat;
        }

        private static void RemoveCollider(GameObject go)
        {
            var col = go.GetComponent<Collider>();
            if (col != null) DestroyImmediate(col);
        }

        private GameObject BuildObject(Def d, List<string> warnings)
        {
            var errors = new List<string>();
            var at = GetVec3(d, "at", Vector3.zero, errors);
            float rotY = GetFloat(d, "rotY", 0f, errors);
            bool colOn = GetStr(d, "col", "on") != "off";
            Material mat = ResolveMat(d);

            GameObject go = null;
            switch (d.Type)
            {
                case "cube":
                {
                    var size = GetVec3(d, "size", Vector3.one, errors);
                    go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.name = d.Id;
                    go.transform.position = at + new Vector3(0f, size.y * 0.5f, 0f);
                    go.transform.rotation = Quaternion.Euler(0f, rotY, 0f);
                    go.transform.localScale = size;
                    if (!colOn) RemoveCollider(go);
                    ApplyMat(go, mat);
                    string matKey = GetStr(d, "mat", DefaultMatFor(d.Type));
                    if (matKey == "floor" || matKey == "wall") go.isStatic = true;
                    break;
                }
                case "cyl":
                {
                    float r = GetFloat(d, "r", 0.5f, errors);
                    float h = GetFloat(d, "h", 1f, errors);
                    go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    go.name = d.Id;
                    go.transform.position = at + new Vector3(0f, h * 0.5f, 0f);
                    go.transform.rotation = Quaternion.Euler(0f, rotY, 0f);
                    go.transform.localScale = new Vector3(r * 2f, h * 0.5f, r * 2f);
                    if (!colOn) RemoveCollider(go);
                    ApplyMat(go, mat);
                    break;
                }
                case "sphere":
                {
                    float r = GetFloat(d, "r", 0.5f, errors);
                    go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    go.name = d.Id;
                    go.transform.position = at + new Vector3(0f, r, 0f);
                    go.transform.localScale = new Vector3(r * 2f, r * 2f, r * 2f);
                    RemoveCollider(go);
                    ApplyMat(go, mat);
                    break;
                }
                case "prefab":
                {
                    string path = GetStr(d, "path", "");
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null) return null;
                    go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, SceneManager.GetActiveScene());
                    go.name = d.Id;
                    go.transform.position = at;
                    go.transform.rotation = Quaternion.Euler(0f, rotY, 0f);
                    float s = GetFloat(d, "scale", 1f, errors);
                    if (Mathf.Abs(s - 1f) > 0.0001f) go.transform.localScale = go.transform.localScale * s;
                    warnings.Add("prefab '" + d.Id + "': placed by its pivot at at=; if the prefab pivot is not at its base, adjust at.y.");
                    break;
                }
                case "human":
                {
                    float h = GetFloat(d, "h", 1.7f, errors);
                    float headD = 0.24f;
                    float bodyH = Mathf.Max(0.1f, h - headD);
                    go = new GameObject(d.Id);
                    go.transform.position = at;
                    go.transform.rotation = Quaternion.Euler(0f, rotY, 0f);
                    var cap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    cap.name = d.Id + "_body";
                    cap.transform.SetParent(go.transform, false);
                    cap.transform.localPosition = new Vector3(0f, bodyH * 0.5f, 0f);
                    cap.transform.localScale = new Vector3(0.36f, bodyH * 0.5f, 0.36f);
                    RemoveCollider(cap);
                    var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    head.name = d.Id + "_head";
                    head.transform.SetParent(go.transform, false);
                    head.transform.localPosition = new Vector3(0f, bodyH + headD * 0.5f, 0f);
                    head.transform.localScale = new Vector3(headD, headD, headD);
                    RemoveCollider(head);
                    ApplyMat(go, mat);
                    break;
                }
                case "spawn":
                {
                    go = new GameObject(d.Id);
                    go.transform.position = at;
                    go.transform.rotation = Quaternion.Euler(0f, rotY, 0f);
                    var basePlate = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    basePlate.name = d.Id + "_base";
                    basePlate.transform.SetParent(go.transform, false);
                    basePlate.transform.localPosition = new Vector3(0f, 0.01f, 0f);
                    basePlate.transform.localScale = new Vector3(0.6f, 0.02f, 0.6f);
                    RemoveCollider(basePlate);
                    var arrow = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    arrow.name = d.Id + "_fwd";
                    arrow.transform.SetParent(go.transform, false);
                    arrow.transform.localPosition = new Vector3(0f, 0.01f, 0.5f);
                    arrow.transform.localScale = new Vector3(0.12f, 0.02f, 0.4f);
                    RemoveCollider(arrow);
                    ApplyMat(go, mat);
                    break;
                }
            }
            return go;
        }

        private void ClearGenerated()
        {
            var root = FindRoot();
            if (root == null) { _report = "Nothing to clear (no root named " + RootName() + ")."; return; }
            Undo.DestroyObjectImmediate(root);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            _report = "Cleared " + RootName() + ".";
        }

        private void BakeDetach()
        {
            var root = FindRoot();
            if (root == null) { _report = "Nothing to bake (no root named " + RootName() + ")."; return; }
            var markers = root.GetComponentsInChildren<ProtoLayoutMarker>(true);
            for (int i = 0; i < markers.Length; i++) DestroyImmediate(markers[i]);
            root.name = root.name.Replace(RootPrefix, "Baked_");
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            _report = "Baked: markers removed, root renamed to " + root.name + ". Regeneration will no longer touch these objects.";
            Debug.Log("[ProtoLayout] " + _report);
        }
    }
}
