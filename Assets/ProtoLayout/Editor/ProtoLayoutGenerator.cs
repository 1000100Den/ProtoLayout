using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ProtoLayout.Editor
{
    /// <summary>
    /// ProtoLayout v2 - text definition -> placeholder scenery generator.
    /// Definition format (one object per line):
    ///   cube   &lt;id&gt; at=x,y,z size=w,h,d [rotY=deg] [mat=name] [col=on|off]
    ///   cyl    &lt;id&gt; at=x,y,z r=radius h=height [rotY=deg] [mat=name] [col=on|off]
    ///   sphere &lt;id&gt; at=x,y,z r=radius [mat=name]
    ///   prefab &lt;id&gt; path=Assets/.../X.prefab at=x,y,z [rotY=deg] [scale=s] [col=on|off]  (col=off removes ALL colliders in the instance; col=on keeps the prefab's own)
    ///   array  &lt;srcId&gt; step=x,y,z n=count [stepRotY=deg]        (additional copies: srcId_2 .. srcId_(n+1))
    ///   grid   &lt;srcId&gt; stepX=x,y,z nx=cols stepZ=x,y,z nz=rows [stepRotY=deg per column]  (copies: srcId_g&lt;col&gt;_&lt;row&gt;, 1-based; cell 1_1 is the source itself)
    ///   mirror &lt;srcId&gt; axis=x|z plane=f        (one mirrored copy: srcId_m; position and rotY are mirrored, geometry is not flipped)
    ///   arc    &lt;srcId&gt; center=x,y,z radius=f (step=deg | n=count) [from=deg] [to=deg] [face=center|out|tangent|none]  (copies: srcId_a1 .. srcId_aN)
    ///   any object type may add rotX=deg / rotZ=deg (rotation about the object's center, combined with rotY).
    ///   SDK modifiers (VRChat Worlds SDK project only, attached via reflection):
    ///   pickup=on adds a Rigidbody + VRC_Pickup; osync=on adds VRC_ObjectSync (Rigidbody too);
    ///   kinematic=on makes that Rigidbody kinematic. Copies inherit these keys from their source.
    ///   csend=on adds a VRC Contact Sender [ctag=Tag1,Tag2] [cradius=f] [cheight=f (capsule)].
    ///   stairs &lt;id&gt; at=x,y,z size=w,h,d steps=n [sides=on|off] [rotY=deg] [mat=name] [col=on|off]  (ProBuilder package required)
    ///   door   &lt;id&gt; at=x,y,z size=w,h,d [ledge=f] [leg=f] [rotY=deg] [mat=name] [col=on|off]  (ProBuilder package required)
    ///   text   &lt;id&gt; at=x,y,z text="..." [rect=w,h] [fs=fontSize] [align=left|center|right] [rotY=deg]  (TextMesh Pro; readable from the -Z side)
    ///   vmirror &lt;id&gt; at=x,y,z [size=w,h] [rotY=deg]  (VRChat mirror: VRC_MirrorReflection on a quad; reflects toward -Z at rotY=0; Worlds SDK required)
    ///   pedestal &lt;id&gt; at=x,y,z avatar=avtr_... [rotY=deg]  (VRC_AvatarPedestal on a cylinder base; Worlds SDK required)
    ///   human  &lt;id&gt; at=x,y,z [h=height] [rotY=deg]
    ///   spawn  &lt;id&gt; at=x,y,z [rotY=deg]
    ///   note   text="free text"
    ///   $NAME=expr   variable definition (expr: numbers, $var, + - * /, parentheses; no spaces inside an expression)
    ///   any object type may add rel=<id>: at= then is an offset from <id>'s foot-center, rotated by <id>'s rotY.
    /// Convention: at= is the FOOT-CENTER point (where the object touches the floor), not the center.
    /// Lines starting with # are comments. Validation reports ALL errors before touching the scene.
    /// </summary>
    public class ProtoLayoutGenerator : EditorWindow
    {
        private TextAsset _definition;
        private ProtoMaterialRegistry _registry;
        private readonly List<string> _sdkNotes = new List<string>();
        private string _report = "";
        private Vector2 _reportScroll;

        private class VarDef
        {
            public float Value;
            public int Line;
        }

        private readonly Dictionary<string, VarDef> _vars = new Dictionary<string, VarDef>();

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
            EditorGUILayout.LabelField("ProtoLayout Generator v1", EditorStyles.boldLabel);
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
            if (GUILayout.Button("Link Spawns to Scene Descriptor")) LinkSceneDescriptor();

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

        // ----- numeric expressions (v1): numbers, $var, + - * /, parentheses, unary +/- -----

        private class ExprParser
        {
            public string Text;
            public int Pos;
            public int Line;
            public Dictionary<string, VarDef> Vars;
            public List<string> Errors;
            public bool Failed;

            public void Fail(string msg)
            {
                if (!Failed) Errors.Add("Line " + Line + ": " + msg);
                Failed = true;
            }

            public float ParseAll()
            {
                float v = ParseExpr();
                if (!Failed && Pos < Text.Length)
                    Fail("unexpected character '" + Text[Pos] + "' in expression '" + Text + "'.");
                return v;
            }

            private float ParseExpr()
            {
                float v = ParseTerm();
                while (!Failed && Pos < Text.Length && (Text[Pos] == '+' || Text[Pos] == '-'))
                {
                    char op = Text[Pos]; Pos++;
                    float rhs = ParseTerm();
                    v = (op == '+') ? v + rhs : v - rhs;
                }
                return v;
            }

            private float ParseTerm()
            {
                float v = ParseFactor();
                while (!Failed && Pos < Text.Length && (Text[Pos] == '*' || Text[Pos] == '/'))
                {
                    char op = Text[Pos]; Pos++;
                    float rhs = ParseFactor();
                    if (op == '*') { v = v * rhs; }
                    else
                    {
                        if (rhs == 0f) { Fail("division by zero in expression '" + Text + "'."); return v; }
                        v = v / rhs;
                    }
                }
                return v;
            }

            private float ParseFactor()
            {
                if (Pos >= Text.Length) { Fail("expression '" + Text + "' ends unexpectedly."); return 0f; }
                char c = Text[Pos];
                if (c == '-') { Pos++; return -ParseFactor(); }
                if (c == '+') { Pos++; return ParseFactor(); }
                if (c == '(')
                {
                    Pos++;
                    float v = ParseExpr();
                    if (Pos >= Text.Length || Text[Pos] != ')') { Fail("missing ')' in expression '" + Text + "'."); return v; }
                    Pos++;
                    return v;
                }
                if (c == '$')
                {
                    Pos++;
                    int start = Pos;
                    while (Pos < Text.Length && (char.IsLetterOrDigit(Text[Pos]) || Text[Pos] == '_')) Pos++;
                    if (Pos == start) { Fail("'$' must be followed by a variable name in expression '" + Text + "'."); return 0f; }
                    string name = Text.Substring(start, Pos - start);
                    VarDef vd;
                    if (!Vars.TryGetValue(name, out vd)) { Fail("variable '$" + name + "' is not defined above this line."); return 0f; }
                    if (vd.Line >= Line) { Fail("variable '$" + name + "' is not defined above this line."); return 0f; }
                    return vd.Value;
                }
                if (char.IsDigit(c) || c == '.')
                {
                    int start = Pos;
                    while (Pos < Text.Length && (char.IsDigit(Text[Pos]) || Text[Pos] == '.')) Pos++;
                    string num = Text.Substring(start, Pos - start);
                    float v;
                    if (!float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                    { Fail("bad number '" + num + "' in expression '" + Text + "'."); return 0f; }
                    return v;
                }
                Fail("unexpected character '" + c + "' in expression '" + Text + "'.");
                return 0f;
            }
        }

        private bool TryEvalExpr(string s, int line, List<string> errors, out float v)
        {
            v = 0f;
            if (string.IsNullOrEmpty(s)) { errors.Add("Line " + line + ": empty numeric value."); return false; }
            var parser = new ExprParser { Text = s, Pos = 0, Line = line, Vars = _vars, Errors = errors };
            float result = parser.ParseAll();
            if (parser.Failed) return false;
            v = result;
            return true;
        }

        private bool TryEvalVec3(string s, int line, List<string> errors, out Vector3 v)
        {
            v = Vector3.zero;
            if (string.IsNullOrEmpty(s)) return false;
            var parts = s.Split(',');
            if (parts.Length != 3) return false;
            float x, y, z;
            if (!TryEvalExpr(parts[0], line, errors, out x) || !TryEvalExpr(parts[1], line, errors, out y) || !TryEvalExpr(parts[2], line, errors, out z))
                return false;
            v = new Vector3(x, y, z);
            return true;
        }

        private static string FormatVec3(Vector3 v)
        {
            return v.x.ToString(CultureInfo.InvariantCulture) + "," +
                   v.y.ToString(CultureInfo.InvariantCulture) + "," +
                   v.z.ToString(CultureInfo.InvariantCulture);
        }

        private static Vector3 RotateY(Vector3 offset, float rotYdeg)
        {
            if (Mathf.Abs(rotYdeg) < 0.0001f) return offset;
            float rad = rotYdeg * Mathf.Deg2Rad;
            float cos = Mathf.Cos(rad);
            float sin = Mathf.Sin(rad);
            return new Vector3(offset.x * cos + offset.z * sin, offset.y, -offset.x * sin + offset.z * cos);
        }

        private List<Def> Parse(string text, List<string> errors)
        {
            var defs = new List<Def>();
            _vars.Clear();
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int lineNo = i + 1;
                string raw = lines[i].Trim();
                if (raw.Length == 0 || raw.StartsWith("#")) continue;

                if (raw.StartsWith("$"))
                {
                    string compact = raw.Replace(" ", "").Replace("\t", "");
                    int eq = compact.IndexOf('=');
                    if (eq < 2)
                    {
                        errors.Add("Line " + lineNo + ": variable definition must look like $NAME=expression.");
                        continue;
                    }
                    string name = compact.Substring(1, eq - 1);
                    bool nameOk = name.Length > 0 && (char.IsLetter(name[0]) || name[0] == '_');
                    for (int ci = 0; ci < name.Length && nameOk; ci++)
                        if (!char.IsLetterOrDigit(name[ci]) && name[ci] != '_') nameOk = false;
                    if (!nameOk)
                    {
                        errors.Add("Line " + lineNo + ": bad variable name '$" + name + "'.");
                        continue;
                    }
                    if (_vars.ContainsKey(name))
                    {
                        errors.Add("Line " + lineNo + ": variable '$" + name + "' is already defined (line " + _vars[name].Line + ").");
                        continue;
                    }
                    string rhs = compact.Substring(eq + 1);
                    float val;
                    // The variable being defined must not see itself, and its own line is the use line.
                    if (!TryEvalExpr(rhs, lineNo, errors, out val)) continue;
                    _vars[name] = new VarDef { Value = val, Line = lineNo };
                    continue;
                }

                if (raw.StartsWith("note"))
                {
                    defs.Add(new Def { Type = "note", Id = "", Line = lineNo });
                    continue;
                }

                // The text type takes text="..." which may contain spaces; extract
                // it before tokenizing (the generic tokenizer splits on spaces).
                string pendingText = null;
                if (raw.StartsWith("text "))
                {
                    int qi = raw.IndexOf("text=\"");
                    if (qi >= 0)
                    {
                        int start = qi + 6;
                        int end = raw.IndexOf('"', start);
                        if (end < 0)
                        {
                            errors.Add("Line " + lineNo + ": text=\"...\" is not closed.");
                            continue;
                        }
                        pendingText = raw.Substring(start, end - start);
                        raw = (raw.Substring(0, qi) + raw.Substring(end + 1)).Trim();
                    }
                }

                var tokens = raw.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length < 2)
                {
                    errors.Add("Line " + lineNo + ": expected '<type> <id> [key=value ...]'.");
                    continue;
                }
                var def = new Def { Type = tokens[0], Id = tokens[1], Line = lineNo };
                if (pendingText != null) def.Kv["text"] = pendingText;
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

        private float GetFloat(Def d, string key, float fallback, List<string> errors)
        {
            string s;
            if (!d.Kv.TryGetValue(key, out s)) return fallback;
            float v;
            if (!TryEvalExpr(s, d.Line, errors, out v))
            {
                errors.Add("Line " + d.Line + ": value of '" + key + "' is not a valid number/expression: '" + s + "'.");
                return fallback;
            }
            return v;
        }

        private Vector3 GetVec3(Def d, string key, Vector3 fallback, List<string> errors)
        {
            string s;
            if (!d.Kv.TryGetValue(key, out s)) return fallback;
            Vector3 v;
            if (!TryEvalVec3(s, d.Line, errors, out v))
            {
                errors.Add("Line " + d.Line + ": value of '" + key + "' is not x,y,z (numbers/expressions): '" + s + "'.");
                return fallback;
            }
            return v;
        }

        // ---------- validation ----------

        private static readonly string[] KnownTypes = { "cube", "cyl", "sphere", "prefab", "array", "grid", "mirror", "arc", "human", "spawn", "note", "stairs", "door", "text", "vmirror", "pedestal" };

        private void ValidateAndExpand(List<Def> defs, List<string> errors)
        {
            var ids = new HashSet<string>();
            var byId = new Dictionary<string, Def>();
            var expanded = new List<Def>();
            var resolvedAt = new Dictionary<string, Vector3>();
            var rotYById = new Dictionary<string, float>();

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
                    if (d.Kv.ContainsKey("rel"))
                    {
                        errors.Add("Line " + d.Line + ": array does not support rel=.");
                        continue;
                    }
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
                    float srcRotY = GetFloat(src, "rotY", 0f, errors);
                    float stepRotY = GetFloat(d, "stepRotY", 0f, errors);
                    for (int c = 1; c <= n; c++)
                    {
                        var copy = new Def { Type = src.Type, Id = src.Id + "_" + (c + 1), Line = d.Line };
                        foreach (var kv in src.Kv) copy.Kv[kv.Key] = kv.Value;
                        var at = srcAt + step * c;
                        copy.Kv["at"] = FormatVec3(at);
                        float copyRotY = srcRotY + stepRotY * c;
                        copy.Kv["rotY"] = copyRotY.ToString(CultureInfo.InvariantCulture);
                        if (!ids.Add(copy.Id))
                        {
                            errors.Add("Line " + d.Line + ": duplicate id '" + copy.Id + "' (from array).");
                            continue;
                        }
                        byId[copy.Id] = copy;
                        resolvedAt[copy.Id] = at;
                        rotYById[copy.Id] = copyRotY;
                        expanded.Add(copy);
                    }
                    continue;
                }

                if (d.Type == "grid")
                {
                    if (d.Kv.ContainsKey("rel"))
                    {
                        errors.Add("Line " + d.Line + ": grid does not support rel=.");
                        continue;
                    }
                    Def src;
                    if (!byId.TryGetValue(d.Id, out src))
                    {
                        errors.Add("Line " + d.Line + ": grid source '" + d.Id + "' is not defined above this line.");
                        continue;
                    }
                    if (src.Type == "human" || src.Type == "spawn" || src.Type == "array" || src.Type == "grid")
                    {
                        errors.Add("Line " + d.Line + ": grid source must be cube/cyl/sphere/prefab.");
                        continue;
                    }
                    var stepX = GetVec3(d, "stepX", new Vector3(1f, 0f, 0f), errors);
                    var stepZ = GetVec3(d, "stepZ", new Vector3(0f, 0f, 1f), errors);
                    float gridStepRotY = GetFloat(d, "stepRotY", 0f, errors);
                    int nx = Mathf.RoundToInt(GetFloat(d, "nx", 0f, errors));
                    int nz = Mathf.RoundToInt(GetFloat(d, "nz", 0f, errors));
                    if (nx < 1 || nz < 1 || nx > 100 || nz > 100 || nx * nz > 400)
                    {
                        errors.Add("Line " + d.Line + ": grid requires 1 <= nx,nz <= 100 and nx*nz <= 400 (got nx=" + nx + ", nz=" + nz + ").");
                        continue;
                    }
                    var srcAt = resolvedAt[d.Id];
                    float srcRotY = rotYById[d.Id];
                    for (int gz = 0; gz < nz; gz++)
                    {
                        for (int gx = 0; gx < nx; gx++)
                        {
                            if (gx == 0 && gz == 0) continue;
                            var copy = new Def { Type = src.Type, Id = src.Id + "_g" + (gx + 1) + "_" + (gz + 1), Line = d.Line };
                            foreach (var kv in src.Kv) copy.Kv[kv.Key] = kv.Value;
                            var at = srcAt + stepX * gx + stepZ * gz;
                            copy.Kv["at"] = FormatVec3(at);
                            float copyRotY = srcRotY + gridStepRotY * gx;
                            copy.Kv["rotY"] = copyRotY.ToString(CultureInfo.InvariantCulture);
                            if (!ids.Add(copy.Id))
                            {
                                errors.Add("Line " + d.Line + ": duplicate id '" + copy.Id + "' (from grid).");
                                continue;
                            }
                            byId[copy.Id] = copy;
                            resolvedAt[copy.Id] = at;
                            rotYById[copy.Id] = copyRotY;
                            expanded.Add(copy);
                        }
                    }
                    continue;
                }

                if (d.Type == "mirror")
                {
                    if (d.Kv.ContainsKey("rel"))
                    {
                        errors.Add("Line " + d.Line + ": mirror does not support rel=.");
                        continue;
                    }
                    Def src;
                    if (!byId.TryGetValue(d.Id, out src))
                    {
                        errors.Add("Line " + d.Line + ": mirror source '" + d.Id + "' is not defined above this line.");
                        continue;
                    }
                    if (src.Type == "human" || src.Type == "spawn")
                    {
                        errors.Add("Line " + d.Line + ": mirror source must be cube/cyl/sphere/prefab/stairs/door.");
                        continue;
                    }
                    if (Mathf.Abs(GetFloat(src, "rotX", 0f, errors)) > 0.0001f || Mathf.Abs(GetFloat(src, "rotZ", 0f, errors)) > 0.0001f)
                    {
                        errors.Add("Line " + d.Line + ": mirror source must not have rotX/rotZ (reflection of tilted objects is not supported).");
                        continue;
                    }
                    string axis = GetStr(d, "axis", "x");
                    if (axis != "x" && axis != "z")
                    {
                        errors.Add("Line " + d.Line + ": mirror axis must be x or z (got '" + axis + "').");
                        continue;
                    }
                    if (!d.Kv.ContainsKey("plane"))
                    {
                        errors.Add("Line " + d.Line + ": mirror requires plane=<coordinate of the mirror plane>.");
                        continue;
                    }
                    float plane = GetFloat(d, "plane", 0f, errors);
                    var srcAt = resolvedAt[d.Id];
                    float srcRotY = rotYById[d.Id];
                    var copy = new Def { Type = src.Type, Id = src.Id + "_m", Line = d.Line };
                    foreach (var kv in src.Kv) copy.Kv[kv.Key] = kv.Value;
                    Vector3 at;
                    float copyRotY;
                    if (axis == "x")
                    {
                        at = new Vector3(2f * plane - srcAt.x, srcAt.y, srcAt.z);
                        copyRotY = -srcRotY;
                    }
                    else
                    {
                        at = new Vector3(srcAt.x, srcAt.y, 2f * plane - srcAt.z);
                        copyRotY = 180f - srcRotY;
                    }
                    copy.Kv["at"] = FormatVec3(at);
                    copy.Kv["rotY"] = copyRotY.ToString(CultureInfo.InvariantCulture);
                    if (!ids.Add(copy.Id))
                    {
                        errors.Add("Line " + d.Line + ": duplicate id '" + copy.Id + "' (from mirror).");
                        continue;
                    }
                    byId[copy.Id] = copy;
                    resolvedAt[copy.Id] = at;
                    rotYById[copy.Id] = copyRotY;
                    expanded.Add(copy);
                    continue;
                }

                if (d.Type == "arc")
                {
                    if (d.Kv.ContainsKey("rel"))
                    {
                        errors.Add("Line " + d.Line + ": arc does not support rel=.");
                        continue;
                    }
                    Def src;
                    if (!byId.TryGetValue(d.Id, out src))
                    {
                        errors.Add("Line " + d.Line + ": arc source '" + d.Id + "' is not defined above this line.");
                        continue;
                    }
                    if (src.Type == "human" || src.Type == "spawn")
                    {
                        errors.Add("Line " + d.Line + ": arc source must be cube/cyl/sphere/prefab/stairs/door.");
                        continue;
                    }
                    if (!d.Kv.ContainsKey("center") || !d.Kv.ContainsKey("radius"))
                    {
                        errors.Add("Line " + d.Line + ": arc requires center=x,y,z and radius=<m>.");
                        continue;
                    }
                    bool hasStep = d.Kv.ContainsKey("step");
                    bool hasN = d.Kv.ContainsKey("n");
                    if (hasStep == hasN)
                    {
                        errors.Add("Line " + d.Line + ": arc requires exactly one of step=<deg> or n=<count>.");
                        continue;
                    }
                    var center = GetVec3(d, "center", Vector3.zero, errors);
                    float radius = GetFloat(d, "radius", 0f, errors);
                    float fromDeg = GetFloat(d, "from", 0f, errors);
                    float toDeg = GetFloat(d, "to", 360f, errors);
                    string face = GetStr(d, "face", "center");
                    if (face != "center" && face != "out" && face != "tangent" && face != "none")
                    {
                        errors.Add("Line " + d.Line + ": arc face must be center, out, tangent or none (got '" + face + "').");
                        continue;
                    }
                    if (radius <= 0f)
                    {
                        errors.Add("Line " + d.Line + ": arc radius must be > 0.");
                        continue;
                    }
                    var angles = new List<float>();
                    if (hasN)
                    {
                        int n = Mathf.RoundToInt(GetFloat(d, "n", 0f, errors));
                        if (n < 1 || n > 400)
                        {
                            errors.Add("Line " + d.Line + ": arc n must be 1..400 (got " + n + ").");
                            continue;
                        }
                        for (int k = 0; k < n; k++)
                            angles.Add(n == 1 ? fromDeg : fromDeg + (toDeg - fromDeg) * k / (n - 1));
                    }
                    else
                    {
                        float stepDeg = GetFloat(d, "step", 0f, errors);
                        if (stepDeg <= 0f || toDeg < fromDeg)
                        {
                            errors.Add("Line " + d.Line + ": arc step mode requires step > 0 and to >= from.");
                            continue;
                        }
                        int count = Mathf.FloorToInt((toDeg - fromDeg) / stepDeg + 0.0001f) + 1;
                        if (count > 400)
                        {
                            errors.Add("Line " + d.Line + ": arc would create " + count + " copies (limit 400).");
                            continue;
                        }
                        for (int k = 0; k < count; k++)
                            angles.Add(fromDeg + stepDeg * k);
                    }
                    float srcRotY = rotYById[d.Id];
                    for (int k = 0; k < angles.Count; k++)
                    {
                        float a = angles[k];
                        float rad = a * Mathf.Deg2Rad;
                        var at = new Vector3(center.x + radius * Mathf.Sin(rad), center.y, center.z + radius * Mathf.Cos(rad));
                        float copyRotY = srcRotY;
                        if (face == "center") copyRotY = a + 180f;
                        else if (face == "out") copyRotY = a;
                        else if (face == "tangent") copyRotY = a + 90f;
                        var copy = new Def { Type = src.Type, Id = src.Id + "_a" + (k + 1), Line = d.Line };
                        foreach (var kv in src.Kv) copy.Kv[kv.Key] = kv.Value;
                        copy.Kv["at"] = FormatVec3(at);
                        copy.Kv["rotY"] = copyRotY.ToString(CultureInfo.InvariantCulture);
                        if (!ids.Add(copy.Id))
                        {
                            errors.Add("Line " + d.Line + ": duplicate id '" + copy.Id + "' (from arc).");
                            continue;
                        }
                        byId[copy.Id] = copy;
                        resolvedAt[copy.Id] = at;
                        rotYById[copy.Id] = copyRotY;
                        expanded.Add(copy);
                    }
                    continue;
                }

                string relId = GetStr(d, "rel", "");
                if (relId.Length > 0)
                {
                    Def relSrc;
                    if (!byId.TryGetValue(relId, out relSrc))
                    {
                        errors.Add("Line " + d.Line + ": rel target '" + relId + "' is not defined above this line.");
                        continue;
                    }
                    Vector3 offset = d.Kv.ContainsKey("at") ? GetVec3(d, "at", Vector3.zero, errors) : Vector3.zero;
                    Vector3 resolved = resolvedAt[relId] + RotateY(offset, rotYById[relId]);
                    d.Kv["at"] = FormatVec3(resolved);
                }

                if (!ids.Add(d.Id))
                {
                    errors.Add("Line " + d.Line + ": duplicate id '" + d.Id + "'.");
                    continue;
                }
                byId[d.Id] = d;
                resolvedAt[d.Id] = GetVec3(d, "at", Vector3.zero, errors);
                rotYById[d.Id] = GetFloat(d, "rotY", 0f, errors);
                expanded.Add(d);

                // per-type required values
                GetVec3(d, "at", Vector3.zero, errors);
                if (d.Type == "cube") GetVec3(d, "size", Vector3.one, errors);
                if (d.Type == "stairs" || d.Type == "door")
                {
                    var sz = GetVec3(d, "size", Vector3.one, errors);
                    if (!ProBuilderAvailable())
                        errors.Add("Line " + d.Line + ": type '" + d.Type + "' requires the ProBuilder package (com.unity.probuilder). Install it via Package Manager.");
                    if (d.Type == "stairs")
                    {
                        int steps = Mathf.RoundToInt(GetFloat(d, "steps", 5f, errors));
                        if (steps < 1 || steps > 200)
                            errors.Add("Line " + d.Line + ": stairs steps must be 1..200 (got " + steps + ").");
                        string sides = GetStr(d, "sides", "on");
                        if (sides != "on" && sides != "off" && sides != "true" && sides != "false")
                            errors.Add("Line " + d.Line + ": sides must be on or off (got '" + sides + "').");
                    }
                    else
                    {
                        float ledge = GetFloat(d, "ledge", 0.3f, errors);
                        float leg = GetFloat(d, "leg", 0.3f, errors);
                        if (ledge <= 0f || ledge >= sz.y)
                            errors.Add("Line " + d.Line + ": door ledge must be > 0 and < size height " + sz.y.ToString("0.###") + " (got " + ledge.ToString("0.###") + ").");
                        if (leg <= 0f || leg * 2f >= sz.x)
                            errors.Add("Line " + d.Line + ": door leg must be > 0 and leg*2 < size width " + sz.x.ToString("0.###") + " (got " + leg.ToString("0.###") + ").");
                    }
                }
                if (d.Type == "text")
                {
                    string content;
                    if (!d.Kv.TryGetValue("text", out content) || content.Length == 0)
                        errors.Add("Line " + d.Line + ": text requires text=\"...\" (quote it to include spaces).");
                    if (FindTmpFontAsset() == null)
                        errors.Add("Line " + d.Line + ": type 'text' requires a TextMesh Pro font asset in the project. One-time fix: Window > TextMeshPro > Import TMP Essential Resources, then Generate again. [diag: " + _tmpDiag + "]");
                    string align = GetStr(d, "align", "center");
                    if (align != "left" && align != "center" && align != "right")
                        errors.Add("Line " + d.Line + ": align must be left, center or right (got '" + align + "').");
                    var rectErrors = new List<string>();
                    GetRect(d, rectErrors);
                    for (int ri = 0; ri < rectErrors.Count; ri++) errors.Add(rectErrors[ri]);
                    if (d.Kv.ContainsKey("fs") && GetFloat(d, "fs", 0f, errors) <= 0f)
                        errors.Add("Line " + d.Line + ": fs (font size) must be > 0.");
                }
                if (d.Type == "vmirror")
                {
                    if (FindSdkType("VRC.SDK3.Components.VRCMirrorReflection") == null)
                        errors.Add("Line " + d.Line + ": type 'vmirror' requires the VRChat Worlds SDK (VRC_MirrorReflection not found).");
                    var sizeErrors = new List<string>();
                    GetSize2(d, sizeErrors);
                    for (int si = 0; si < sizeErrors.Count; si++) errors.Add(sizeErrors[si]);
                }
                if (d.Kv.ContainsKey("csend") || d.Kv.ContainsKey("ctag") || d.Kv.ContainsKey("cradius") || d.Kv.ContainsKey("cheight"))
                {
                    if (GetStr(d, "csend", "off") != "on")
                        errors.Add("Line " + d.Line + ": ctag=/cradius=/cheight= require csend=on.");
                    else
                    {
                        if (d.Type == "human" || d.Type == "spawn")
                            errors.Add("Line " + d.Line + ": csend=on is not supported on " + d.Type + ".");
                        if (FindSdkType("VRC.SDK3.Dynamics.Contact.Components.VRCContactSender") == null)
                            errors.Add("Line " + d.Line + ": csend=on requires the VRChat Worlds SDK (VRCContactSender not found).");
                        if (d.Kv.ContainsKey("cradius"))
                        {
                            float cr = GetFloat(d, "cradius", 0f, errors);
                            if (cr <= 0f || cr > 3f) errors.Add("Line " + d.Line + ": cradius must be in (0, 3] (got " + cr + ").");
                        }
                        if (d.Kv.ContainsKey("cheight"))
                        {
                            float ch = GetFloat(d, "cheight", 0f, errors);
                            if (ch <= 0f || ch > 6f) errors.Add("Line " + d.Line + ": cheight must be in (0, 6] (got " + ch + ").");
                        }
                    }
                }
                if (d.Type == "pedestal")
                {
                    string av = GetStr(d, "avatar", "");
                    if (av.Length == 0)
                        errors.Add("Line " + d.Line + ": pedestal requires avatar=avtr_... (the avatar blueprint ID).");
                    else if (!av.StartsWith("avtr_"))
                        errors.Add("Line " + d.Line + ": avatar must be a blueprint ID starting with 'avtr_' (got '" + av + "').");
                    if (FindSdkType("VRC.SDK3.Components.VRCAvatarPedestal") == null)
                        errors.Add("Line " + d.Line + ": type 'pedestal' requires the VRChat Worlds SDK (VRCAvatarPedestal not found).");
                }
                if (d.Type == "prefab")
                {
                    string path = GetStr(d, "path", "");
                    if (path.Length == 0)
                        errors.Add("Line " + d.Line + ": prefab requires path=Assets/.../X.prefab.");
                    else if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                        errors.Add("Line " + d.Line + ": prefab not found at '" + path + "'.");
                }
                string pickupKey = GetStr(d, "pickup", "off");
                string osyncKey = GetStr(d, "osync", "off");
                string kinKey = GetStr(d, "kinematic", "off");
                if (pickupKey != "on" && pickupKey != "off")
                    errors.Add("Line " + d.Line + ": pickup must be on or off (got '" + pickupKey + "').");
                if (osyncKey != "on" && osyncKey != "off")
                    errors.Add("Line " + d.Line + ": osync must be on or off (got '" + osyncKey + "').");
                if (kinKey != "on" && kinKey != "off")
                    errors.Add("Line " + d.Line + ": kinematic must be on or off (got '" + kinKey + "').");
                if (pickupKey == "on" || osyncKey == "on")
                {
                    if (d.Type == "human" || d.Type == "spawn")
                        errors.Add("Line " + d.Line + ": pickup/osync are not supported for human/spawn.");
                    if (pickupKey == "on" && FindSdkType("VRC.SDK3.Components.VRCPickup") == null)
                        errors.Add("Line " + d.Line + ": pickup=on requires the VRChat Worlds SDK (VRC_Pickup was not found).");
                    if (osyncKey == "on" && FindSdkType("VRC.SDK3.Components.VRCObjectSync") == null)
                        errors.Add("Line " + d.Line + ": osync=on requires the VRChat Worlds SDK (VRC_ObjectSync was not found).");
                    if (GetStr(d, "col", "on") == "off" && d.Type != "sphere")
                        errors.Add("Line " + d.Line + ": pickup/osync require a collider (col=off is not allowed).");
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
                case "stairs": return "wall";
                case "door": return "wall";
                case "spawn": return "spawn";
                case "text": return "";
                case "vmirror": return "";
                case "pedestal": return "prop";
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

            _sdkNotes.Clear();
            _tmpFontChecked = false;
            _tmpFontCache = null;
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
            if (_sdkNotes.Count > 0)
            {
                lines.Add("SDK components:");
                for (int i = 0; i < _sdkNotes.Count; i++) lines.Add(_sdkNotes[i]);
            }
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

        // ---------- VRChat SDK bridge (reflection; no hard dependency on the SDK) ----------

        private static System.Type FindSdkType(string fullName)
        {
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var t = asm.GetType(fullName);
                    if (t != null) return t;
                }
                catch { }
            }
            return null;
        }

        // Attaches the SDK components requested by pickup=/osync= (plus the
        // Rigidbody both of them need). Runs at generation time; the components
        // become part of the generated object, so re-generation stays idempotent.
        private void ApplySdkModifiers(GameObject go, Def d)
        {
            bool pickup = GetStr(d, "pickup", "off") == "on";
            bool osync = GetStr(d, "osync", "off") == "on";
            if (GetStr(d, "csend", "off") == "on") ApplyContactSender(go, d);
            if (!pickup && !osync) return;
            bool kinematic = GetStr(d, "kinematic", "off") == "on";

            if (go.GetComponent<Collider>() == null)
            {
                if (d.Type == "sphere") go.AddComponent<SphereCollider>();
                else go.AddComponent<BoxCollider>();
            }
            var rb = go.GetComponent<Rigidbody>();
            if (rb == null) rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = kinematic;

            var parts = new List<string>();
            if (pickup)
            {
                var t = FindSdkType("VRC.SDK3.Components.VRCPickup");
                if (t != null && go.GetComponent(t) == null) go.AddComponent(t);
                parts.Add("VRCPickup");
            }
            if (osync)
            {
                var t = FindSdkType("VRC.SDK3.Components.VRCObjectSync");
                if (t != null && go.GetComponent(t) == null) go.AddComponent(t);
                parts.Add("VRCObjectSync");
            }
            parts.Add(kinematic ? "Rigidbody (kinematic)" : "Rigidbody");
            _sdkNotes.Add("  " + d.Id + ": " + string.Join(", ", parts.ToArray()));
            Debug.Log("[ProtoLayout] SDK components on '" + d.Id + "': " + string.Join(", ", parts.ToArray()));
        }

        private static bool SetEnumMember(object target, string name, string enumName)
        {
            var t = target.GetType();
            var pr = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (pr != null && pr.CanWrite && pr.PropertyType.IsEnum) { pr.SetValue(target, Enum.Parse(pr.PropertyType, enumName), null); return true; }
            var fl = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (fl != null && fl.FieldType.IsEnum) { fl.SetValue(target, Enum.Parse(fl.FieldType, enumName)); return true; }
            return false;
        }

        // csend=on: attach a VRC Contact Sender. Sphere by default, Capsule
        // when cheight= is given. The shape is centered on the object's origin
        // (its foot-center); the component's Position offset stays zero.
        // Values are read back into the report note, so verification compares
        // what is actually on the component, not what was intended.
        private void ApplyContactSender(GameObject go, Def d)
        {
            var errors = new List<string>();
            var senderType = FindSdkType("VRC.SDK3.Dynamics.Contact.Components.VRCContactSender");
            if (senderType == null) return;
            var comp = go.GetComponent(senderType);
            if (comp == null) comp = go.AddComponent(senderType);
            var tags = new List<string>();
            var rawTags = GetStr(d, "ctag", "ProtoContact").Split(',');
            for (int i = 0; i < rawTags.Length; i++)
            {
                var tg = rawTags[i].Trim();
                if (tg.Length > 0) tags.Add(tg);
            }
            if (tags.Count == 0) tags.Add("ProtoContact");
            SetProp(comp, "collisionTags", tags);
            SetProp(comp, "radius", GetFloat(d, "cradius", 0.5f, errors));
            if (d.Kv.ContainsKey("cheight"))
            {
                SetProp(comp, "height", GetFloat(d, "cheight", 1f, errors));
                SetEnumMember(comp, "shapeType", "Capsule");
            }
            else SetEnumMember(comp, "shapeType", "Sphere");
            var backTags = GetProp(comp, "collisionTags") as List<string>;
            var backShape = GetProp(comp, "shapeType");
            var backRadius = GetProp(comp, "radius");
            _sdkNotes.Add("  " + d.Id + ": VRCContactSender (tags=" + (backTags != null ? string.Join("/", backTags.ToArray()) : "?") +
                ", shape=" + (backShape != null ? backShape.ToString() : "?") +
                ", radius=" + (backRadius is float ? ((float)backRadius).ToString("F2", CultureInfo.InvariantCulture) : "?") + ")");
            Debug.Log("[ProtoLayout] SDK components on '" + d.Id + "': VRCContactSender");
        }

        private Vector2 GetSize2(Def d, List<string> errors)
        {
            string s;
            if (!d.Kv.TryGetValue("size", out s)) return new Vector2(2f, 1.5f);
            var parts = s.Split(',');
            if (parts.Length != 2)
            {
                errors.Add("Line " + d.Line + ": size for this type must be w,h (got '" + s + "').");
                return new Vector2(2f, 1.5f);
            }
            float w, h;
            bool okW = TryEvalExpr(parts[0], d.Line, errors, out w);
            bool okH = TryEvalExpr(parts[1], d.Line, errors, out h);
            if (!okW || !okH || w <= 0f || h <= 0f)
            {
                errors.Add("Line " + d.Line + ": size values must be positive numbers (got '" + s + "').");
                return new Vector2(2f, 1.5f);
            }
            return new Vector2(w, h);
        }

        // VRChat mirror: a quad with an Unlit/Texture material (the mirror
        // component writes the reflection into _MainTex of the first material)
        // plus VRC_MirrorReflection, on the Water layer (the SDK prefab's
        // convention; Water is never rendered inside mirrors). Resolution and
        // other quality settings stay at the component defaults.
        private GameObject BuildMirror(Def d, Vector3 at, Quaternion rotation, bool colOn, List<string> warnings)
        {
            var errors = new List<string>();
            var mirrorType = FindSdkType("VRC.SDK3.Components.VRCMirrorReflection");
            if (mirrorType == null) { warnings.Add(d.Id + ": VRC_MirrorReflection not available."); return null; }
            var size = GetSize2(d, errors);
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = d.Id;
            go.transform.position = at + new Vector3(0f, size.y * 0.5f, 0f);
            go.transform.rotation = rotation;
            go.transform.localScale = new Vector3(size.x, size.y, 1f);
            if (!colOn) RemoveCollider(go);
            var shader = Shader.Find("Unlit/Texture");
            if (shader == null) shader = Shader.Find("Standard");
            var rend = go.GetComponent<MeshRenderer>();
            if (rend != null && shader != null)
            {
                var m = new Material(shader);
                m.name = "ProtoMirror";
                rend.sharedMaterial = m;
            }
            var comp = go.AddComponent(mirrorType);
            SetProp(comp, "m_ReflectLayers", new LayerMask { value = -1 });
            int water = LayerMask.NameToLayer("Water");
            if (water >= 0) go.layer = water;
            _sdkNotes.Add("  " + d.Id + ": VRCMirrorReflection");
            return go;
        }

        // ---------- TextMesh Pro bridge (reflection; no hard dependency) ----------

        private UnityEngine.Object _tmpFontCache;
        private bool _tmpFontChecked;
        private string _tmpDiag = "";

        // Resolution order: (1) any TMP_FontAsset in the asset database
        // (LiberationSans preferred), (2) the well-known package / Essentials
        // paths, (3) the TMP Settings asset's default font. Every stage writes
        // to _tmpDiag so a failure message says exactly what was found.
        private UnityEngine.Object FindTmpFontAsset()
        {
            if (_tmpFontChecked) return _tmpFontCache;
            _tmpFontChecked = true;
            _tmpFontCache = null;
            var diag = new System.Text.StringBuilder();
            var fontType = FindSdkType("TMPro.TMP_FontAsset");
            diag.Append("fontType=").Append(fontType != null ? "found" : "MISSING");
            if (fontType != null)
            {
                var guids = AssetDatabase.FindAssets("t:" + fontType.Name);
                diag.Append(", fontAssets=").Append(guids.Length);
                UnityEngine.Object first = null;
                for (int i = 0; i < guids.Length; i++)
                {
                    var asset = AssetDatabase.LoadAssetAtPath(AssetDatabase.GUIDToAssetPath(guids[i]), fontType);
                    if (asset == null) continue;
                    if (first == null) first = asset;
                    if (asset.name.IndexOf("LiberationSans", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _tmpFontCache = asset;
                        _tmpDiag = diag.ToString();
                        return _tmpFontCache;
                    }
                }
                if (first != null)
                {
                    _tmpFontCache = first;
                    _tmpDiag = diag.ToString();
                    return _tmpFontCache;
                }
                var knownPaths = new[]
                {
                    "Packages/com.unity.textmeshpro/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset",
                    "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset",
                };
                for (int i = 0; i < knownPaths.Length; i++)
                {
                    var asset = AssetDatabase.LoadAssetAtPath(knownPaths[i], fontType);
                    if (asset != null)
                    {
                        diag.Append(", knownPath[").Append(i).Append("]=hit");
                        _tmpFontCache = asset;
                        _tmpDiag = diag.ToString();
                        return _tmpFontCache;
                    }
                }
                diag.Append(", knownPath=miss");
                var settingsType = FindSdkType("TMPro.TMP_Settings");
                if (settingsType != null)
                {
                    var sguids = AssetDatabase.FindAssets("t:" + settingsType.Name);
                    diag.Append(", settingsAssets=").Append(sguids.Length);
                    for (int i = 0; i < sguids.Length; i++)
                    {
                        var settings = AssetDatabase.LoadAssetAtPath(AssetDatabase.GUIDToAssetPath(sguids[i]), settingsType);
                        if (settings == null) continue;
                        var df = GetProp(settings, "defaultFontAsset");
                        if (df != null)
                        {
                            _tmpFontCache = df as UnityEngine.Object;
                            _tmpDiag = diag.ToString();
                            return _tmpFontCache;
                        }
                    }
                }
            }
            _tmpDiag = diag.ToString();
            return null;
        }

        private static bool SetProp(object target, string name, object value)
        {
            var t = target.GetType();
            var pr = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (pr != null && pr.CanWrite) { pr.SetValue(target, value, null); return true; }
            var fl = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (fl != null) { fl.SetValue(target, value); return true; }
            return false;
        }

        private static object GetProp(object target, string name)
        {
            var t = target.GetType();
            var pr = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (pr != null && pr.CanRead) return pr.GetValue(target, null);
            var fl = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (fl != null) return fl.GetValue(target);
            return null;
        }

        private Vector2 GetRect(Def d, List<string> errors)
        {
            string s;
            if (!d.Kv.TryGetValue("rect", out s)) return new Vector2(2f, 1f);
            var parts = s.Split(',');
            if (parts.Length != 2)
            {
                errors.Add("Line " + d.Line + ": rect must be w,h (got '" + s + "').");
                return new Vector2(2f, 1f);
            }
            float w, h;
            bool okW = TryEvalExpr(parts[0], d.Line, errors, out w);
            bool okH = TryEvalExpr(parts[1], d.Line, errors, out h);
            if (!okW || !okH || w <= 0f || h <= 0f)
            {
                errors.Add("Line " + d.Line + ": rect values must be positive numbers (got '" + s + "').");
                return new Vector2(2f, 1f);
            }
            return new Vector2(w, h);
        }

        private GameObject BuildText(Def d, Vector3 at, Quaternion rotation, List<string> warnings)
        {
            var errors = new List<string>();
            var tmpType = FindSdkType("TMPro.TextMeshPro");
            var font = FindTmpFontAsset();
            if (tmpType == null || font == null) { warnings.Add(d.Id + ": TextMesh Pro / font asset not available."); return null; }
            var go = new GameObject(d.Id);
            var comp = go.AddComponent(tmpType);
            SetProp(comp, "font", font);
            var fontMat = GetProp(font, "material");
            if (fontMat != null) SetProp(comp, "fontSharedMaterial", fontMat);
            string content;
            if (!d.Kv.TryGetValue("text", out content)) content = "";
            SetProp(comp, "text", content);
            var rect = GetRect(d, errors);
            var rt = go.GetComponent<RectTransform>();
            if (rt != null) rt.sizeDelta = rect;
            string fsStr;
            if (d.Kv.TryGetValue("fs", out fsStr))
            {
                SetProp(comp, "enableAutoSizing", false);
                SetProp(comp, "fontSize", GetFloat(d, "fs", rect.y, errors));
            }
            else
            {
                SetProp(comp, "enableAutoSizing", true);
                SetProp(comp, "fontSizeMin", 0.05f);
                SetProp(comp, "fontSizeMax", rect.y);
            }
            var alignType = FindSdkType("TMPro.TextAlignmentOptions");
            if (alignType != null)
            {
                string align = GetStr(d, "align", "center");
                string enumName = align == "left" ? "Left" : (align == "right" ? "Right" : "Center");
                SetProp(comp, "alignment", Enum.Parse(alignType, enumName));
            }
            go.transform.position = at + new Vector3(0f, rect.y * 0.5f, 0f);
            go.transform.rotation = rotation;
            // Build the mesh now so the report's renderer bounds are real.
            var fm = tmpType.GetMethod("ForceMeshUpdate", BindingFlags.Public | BindingFlags.Instance, null, new System.Type[0], null);
            if (fm != null) fm.Invoke(comp, null);
            return go;
        }

        // ---------- ProBuilder bridge (reflection; no hard dependency on the package) ----------

        private static System.Type s_PbShapeGenerator;
        private static System.Type s_PbPivotLocation;
        private static bool s_PbChecked;

        private static bool ProBuilderAvailable()
        {
            if (!s_PbChecked)
            {
                s_PbChecked = true;
                s_PbShapeGenerator = System.Type.GetType("UnityEngine.ProBuilder.ShapeGenerator, Unity.ProBuilder");
                if (s_PbShapeGenerator == null)
                {
                    foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
                    {
                        var t = asm.GetType("UnityEngine.ProBuilder.ShapeGenerator");
                        if (t != null) { s_PbShapeGenerator = t; break; }
                    }
                }
                if (s_PbShapeGenerator != null)
                    s_PbPivotLocation = s_PbShapeGenerator.Assembly.GetType("UnityEngine.ProBuilder.PivotLocation");
            }
            return s_PbShapeGenerator != null && s_PbPivotLocation != null;
        }

        private static void InvokeOptional(object target, string name)
        {
            foreach (var m in target.GetType().GetMethods())
            {
                if (m.Name != name) continue;
                var ps = m.GetParameters();
                var args = new object[ps.Length];
                bool ok = true;
                for (int k = 0; k < ps.Length; k++)
                {
                    if (ps[k].HasDefaultValue) args[k] = ps[k].DefaultValue;
                    else { ok = false; break; }
                }
                if (!ok) continue;
                m.Invoke(target, args);
                return;
            }
        }

        private GameObject BuildShape(Def d, Vector3 at, float rotX, float rotY, float rotZ, bool colOn, Material mat, List<string> warnings)
        {
            var errors = new List<string>();
            if (!ProBuilderAvailable()) { warnings.Add(d.Id + ": ProBuilder package not available."); return null; }
            object pivot = System.Enum.Parse(s_PbPivotLocation, "Center");
            Component comp = null;
            var size = GetVec3(d, "size", Vector3.one, errors);
            if (d.Type == "stairs")
            {
                int steps = Mathf.Max(1, Mathf.RoundToInt(GetFloat(d, "steps", 5f, errors)));
                string sv = GetStr(d, "sides", "on");
                bool sides = sv != "off" && sv != "false";
                var m = s_PbShapeGenerator.GetMethod("GenerateStair", new System.Type[] { s_PbPivotLocation, typeof(Vector3), typeof(int), typeof(bool) });
                if (m == null) { warnings.Add(d.Id + ": ShapeGenerator.GenerateStair not found."); return null; }
                comp = (Component)m.Invoke(null, new object[] { pivot, size, steps, sides });
            }
            else
            {
                float ledge = GetFloat(d, "ledge", 0.3f, errors);
                float leg = GetFloat(d, "leg", 0.3f, errors);
                var m = s_PbShapeGenerator.GetMethod("GenerateDoor", new System.Type[] { s_PbPivotLocation, typeof(float), typeof(float), typeof(float), typeof(float), typeof(float) });
                if (m == null) { warnings.Add(d.Id + ": ShapeGenerator.GenerateDoor not found."); return null; }
                comp = (Component)m.Invoke(null, new object[] { pivot, size.x, size.y, ledge, leg, size.z });
            }
            if (comp == null) { warnings.Add(d.Id + ": ProBuilder shape generation returned null."); return null; }
            var go = comp.gameObject;
            go.name = d.Id;
            InvokeOptional(comp, "ToMesh");
            InvokeOptional(comp, "Refresh");
            go.transform.position = at;
            go.transform.rotation = Quaternion.Euler(rotX, rotY, rotZ);
            ApplyMat(go, mat);
            var rend = go.GetComponent<Renderer>();
            if (rend != null)
            {
                // Normalize to the foot-center convention using the actual mesh bounds,
                // independent of the shape's own pivot placement.
                var b = rend.bounds;
                var foot = new Vector3(b.center.x, b.min.y, b.center.z);
                go.transform.position += (at - foot);
            }
            if (colOn && go.GetComponent<Collider>() == null)
            {
                var mc = go.AddComponent<MeshCollider>();
                var mf = go.GetComponent<MeshFilter>();
                if (mf != null) mc.sharedMesh = mf.sharedMesh;
            }
            string matKey = GetStr(d, "mat", DefaultMatFor(d.Type));
            if (matKey == "floor" || matKey == "wall") go.isStatic = true;
            return go;
        }

        private GameObject BuildObject(Def d, List<string> warnings)
        {
            var errors = new List<string>();
            var at = GetVec3(d, "at", Vector3.zero, errors);
            float rotY = GetFloat(d, "rotY", 0f, errors);
            float rotX = GetFloat(d, "rotX", 0f, errors);
            float rotZ = GetFloat(d, "rotZ", 0f, errors);
            var rotation = Quaternion.Euler(rotX, rotY, rotZ);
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
                    go.transform.rotation = rotation;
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
                    go.transform.rotation = rotation;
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
                    go.transform.rotation = rotation;
                    float s = GetFloat(d, "scale", 1f, errors);
                    if (Mathf.Abs(s - 1f) > 0.0001f) go.transform.localScale = go.transform.localScale * s;
                    if (!colOn)
                    {
                        // col=off on a prefab removes every Collider in the
                        // instance hierarchy (the prefab may carry colliders
                        // on its children, not just the root). col=on keeps
                        // the prefab's own colliders exactly as authored.
                        foreach (var c in go.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
                    }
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
                    go.transform.rotation = rotation;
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
                    go.transform.rotation = rotation;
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
                case "pedestal":
                {
                    go = new GameObject(d.Id);
                    go.transform.position = at;
                    go.transform.rotation = rotation;
                    var baseCyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    baseCyl.name = d.Id + "_base";
                    baseCyl.transform.SetParent(go.transform, false);
                    baseCyl.transform.localPosition = new Vector3(0f, 0.06f, 0f);
                    baseCyl.transform.localScale = new Vector3(0.9f, 0.06f, 0.9f);
                    if (!colOn) RemoveCollider(baseCyl);
                    var place = new GameObject(d.Id + "_place");
                    place.transform.SetParent(go.transform, false);
                    place.transform.localPosition = new Vector3(0f, 0.12f, 0f);
                    ApplyMat(go, mat);
                    var pedType = FindSdkType("VRC.SDK3.Components.VRCAvatarPedestal");
                    if (pedType != null)
                    {
                        var comp = go.AddComponent(pedType);
                        SetProp(comp, "blueprintId", GetStr(d, "avatar", ""));
                        SetProp(comp, "Placement", place.transform);
                        SetProp(comp, "ChangeAvatarsOnUse", true);
                        var backId = GetProp(comp, "blueprintId") as string;
                        var backPlace = GetProp(comp, "Placement") as Transform;
                        _sdkNotes.Add("  " + d.Id + ": VRCAvatarPedestal (blueprintId=" + (backId ?? "?") + ", placement=" + (backPlace != null ? backPlace.name : "?") + ")");
                    }
                    break;
                }
                case "text":
                {
                    go = BuildText(d, at, rotation, warnings);
                    break;
                }
                case "vmirror":
                {
                    bool mirrorCol = GetStr(d, "col", "off") == "on";
                    go = BuildMirror(d, at, rotation, mirrorCol, warnings);
                    break;
                }
                case "stairs":
                case "door":
                {
                    go = BuildShape(d, at, rotX, rotY, rotZ, colOn, mat, warnings);
                    break;
                }
            }
            if (go != null) ApplySdkModifiers(go, d);
            return go;
        }

        // Scene Descriptor link: the descriptor is a scene singleton and lives
        // OUTSIDE the generated root (Clear / Bake never remove it). Finds the
        // VRC_SceneDescriptor in the scene, or creates one on a new root-level
        // object named ProtoSceneDescriptor, then points its Spawns array at
        // the generated spawn objects, in definition order. All other
        // descriptor settings are left unchanged. Re-run after Generate when
        // the spawn set changes (a Clear leaves stale references behind).
        private void LinkSceneDescriptor()
        {
            _report = "";
            var descType = FindSdkType("VRC.SDK3.Components.VRCSceneDescriptor");
            if (descType == null) { _report = "ERROR: VRC_SceneDescriptor not found. This action requires the VRChat Worlds SDK."; return; }
            if (_definition == null) { _report = "ERROR: No definition file selected."; return; }

            var errors = new List<string>();
            var defs = Parse(_definition.text, errors);
            ValidateAndExpand(defs, errors);
            if (errors.Count > 0)
            {
                _report = "VALIDATION FAILED (" + errors.Count + " error(s)). Scene was NOT modified.\n" + string.Join("\n", errors.ToArray());
                Debug.LogError("[ProtoLayout] " + _report);
                return;
            }
            var root = FindRoot();
            if (root == null) { _report = "ERROR: No generated objects found. Press Generate first."; return; }

            var markers = root.GetComponentsInChildren<ProtoLayoutMarker>(true);
            var byId = new Dictionary<string, Transform>();
            for (int i = 0; i < markers.Length; i++) byId[markers[i].specId] = markers[i].transform;
            var spawnTransforms = new List<Transform>();
            var spawnIds = new List<string>();
            var missing = new List<string>();
            for (int i = 0; i < defs.Count; i++)
            {
                if (defs[i].Type != "spawn") continue;
                Transform t;
                if (byId.TryGetValue(defs[i].Id, out t)) { spawnTransforms.Add(t); spawnIds.Add(defs[i].Id); }
                else missing.Add(defs[i].Id);
            }
            if (spawnTransforms.Count == 0)
            {
                _report = "ERROR: No generated spawn objects to link." + (missing.Count > 0 ? " Definition spawns not in the scene: " + string.Join(", ", missing.ToArray()) + ". Press Generate first." : " The definition file has no spawn lines.");
                return;
            }

            var existing = UnityEngine.Object.FindObjectsOfType(descType);
            Component desc = existing.Length > 0 ? (Component)existing[0] : null;
            bool created = false;
            if (desc == null)
            {
                var goNew = new GameObject("ProtoSceneDescriptor");
                Undo.RegisterCreatedObjectUndo(goNew, "ProtoLayout Scene Descriptor");
                desc = goNew.AddComponent(descType);
                created = true;
            }
            Undo.RecordObject(desc, "ProtoLayout Link Spawns");
            if (!SetProp(desc, "spawns", spawnTransforms.ToArray()))
            {
                _report = "ERROR: Could not set the 'spawns' array on the Scene Descriptor.";
                return;
            }
            EditorUtility.SetDirty(desc);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            var readBack = GetProp(desc, "spawns") as Transform[];
            var sb = new System.Text.StringBuilder();
            sb.Append(created ? "Scene Descriptor created on 'ProtoSceneDescriptor'." : "Scene Descriptor found on '" + desc.gameObject.name + "'.");
            if (existing.Length > 1) sb.Append("\nWARNING: ").Append(existing.Length).Append(" Scene Descriptors exist in the scene; linked the first one found.");
            sb.Append("\nLinked ").Append(spawnTransforms.Count).Append(" spawn(s): ").Append(string.Join(", ", spawnIds.ToArray()));
            sb.Append("\nRead-back Spawns count: ").Append(readBack != null ? readBack.Length : -1);
            if (missing.Count > 0) sb.Append("\nWARNING: not generated (press Generate, then link again): ").Append(string.Join(", ", missing.ToArray()));
            sb.Append("\nSpawn Order and other descriptor settings were left unchanged.");
            _report = sb.ToString();
            Debug.Log("[ProtoLayout] " + _report);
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
