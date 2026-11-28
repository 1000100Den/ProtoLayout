using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ProtoLayout.Editor
{
    /// <summary>
    /// ProtoLayout Gimmick Generator v0 - text definition -> VRChat gimmick wiring.
    /// Plan B (see docs/gimmick-dsl-study.md): separate generator that shares the
    /// conventions of the layout generator (line format, all-errors validation with
    /// line numbers, summary report) but owns the UdonSharp / VRChat SDK semantics.
    ///
    /// Definition format (one gimmick per line), file: vrc-gimmicks.txt
    ///   gimmick &lt;id&gt; on=interact src=&lt;layoutId&gt; target=&lt;layoutId&gt; do=toggle-active
    ///
    /// v0 supports exactly one pattern: interact on src toggles target's active
    /// state, synchronized with a synced bool (ManualSync). src and target are
    /// layout object ids (resolved via ProtoLayoutMarker.specId, fallback: name).
    /// src and target must differ: an object that deactivates itself can no
    /// longer receive Interact to come back.
    ///
    /// This file has NO hard dependency on the VRChat SDK or UdonSharp: all
    /// UdonSharp calls go through reflection, so this generator compiles in any
    /// project and reports a validation error when UdonSharp is unavailable.
    /// The UdonSharp script (ProtoToggleInteract) is written from the embedded
    /// template on first Apply, then wiring happens on the next Apply after
    /// Unity has compiled it (two-step flow, reported in the window).
    /// </summary>
    public class ProtoGimmickGenerator : EditorWindow
    {
        private const string ScriptAssetPath = "Assets/ProtoLayout/Udon/ProtoToggleInteract.cs";
        private const string ProgramAssetPath = "Assets/ProtoLayout/Udon/ProtoToggleInteract.asset";
        private const string ScriptClassName = "ProtoToggleInteract";

        private TextAsset _definition;
        private string _report = "";
        private Vector2 _scroll;

        [MenuItem("Tools/ProtoLayout/Gimmick Generator Window")]
        public static void Open()
        {
            GetWindow<ProtoGimmickGenerator>("ProtoLayout Gimmicks");
        }

        private void OnEnable()
        {
            if (_definition == null)
                _definition = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/ProtoLayout/Definitions/vrc-gimmicks.txt");
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("ProtoLayout Gimmick Generator v0 (VRChat / UdonSharp)", EditorStyles.boldLabel);
            _definition = (TextAsset)EditorGUILayout.ObjectField("Definition (vrc-gimmicks.txt)", _definition, typeof(TextAsset), false);
            EditorGUILayout.HelpBox("Pattern v0: gimmick <id> on=interact src=<layoutId> target=<layoutId> do=toggle-active\nGenerate the layout first, then Apply. First Apply may only write the UdonSharp script; Apply again after compilation finishes.", MessageType.Info);
            GUI.enabled = _definition != null;
            if (GUILayout.Button("Apply Gimmicks")) Apply();
            GUI.enabled = true;
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.TextArea(_report, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        // ---------- definition model ----------

        private class GimmickDef
        {
            public string Id;
            public int Line;
            public string Src;
            public string Target;
        }

        private static List<string> SplitLine(string line)
        {
            var tokens = new List<string>();
            bool inQuote = false;
            var cur = new System.Text.StringBuilder();
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (ch == '"') { inQuote = !inQuote; cur.Append(ch); continue; }
                if (!inQuote && (ch == ' ' || ch == '\t'))
                {
                    if (cur.Length > 0) { tokens.Add(cur.ToString()); cur.Length = 0; }
                    continue;
                }
                cur.Append(ch);
            }
            if (cur.Length > 0) tokens.Add(cur.ToString());
            return tokens;
        }

        private List<GimmickDef> Parse(string text, List<string> errors)
        {
            var defs = new List<GimmickDef>();
            var seenIds = new HashSet<string>();
            var seenSrc = new HashSet<string>();
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int li = 0; li < lines.Length; li++)
            {
                string raw = lines[li].Trim();
                if (raw.Length == 0 || raw.StartsWith("#")) continue;
                int lineNo = li + 1;
                var tokens = SplitLine(raw);
                if (tokens.Count < 2 || tokens[0] != "gimmick")
                {
                    errors.Add("Line " + lineNo + ": expected 'gimmick <id> key=value ...'.");
                    continue;
                }
                var d = new GimmickDef { Id = tokens[1], Line = lineNo };
                var kv = new Dictionary<string, string>();
                bool bad = false;
                for (int ti = 2; ti < tokens.Count; ti++)
                {
                    int eq = tokens[ti].IndexOf('=');
                    if (eq <= 0) { errors.Add("Line " + lineNo + ": token '" + tokens[ti] + "' is not key=value."); bad = true; continue; }
                    kv[tokens[ti].Substring(0, eq)] = tokens[ti].Substring(eq + 1);
                }
                if (bad) continue;
                foreach (var key in kv.Keys)
                {
                    if (key != "on" && key != "src" && key != "target" && key != "do")
                        errors.Add("Line " + lineNo + ": unknown key '" + key + "' (v0 keys: on, src, target, do).");
                }
                string on, doAct;
                if (!kv.TryGetValue("on", out on) || on != "interact")
                    errors.Add("Line " + lineNo + ": on=interact is required (v0 supports interact only).");
                if (!kv.TryGetValue("do", out doAct) || doAct != "toggle-active")
                    errors.Add("Line " + lineNo + ": do=toggle-active is required (v0 supports toggle-active only).");
                if (!kv.TryGetValue("src", out d.Src) || d.Src.Length == 0)
                    errors.Add("Line " + lineNo + ": src=<layoutId> is required.");
                if (!kv.TryGetValue("target", out d.Target) || d.Target.Length == 0)
                    errors.Add("Line " + lineNo + ": target=<layoutId> is required.");
                if (d.Src != null && d.Src == d.Target)
                    errors.Add("Line " + lineNo + ": src and target must differ (a deactivated object cannot receive Interact to come back).");
                if (!seenIds.Add(d.Id))
                    errors.Add("Line " + lineNo + ": duplicate gimmick id '" + d.Id + "'.");
                if (d.Src != null && d.Src.Length > 0 && !seenSrc.Add(d.Src))
                    errors.Add("Line " + lineNo + ": src '" + d.Src + "' is already used by another gimmick (v0: one gimmick per src).");
                defs.Add(d);
            }
            return defs;
        }

        // ---------- scene resolution ----------

        private Dictionary<string, GameObject> BuildSceneIdMap()
        {
            var map = new Dictionary<string, GameObject>();
            var markers = Resources.FindObjectsOfTypeAll<ProtoLayoutMarker>();
            for (int i = 0; i < markers.Length; i++)
            {
                var m = markers[i];
                if (m == null || !m.gameObject.scene.IsValid()) continue;
                if (!string.IsNullOrEmpty(m.specId) && !map.ContainsKey(m.specId))
                    map[m.specId] = m.gameObject;
            }
            var all = Resources.FindObjectsOfTypeAll<GameObject>();
            for (int i = 0; i < all.Length; i++)
            {
                var go = all[i];
                if (go == null || !go.scene.IsValid()) continue;
                if ((go.hideFlags & HideFlags.HideInHierarchy) != 0) continue;
                if (!map.ContainsKey(go.name)) map[go.name] = go;
            }
            return map;
        }

        // ---------- UdonSharp reflection bridge ----------

        private static Type FindType(string fullName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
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

        private static Type FindTypeByName(string simpleName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch { continue; }
                for (int i = 0; i < types.Length; i++)
                    if (types[i].Name == simpleName) return types[i];
            }
            return null;
        }

        private static bool UdonSharpAvailable()
        {
            return FindType("UdonSharp.UdonSharpBehaviour") != null;
        }

        private static Component AddProxy(GameObject go, Type scriptType, List<string> errors)
        {
            // Preferred: UdonSharpEditor.UdonSharpUndo.AddComponent<T>(go) (undoable, official API).
            var undoType = FindType("UdonSharpEditor.UdonSharpUndo");
            if (undoType != null)
            {
                foreach (var m in undoType.GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (m.Name != "AddComponent" || !m.IsGenericMethodDefinition) continue;
                    var ps = m.GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType == typeof(GameObject))
                        return (Component)m.MakeGenericMethod(scriptType).Invoke(null, new object[] { go });
                }
            }
            // Fallback: GameObject.AddUdonSharpComponent<T>() extension.
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch { continue; }
                for (int ti = 0; ti < types.Length; ti++)
                {
                    var t = types[ti];
                    if (t.Namespace != "UdonSharpEditor") continue;
                    foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Static))
                    {
                        if (m.Name != "AddUdonSharpComponent" || !m.IsGenericMethodDefinition) continue;
                        var ps = m.GetParameters();
                        if (ps.Length == 1 && ps[0].ParameterType == typeof(GameObject))
                            return (Component)m.MakeGenericMethod(scriptType).Invoke(null, new object[] { go });
                    }
                }
            }
            errors.Add("UdonSharp editor API (UdonSharpUndo.AddComponent / AddUdonSharpComponent) was not found.");
            return null;
        }

        private static bool ApplyProxyModifications(Component proxy, List<string> errors)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch { continue; }
                for (int ti = 0; ti < types.Length; ti++)
                {
                    var t = types[ti];
                    if (t.Namespace != "UdonSharpEditor") continue;
                    foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Static))
                    {
                        if (m.Name != "ApplyProxyModifications") continue;
                        var ps = m.GetParameters();
                        if (ps.Length == 1 && ps[0].ParameterType.IsInstanceOfType(proxy))
                        {
                            m.Invoke(null, new object[] { proxy });
                            return true;
                        }
                    }
                }
            }
            errors.Add("ApplyProxyModifications was not found in UdonSharpEditor.");
            return false;
        }

        // A U# script written straight to disk never gets its UdonSharpProgramAsset
        // automatically (only the Assets > Create > U# Script flow creates the pair).
        // Without it, AddUdonSharpComponent produces a behaviour whose Program Source
        // is empty ("Unable to find valid U# program asset associated with script").
        // So the generator creates the paired asset itself: same folder, same
        // basename, sourceCsScript linked to the script's MonoScript.
        private bool EnsureProgramAsset(List<string> errors, out bool created)
        {
            created = false;
            var paType = FindType("UdonSharp.UdonSharpProgramAsset");
            if (paType == null) { errors.Add("UdonSharp.UdonSharpProgramAsset type was not found."); return false; }
            var mono = AssetDatabase.LoadAssetAtPath<MonoScript>(ScriptAssetPath);
            if (mono == null) { errors.Add("MonoScript not found at " + ScriptAssetPath + "."); return false; }

            var guids = AssetDatabase.FindAssets("t:" + paType.Name);
            for (int i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var asset = AssetDatabase.LoadAssetAtPath(path, paType);
                if (asset == null) continue;
                var so = new SerializedObject(asset);
                var prop = so.FindProperty("sourceCsScript");
                if (prop != null && prop.objectReferenceValue == mono)
                {
                    Debug.Log("[ProtoGimmick] program asset found: " + path);
                    return true;
                }
            }

            var inst = ScriptableObject.CreateInstance(paType);
            var nso = new SerializedObject(inst);
            var nprop = nso.FindProperty("sourceCsScript");
            if (nprop == null)
            {
                errors.Add("UdonSharpProgramAsset has no 'sourceCsScript' property; cannot link the script.");
                DestroyImmediate(inst);
                return false;
            }
            nprop.objectReferenceValue = mono;
            nso.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(inst, ProgramAssetPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            created = true;
            Debug.Log("[ProtoGimmick] program asset created: " + ProgramAssetPath);
            return true;
        }

        private Component GetBackingUdonBehaviour(Component proxy, GameObject go)
        {
            var utilType = FindType("UdonSharpEditor.UdonSharpEditorUtility");
            if (utilType != null)
            {
                foreach (var m in utilType.GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (m.Name != "GetUdonBehaviour") continue;
                    var ps = m.GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType.IsInstanceOfType(proxy))
                        return (Component)m.Invoke(null, new object[] { proxy });
                }
            }
            var ubType = FindType("VRC.Udon.UdonBehaviour");
            if (ubType != null) return go.GetComponent(ubType);
            return null;
        }

        private static bool HasProgramSource(Component udonBehaviour)
        {
            if (udonBehaviour == null) return false;
            var so = new SerializedObject(udonBehaviour);
            var prop = so.FindProperty("programSource");
            if (prop == null) prop = so.FindProperty("ProgramSource");
            if (prop == null) return true; // cannot tell; assume fine
            return prop.objectReferenceValue != null;
        }

        private void DestroyProxy(Component proxy)
        {
            var utilType = FindType("UdonSharpEditor.UdonSharpEditorUtility");
            if (utilType != null)
            {
                foreach (var m in utilType.GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (m.Name != "DestroyImmediate") continue;
                    var ps = m.GetParameters();
                    if (ps.Length == 1 && ps[0].ParameterType.IsInstanceOfType(proxy))
                    {
                        m.Invoke(null, new object[] { proxy });
                        return;
                    }
                }
            }
            DestroyImmediate(proxy);
        }

        // ---------- the UdonSharp template ----------

        private const string ScriptTemplate =
@"using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Generated by ProtoLayout Gimmick Generator v0. Do not edit the generated
// wiring by hand; change the definition file (vrc-gimmicks.txt) instead.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ProtoToggleInteract : UdonSharpBehaviour
{
    public GameObject target;

    [UdonSynced]
    private bool _stateOn = true;

    private void Start()
    {
        ApplyState();
    }

    public override void Interact()
    {
        Networking.SetOwner(Networking.LocalPlayer, gameObject);
        _stateOn = !_stateOn;
        ApplyState();
        RequestSerialization();
    }

    public override void OnDeserialization()
    {
        ApplyState();
    }

    private void ApplyState()
    {
        if (target != null) target.SetActive(_stateOn);
    }
}
";

        // ---------- apply ----------

        private void Apply()
        {
            var errors = new List<string>();
            var defs = Parse(_definition.text, errors);
            if (defs.Count == 0 && errors.Count == 0)
                errors.Add("No gimmick definitions found.");
            if (!UdonSharpAvailable())
                errors.Add("UdonSharp is not available in this project. Use a VRChat Worlds SDK project (SDK 3.10.6).");
            if (errors.Count > 0) { ShowReport("VALIDATION FAILED - nothing was changed.", errors, null); return; }

            var sceneMap = BuildSceneIdMap();
            foreach (var d in defs)
            {
                if (!sceneMap.ContainsKey(d.Src))
                    errors.Add("Line " + d.Line + ": src '" + d.Src + "' was not found in the scene (generate the layout first).");
                if (!sceneMap.ContainsKey(d.Target))
                    errors.Add("Line " + d.Line + ": target '" + d.Target + "' was not found in the scene (generate the layout first).");
            }
            if (errors.Count > 0) { ShowReport("VALIDATION FAILED - nothing was changed.", errors, null); return; }

            // Two-step flow: make sure the UdonSharp script asset exists and is compiled.
            if (!File.Exists(ScriptAssetPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ScriptAssetPath));
                File.WriteAllText(ScriptAssetPath, ScriptTemplate);
                AssetDatabase.Refresh();
                _report = "STEP 1 DONE: wrote " + ScriptAssetPath + "\nUnity is compiling it (and UdonSharp creates its program asset). Wait for compilation to finish, then press Apply again.";
                Debug.Log("[ProtoGimmick] " + _report);
                return;
            }
            var scriptType = FindTypeByName(ScriptClassName);
            if (scriptType == null)
            {
                _report = "WAITING: " + ScriptAssetPath + " exists but the type " + ScriptClassName + " is not compiled yet. Wait for compilation, then press Apply again. If this persists, check the Console for UdonSharp errors.";
                Debug.Log("[ProtoGimmick] " + _report);
                return;
            }

            bool paCreated;
            if (!EnsureProgramAsset(errors, out paCreated))
            {
                ShowReport("APPLY FAILED - program asset could not be prepared.", errors, null);
                return;
            }
            if (paCreated)
            {
                _report = "STEP 2 DONE: created the U# program asset " + ProgramAssetPath + " (a script written to disk does not get one automatically). Wait for compilation to finish, then press Apply again to wire the gimmicks.";
                Debug.Log("[ProtoGimmick] " + _report);
                return;
            }

            var applied = new List<string>();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("ProtoLayout Gimmicks");
            foreach (var d in defs)
            {
                var srcGo = sceneMap[d.Src];
                var targetGo = sceneMap[d.Target];
                var proxy = srcGo.GetComponent(scriptType);
                if (proxy != null)
                {
                    var backing = GetBackingUdonBehaviour(proxy, srcGo);
                    if (!HasProgramSource(backing))
                    {
                        Debug.Log("[ProtoGimmick] " + d.Id + ": existing behaviour on '" + d.Src + "' has no program source; recreating it.");
                        DestroyProxy(proxy);
                        proxy = null;
                    }
                }
                if (proxy == null)
                {
                    proxy = AddProxy(srcGo, scriptType, errors);
                    if (proxy == null) break;
                    Debug.Log("[ProtoGimmick] " + d.Id + ": added " + ScriptClassName + " to '" + d.Src + "'.");
                }
                var field = scriptType.GetField("target", BindingFlags.Public | BindingFlags.Instance);
                if (field == null) { errors.Add(d.Id + ": field 'target' not found on " + ScriptClassName + "."); break; }
                field.SetValue(proxy, targetGo);
                if (!ApplyProxyModifications(proxy, errors)) break;
                Debug.Log("[ProtoGimmick] " + d.Id + ": wired target='" + d.Target + "' on src='" + d.Src + "'.");
                applied.Add("  " + d.Id + ": interact " + d.Src + " -> toggle-active " + d.Target + " (" + ScriptClassName + ", ManualSync, synced bool)");
            }
            Undo.CollapseUndoOperations(group);
            if (errors.Count > 0) { ShowReport("APPLY FAILED partway. Applied so far: " + applied.Count, errors, applied); return; }
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            ShowReport("APPLIED from " + AssetDatabase.GetAssetPath(_definition), null, applied);
        }

        private void ShowReport(string header, List<string> errors, List<string> applied)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(header);
            if (applied != null)
            {
                for (int i = 0; i < applied.Count; i++) sb.AppendLine(applied[i]);
                sb.AppendLine("Gimmicks applied: " + applied.Count);
            }
            if (errors != null)
            {
                for (int i = 0; i < errors.Count; i++) sb.AppendLine("ERROR: " + errors[i]);
            }
            _report = sb.ToString();
            Debug.Log("[ProtoGimmick] " + _report);
        }
    }
}
