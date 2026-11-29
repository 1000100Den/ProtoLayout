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
    /// ProtoLayout Gimmick Generator v1 - text definition -> VRChat gimmick wiring.
    /// Plan B (see docs/gimmick-dsl-study.md): separate generator that shares the
    /// conventions of the layout generator (line format, all-errors validation with
    /// line numbers, summary report) but owns the UdonSharp / VRChat SDK semantics.
    ///
    /// Definition format (one gimmick per line), file: vrc-gimmicks.txt
    ///   gimmick &lt;id&gt; on=&lt;trigger&gt; src=&lt;layoutId&gt; target=&lt;layoutId&gt; do=&lt;action&gt; [keys]
    ///
    /// v1 patterns:
    ///   on=interact do=toggle-active                    [init=on|off, default on]
    ///   on=interact do=set-active value=on|off          [init default: opposite of value]
    ///   on=trigger  do=set-active enter=on|off|none exit=on|off|none  [init default off]
    ///   on=interact do=teleport-player                  (target = destination, local only)
    ///   on=start    do=set-active value=on|off          (no src; baked into the scene, no Udon)
    ///
    /// State patterns share the decided sync defaults: ManualSync + a synced bool;
    /// the actor takes ownership (Networking.SetOwner) before changing the value,
    /// then RequestSerialization. Late joiners receive the current value.
    /// src and target must differ for interact/trigger patterns: an object that
    /// deactivates itself can no longer receive Interact (or trigger exits).
    /// A src may host several gimmicks, but only one per generated script type.
    /// Trigger patterns react to the LOCAL player only (avoids every client
    /// writing the synced state at once); the generator sets src's collider to
    /// isTrigger (adding a BoxCollider from the renderer bounds when missing).
    ///
    /// This file has NO hard dependency on the VRChat SDK or UdonSharp: all
    /// UdonSharp calls go through reflection, so this generator compiles in any
    /// project and reports a validation error when UdonSharp is unavailable.
    /// The UdonSharp scripts are written from embedded templates on first Apply;
    /// their UdonSharpProgramAssets are created by the generator as well (a
    /// script written straight to disk never gets one automatically). Wiring
    /// happens on a later Apply after compilation (multi-step flow, reported
    /// in the window).
    /// </summary>
    public class ProtoGimmickGenerator : EditorWindow
    {
        private const string UdonFolder = "Assets/ProtoLayout/Udon";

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
            EditorGUILayout.LabelField("ProtoLayout Gimmick Generator v1 (VRChat / UdonSharp)", EditorStyles.boldLabel);
            _definition = (TextAsset)EditorGUILayout.ObjectField("Definition (vrc-gimmicks*.txt)", _definition, typeof(TextAsset), false);
            EditorGUILayout.HelpBox("Patterns v1:\n  gimmick <id> on=interact src=<id> target=<id> do=toggle-active [init=on|off]\n  gimmick <id> on=interact src=<id> target=<id> do=set-active value=on|off [init=on|off]\n  gimmick <id> on=trigger src=<id> target=<id> do=set-active enter=on|off|none exit=on|off|none [init=on|off]\n  gimmick <id> on=interact src=<id> target=<id> do=teleport-player\n  gimmick <id> on=interact src=<id> do=use-station [mobility=mobile|immobilize|vehicle]\n  gimmick <id> on=start target=<id> do=set-active value=on|off\nGenerate the layout first, then Apply. First Applies may only write scripts / program assets; Apply again after compilation finishes.", MessageType.Info);
            GUI.enabled = _definition != null;
            if (GUILayout.Button("Apply Gimmicks")) Apply();
            GUI.enabled = true;
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            EditorGUILayout.TextArea(_report, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }

        // ---------- generated script registry ----------

        private class ScriptInfo
        {
            public string ClassName;
            public string Template;
            public string CsPath { get { return UdonFolder + "/" + ClassName + ".cs"; } }
            public string AssetPath { get { return UdonFolder + "/" + ClassName + ".asset"; } }
        }

        private static readonly ScriptInfo[] Scripts =
        {
            new ScriptInfo { ClassName = "ProtoToggleInteract", Template = TemplateToggle },
            new ScriptInfo { ClassName = "ProtoInteractSetActive", Template = TemplateInteractSet },
            new ScriptInfo { ClassName = "ProtoTriggerSetActive", Template = TemplateTriggerSet },
            new ScriptInfo { ClassName = "ProtoInteractTeleport", Template = TemplateTeleport },
            new ScriptInfo { ClassName = "ProtoStationInteract", Template = TemplateStation },
        };

        private static ScriptInfo GetScript(string className)
        {
            for (int i = 0; i < Scripts.Length; i++)
                if (Scripts[i].ClassName == className) return Scripts[i];
            return null;
        }

        // ---------- definition model ----------

        private class GimmickDef
        {
            public string Id;
            public int Line;
            public string On;       // interact | trigger | start
            public string Src;      // null for on=start
            public string Target;
            public string Do;       // toggle-active | set-active | teleport-player
            public bool Value;      // set-active
            public bool EnterValue; // trigger
            public bool ExitValue;  // trigger
            public bool UseEnter;
            public bool UseExit;
            public bool Init;       // state patterns
            public string Mobility; // use-station only: mobile | immobilize | vehicle (null = component default)
            public string ScriptClass; // null for on=start (scene-baked)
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

        private static bool TryOnOff(string s, out bool value)
        {
            value = false;
            if (s == "on") { value = true; return true; }
            if (s == "off") { value = false; return true; }
            return false;
        }

        private List<GimmickDef> Parse(string text, List<string> errors)
        {
            var defs = new List<GimmickDef>();
            var seenIds = new HashSet<string>();
            var seenSrcScript = new HashSet<string>();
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
                    if (key != "on" && key != "src" && key != "target" && key != "do" &&
                        key != "value" && key != "enter" && key != "exit" && key != "init" && key != "mobility")
                        errors.Add("Line " + lineNo + ": unknown key '" + key + "' (keys: on, src, target, do, value, enter, exit, init, mobility).");
                }
                string on, doAct;
                if (!kv.TryGetValue("on", out on)) on = "";
                if (!kv.TryGetValue("do", out doAct)) doAct = "";
                d.On = on;
                d.Do = doAct;
                kv.TryGetValue("src", out d.Src);
                kv.TryGetValue("target", out d.Target);

                bool isStart = on == "start";
                bool isTrigger = on == "trigger";
                bool isInteract = on == "interact";
                if (!isStart && !isTrigger && !isInteract)
                    errors.Add("Line " + lineNo + ": on must be interact, trigger or start.");
                if (doAct != "toggle-active" && doAct != "set-active" && doAct != "teleport-player" && doAct != "use-station")
                    errors.Add("Line " + lineNo + ": do must be toggle-active, set-active, teleport-player or use-station.");

                // target is required except for do=use-station; src is required except for on=start.
                if (doAct != "use-station" && (d.Target == null || d.Target.Length == 0))
                    errors.Add("Line " + lineNo + ": target=<layoutId> is required.");
                if (isStart)
                {
                    if (d.Src != null)
                        errors.Add("Line " + lineNo + ": on=start takes no src.");
                }
                else if (d.Src == null || d.Src.Length == 0)
                    errors.Add("Line " + lineNo + ": src=<layoutId> is required.");
                if (d.Src != null && d.Target != null && d.Src == d.Target && !isStart)
                    errors.Add("Line " + lineNo + ": src and target must differ (a deactivated object cannot receive Interact or trigger events to come back).");

                // per-pattern keys
                string sVal;
                bool bVal;
                if (isInteract && doAct == "toggle-active")
                {
                    RejectKeys(kv, lineNo, errors, "value", "enter", "exit", "mobility");
                    d.ScriptClass = "ProtoToggleInteract";
                    d.Init = true;
                    if (kv.TryGetValue("init", out sVal))
                    {
                        if (TryOnOff(sVal, out bVal)) d.Init = bVal;
                        else errors.Add("Line " + lineNo + ": init must be on or off.");
                    }
                }
                else if (isInteract && doAct == "set-active")
                {
                    RejectKeys(kv, lineNo, errors, "enter", "exit", "mobility");
                    d.ScriptClass = "ProtoInteractSetActive";
                    if (!kv.TryGetValue("value", out sVal) || !TryOnOff(sVal, out bVal))
                        errors.Add("Line " + lineNo + ": do=set-active requires value=on|off.");
                    else d.Value = bVal;
                    d.Init = !d.Value;
                    if (kv.TryGetValue("init", out sVal))
                    {
                        if (TryOnOff(sVal, out bVal)) d.Init = bVal;
                        else errors.Add("Line " + lineNo + ": init must be on or off.");
                    }
                }
                else if (isTrigger && doAct == "set-active")
                {
                    RejectKeys(kv, lineNo, errors, "value", "mobility");
                    d.ScriptClass = "ProtoTriggerSetActive";
                    d.UseEnter = ParseEnterExit(kv, "enter", lineNo, errors, out d.EnterValue);
                    d.UseExit = ParseEnterExit(kv, "exit", lineNo, errors, out d.ExitValue);
                    if (!d.UseEnter && !d.UseExit)
                        errors.Add("Line " + lineNo + ": on=trigger needs at least one of enter/exit to be on or off (not none).");
                    d.Init = false;
                    if (kv.TryGetValue("init", out sVal))
                    {
                        if (TryOnOff(sVal, out bVal)) d.Init = bVal;
                        else errors.Add("Line " + lineNo + ": init must be on or off.");
                    }
                }
                else if (isInteract && doAct == "teleport-player")
                {
                    RejectKeys(kv, lineNo, errors, "value", "enter", "exit", "init", "mobility");
                    d.ScriptClass = "ProtoInteractTeleport";
                }
                else if (isStart && doAct == "set-active")
                {
                    RejectKeys(kv, lineNo, errors, "enter", "exit", "init", "mobility");
                    d.ScriptClass = null;
                    if (!kv.TryGetValue("value", out sVal) || !TryOnOff(sVal, out bVal))
                        errors.Add("Line " + lineNo + ": do=set-active requires value=on|off.");
                    else d.Value = bVal;
                }
                else if (isInteract && doAct == "use-station")
                {
                    RejectKeys(kv, lineNo, errors, "value", "enter", "exit", "init");
                    if (d.Target != null)
                        errors.Add("Line " + lineNo + ": do=use-station takes no target (the station is src itself).");
                    d.ScriptClass = "ProtoStationInteract";
                    string mob;
                    if (kv.TryGetValue("mobility", out mob))
                    {
                        if (mob == "mobile" || mob == "immobilize" || mob == "vehicle") d.Mobility = mob;
                        else errors.Add("Line " + lineNo + ": mobility must be mobile, immobilize or vehicle.");
                    }
                }
                else if (doAct.Length > 0 && (isStart || isTrigger || isInteract))
                {
                    errors.Add("Line " + lineNo + ": combination on=" + on + " do=" + doAct + " is not supported in v1.");
                }

                if (!seenIds.Add(d.Id))
                    errors.Add("Line " + lineNo + ": duplicate gimmick id '" + d.Id + "'.");
                if (d.ScriptClass != null && d.Src != null && d.Src.Length > 0)
                {
                    string key = d.Src + "|" + d.ScriptClass;
                    if (!seenSrcScript.Add(key))
                        errors.Add("Line " + lineNo + ": src '" + d.Src + "' already hosts a " + d.ScriptClass + " gimmick (one per script type per src).");
                }
                defs.Add(d);
            }
            return defs;
        }

        private static void RejectKeys(Dictionary<string, string> kv, int lineNo, List<string> errors, params string[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
                if (kv.ContainsKey(keys[i]))
                    errors.Add("Line " + lineNo + ": key '" + keys[i] + "' is not used by this pattern.");
        }

        // Returns true when the event is active (value on/off); false for none/missing.
        private static bool ParseEnterExit(Dictionary<string, string> kv, string key, int lineNo, List<string> errors, out bool value)
        {
            value = false;
            string s;
            if (!kv.TryGetValue(key, out s)) return false;
            if (s == "none") return false;
            bool b;
            if (TryOnOff(s, out b)) { value = b; return true; }
            errors.Add("Line " + lineNo + ": " + key + " must be on, off or none.");
            return false;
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
        private bool EnsureProgramAsset(ScriptInfo info, List<string> errors, out bool created)
        {
            created = false;
            var paType = FindType("UdonSharp.UdonSharpProgramAsset");
            if (paType == null) { errors.Add("UdonSharp.UdonSharpProgramAsset type was not found."); return false; }
            var mono = AssetDatabase.LoadAssetAtPath<MonoScript>(info.CsPath);
            if (mono == null) { errors.Add("MonoScript not found at " + info.CsPath + "."); return false; }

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
                    Debug.Log("[ProtoGimmick] program asset found for " + info.ClassName + ": " + path);
                    return true;
                }
            }

            var inst = ScriptableObject.CreateInstance(paType);
            var nso = new SerializedObject(inst);
            var nprop = nso.FindProperty("sourceCsScript");
            if (nprop == null)
            {
                errors.Add("UdonSharpProgramAsset has no 'sourceCsScript' property; cannot link " + info.ClassName + ".");
                DestroyImmediate(inst);
                return false;
            }
            nprop.objectReferenceValue = mono;
            nso.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(inst, info.AssetPath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            created = true;
            Debug.Log("[ProtoGimmick] program asset created: " + info.AssetPath);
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

        private static bool SetField(Component proxy, Type scriptType, string name, object value, List<string> errors, string gimmickId)
        {
            var field = scriptType.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (field == null) { errors.Add(gimmickId + ": field '" + name + "' not found on " + scriptType.Name + "."); return false; }
            field.SetValue(proxy, value);
            return true;
        }

        private static bool SetStationMember(Component station, string name, object value)
        {
            var t = station.GetType();
            var pr = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (pr != null && pr.CanWrite) { pr.SetValue(station, value, null); return true; }
            var fl = t.GetField(name, BindingFlags.Public | BindingFlags.Instance);
            if (fl != null) { fl.SetValue(station, value); return true; }
            Debug.Log("[ProtoGimmick] station member '" + name + "' not found; left at the component default.");
            return false;
        }

        private static bool SetStationMobility(Component station, string enumName)
        {
            var t = station.GetType();
            var pr = t.GetProperty("PlayerMobility", BindingFlags.Public | BindingFlags.Instance);
            if (pr != null && pr.CanWrite && pr.PropertyType.IsEnum)
            {
                pr.SetValue(station, Enum.Parse(pr.PropertyType, enumName), null);
                return true;
            }
            var fl = t.GetField("PlayerMobility", BindingFlags.Public | BindingFlags.Instance);
            if (fl != null && fl.FieldType.IsEnum)
            {
                fl.SetValue(station, Enum.Parse(fl.FieldType, enumName));
                return true;
            }
            Debug.Log("[ProtoGimmick] station PlayerMobility member not found; left at the component default.");
            return false;
        }

        // ---------- the UdonSharp templates ----------

        private const string TemplateToggle =
@"using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Generated by ProtoLayout Gimmick Generator. Do not edit the generated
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

        private const string TemplateInteractSet =
@"using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Generated by ProtoLayout Gimmick Generator. Do not edit the generated
// wiring by hand; change the definition file (vrc-gimmicks.txt) instead.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ProtoInteractSetActive : UdonSharpBehaviour
{
    public GameObject target;
    public bool setToValue = true;
    public bool initialOn = false;

    [UdonSynced]
    private bool _stateOn = true;

    private void Start()
    {
        if (Networking.IsOwner(gameObject))
        {
            _stateOn = initialOn;
            RequestSerialization();
        }
        ApplyState();
    }

    public override void Interact()
    {
        Networking.SetOwner(Networking.LocalPlayer, gameObject);
        _stateOn = setToValue;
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

        private const string TemplateTriggerSet =
@"using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Generated by ProtoLayout Gimmick Generator. Do not edit the generated
// wiring by hand; change the definition file (vrc-gimmicks.txt) instead.
// Reacts to the LOCAL player's enter/exit only, so that not every client
// writes the synced state at once. src needs a trigger collider (the
// generator configures it).
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public class ProtoTriggerSetActive : UdonSharpBehaviour
{
    public GameObject target;
    public bool useEnter = true;
    public bool enterValue = true;
    public bool useExit = true;
    public bool exitValue = false;
    public bool initialOn = false;

    [UdonSynced]
    private bool _stateOn = true;

    private void Start()
    {
        if (Networking.IsOwner(gameObject))
        {
            _stateOn = initialOn;
            RequestSerialization();
        }
        ApplyState();
    }

    public override void OnPlayerTriggerEnter(VRCPlayerApi player)
    {
        if (!useEnter) return;
        if (player == null || Networking.LocalPlayer == null) return;
        if (player.playerId != Networking.LocalPlayer.playerId) return;
        Networking.SetOwner(Networking.LocalPlayer, gameObject);
        _stateOn = enterValue;
        ApplyState();
        RequestSerialization();
    }

    public override void OnPlayerTriggerExit(VRCPlayerApi player)
    {
        if (!useExit) return;
        if (player == null || Networking.LocalPlayer == null) return;
        if (player.playerId != Networking.LocalPlayer.playerId) return;
        Networking.SetOwner(Networking.LocalPlayer, gameObject);
        _stateOn = exitValue;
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

        private const string TemplateTeleport =
@"using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Generated by ProtoLayout Gimmick Generator. Do not edit the generated
// wiring by hand; change the definition file (vrc-gimmicks.txt) instead.
// Local only: teleports the player who interacted; nothing is synchronized.
public class ProtoInteractTeleport : UdonSharpBehaviour
{
    public Transform destination;

    public override void Interact()
    {
        if (destination == null) return;
        var lp = Networking.LocalPlayer;
        if (lp != null) lp.TeleportTo(destination.position, destination.rotation);
    }
}
";

        private const string TemplateStation =
@"using UdonSharp;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Generated by ProtoLayout Gimmick Generator. Do not edit the generated
// wiring by hand; change the definition file (vrc-gimmicks.txt) instead.
// NOTE: the station type is fully qualified below - plain 'VRCStation' is
// ambiguous between VRC.SDK3.Components and VRC.SDKBase (CS0104).
// Local interaction only: VRChat itself synchronizes station occupancy.
// Interact seats the local player; interacting again (while seated here)
// exits. The standard exit (move / jump) also works unless the station
// component is set to disable it.
public class ProtoStationInteract : UdonSharpBehaviour
{
    public VRC.SDK3.Components.VRCStation station;

    private bool _seatedHere;

    public override void Interact()
    {
        if (station == null) return;
        var lp = Networking.LocalPlayer;
        if (lp == null) return;
        if (_seatedHere) station.ExitStation(lp);
        else station.UseStation(lp);
    }

    public override void OnStationEntered(VRCPlayerApi player)
    {
        if (player == null || Networking.LocalPlayer == null) return;
        if (player.playerId == Networking.LocalPlayer.playerId) _seatedHere = true;
    }

    public override void OnStationExited(VRCPlayerApi player)
    {
        if (player == null || Networking.LocalPlayer == null) return;
        if (player.playerId == Networking.LocalPlayer.playerId) _seatedHere = false;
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
                if (d.Src != null && !sceneMap.ContainsKey(d.Src))
                    errors.Add("Line " + d.Line + ": src '" + d.Src + "' was not found in the scene (generate the layout first).");
                if (d.Target != null && !sceneMap.ContainsKey(d.Target))
                    errors.Add("Line " + d.Line + ": target '" + d.Target + "' was not found in the scene (generate the layout first).");
                if (d.ScriptClass == "ProtoStationInteract" && FindType("VRC.SDK3.Components.VRCStation") == null)
                    errors.Add("Line " + d.Line + ": do=use-station requires the VRChat Worlds SDK (VRC_Station was not found).");
            }
            if (errors.Count > 0) { ShowReport("VALIDATION FAILED - nothing was changed.", errors, null); return; }

            // Scripts needed by this definition set (on=start needs none).
            var needed = new List<ScriptInfo>();
            foreach (var d in defs)
            {
                if (d.ScriptClass == null) continue;
                var info = GetScript(d.ScriptClass);
                if (info != null && !needed.Contains(info)) needed.Add(info);
            }

            // Step 1: write missing script files, and rewrite any whose content
            // no longer matches the template (e.g. after a generator update fixed
            // the template). Generated scripts are do-not-edit by contract.
            var missing = new List<ScriptInfo>();
            foreach (var info in needed)
            {
                if (!File.Exists(info.CsPath) || File.ReadAllText(info.CsPath) != info.Template)
                    missing.Add(info);
            }
            if (missing.Count > 0)
            {
                Directory.CreateDirectory(UdonFolder);
                var names = new List<string>();
                foreach (var info in missing)
                {
                    File.WriteAllText(info.CsPath, info.Template);
                    names.Add(info.CsPath);
                }
                AssetDatabase.Refresh();
                _report = "STEP 1 DONE: wrote " + string.Join(", ", names.ToArray()) + "\nUnity is compiling them. Wait for compilation to finish, then press Apply again.";
                Debug.Log("[ProtoGimmick] " + _report);
                return;
            }

            // Step 2: all needed types compiled?
            var types = new Dictionary<string, Type>();
            foreach (var info in needed)
            {
                var t = FindTypeByName(info.ClassName);
                if (t == null)
                {
                    _report = "WAITING: " + info.CsPath + " exists but the type " + info.ClassName + " is not compiled yet. Wait for compilation, then press Apply again. If this persists, check the Console for UdonSharp errors.";
                    Debug.Log("[ProtoGimmick] " + _report);
                    return;
                }
                types[info.ClassName] = t;
            }

            // Step 3: program assets for all needed scripts.
            bool anyCreated = false;
            foreach (var info in needed)
            {
                bool created;
                if (!EnsureProgramAsset(info, errors, out created))
                {
                    ShowReport("APPLY FAILED - a program asset could not be prepared.", errors, null);
                    return;
                }
                if (created) anyCreated = true;
            }
            if (anyCreated)
            {
                _report = "STEP 2 DONE: created the U# program asset(s) (a script written to disk does not get one automatically). Wait for compilation to finish, then press Apply again to wire the gimmicks.";
                Debug.Log("[ProtoGimmick] " + _report);
                return;
            }

            var applied = new List<string>();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("ProtoLayout Gimmicks");
            foreach (var d in defs)
            {
                var targetGo = d.Target != null ? sceneMap[d.Target] : null;

                if (d.ScriptClass == null)
                {
                    // on=start: bake the initial active state into the scene.
                    if (targetGo.activeSelf != d.Value)
                    {
                        Undo.RecordObject(targetGo, "ProtoLayout Gimmick Initial State");
                        targetGo.SetActive(d.Value);
                    }
                    applied.Add("  " + d.Id + ": start -> set-active " + d.Target + " value=" + OnOff(d.Value) + " (scene-baked, no Udon)");
                    Debug.Log("[ProtoGimmick] " + d.Id + ": baked active=" + d.Value + " on '" + d.Target + "'.");
                    continue;
                }

                var srcGo = sceneMap[d.Src];
                var scriptType = types[d.ScriptClass];
                var proxy = srcGo.GetComponent(scriptType);
                if (proxy != null)
                {
                    var backing = GetBackingUdonBehaviour(proxy, srcGo);
                    if (!HasProgramSource(backing))
                    {
                        Debug.Log("[ProtoGimmick] " + d.Id + ": existing " + d.ScriptClass + " on '" + d.Src + "' has no program source; recreating it.");
                        DestroyProxy(proxy);
                        proxy = null;
                    }
                }
                if (proxy == null)
                {
                    proxy = AddProxy(srcGo, scriptType, errors);
                    if (proxy == null) break;
                    Debug.Log("[ProtoGimmick] " + d.Id + ": added " + d.ScriptClass + " to '" + d.Src + "'.");
                }

                bool ok = true;
                string note = "";
                if (d.ScriptClass == "ProtoToggleInteract")
                {
                    ok = SetField(proxy, scriptType, "target", targetGo, errors, d.Id);
                    BakeInitial(targetGo, d.Init, ref note);
                    applied.Add("  " + d.Id + ": interact " + d.Src + " -> toggle-active " + d.Target + " init=" + OnOff(d.Init) + " (ProtoToggleInteract, ManualSync, synced bool)" + note);
                }
                else if (d.ScriptClass == "ProtoInteractSetActive")
                {
                    ok = SetField(proxy, scriptType, "target", targetGo, errors, d.Id)
                        && SetField(proxy, scriptType, "setToValue", d.Value, errors, d.Id)
                        && SetField(proxy, scriptType, "initialOn", d.Init, errors, d.Id);
                    BakeInitial(targetGo, d.Init, ref note);
                    applied.Add("  " + d.Id + ": interact " + d.Src + " -> set-active " + d.Target + " value=" + OnOff(d.Value) + " init=" + OnOff(d.Init) + " (ProtoInteractSetActive, ManualSync, synced bool)" + note);
                }
                else if (d.ScriptClass == "ProtoTriggerSetActive")
                {
                    ok = SetField(proxy, scriptType, "target", targetGo, errors, d.Id)
                        && SetField(proxy, scriptType, "useEnter", d.UseEnter, errors, d.Id)
                        && SetField(proxy, scriptType, "enterValue", d.EnterValue, errors, d.Id)
                        && SetField(proxy, scriptType, "useExit", d.UseExit, errors, d.Id)
                        && SetField(proxy, scriptType, "exitValue", d.ExitValue, errors, d.Id)
                        && SetField(proxy, scriptType, "initialOn", d.Init, errors, d.Id);
                    BakeInitial(targetGo, d.Init, ref note);
                    note += EnsureTriggerCollider(srcGo);
                    applied.Add("  " + d.Id + ": trigger " + d.Src + " -> set-active " + d.Target + " enter=" + EnterExit(d.UseEnter, d.EnterValue) + " exit=" + EnterExit(d.UseExit, d.ExitValue) + " init=" + OnOff(d.Init) + " (ProtoTriggerSetActive, ManualSync, synced bool)" + note);
                }
                else if (d.ScriptClass == "ProtoInteractTeleport")
                {
                    ok = SetField(proxy, scriptType, "destination", targetGo.transform, errors, d.Id);
                    applied.Add("  " + d.Id + ": interact " + d.Src + " -> teleport-player " + d.Target + " (ProtoInteractTeleport, local only)");
                }
                else if (d.ScriptClass == "ProtoStationInteract")
                {
                    var stationType = FindType("VRC.SDK3.Components.VRCStation");
                    var station = stationType != null ? srcGo.GetComponent(stationType) : null;
                    if (station == null && stationType != null)
                    {
                        station = Undo.AddComponent(srcGo, stationType);
                        Debug.Log("[ProtoGimmick] " + d.Id + ": added VRCStation to '" + d.Src + "'.");
                    }
                    if (station == null)
                    {
                        errors.Add(d.Id + ": VRCStation component could not be prepared.");
                        break;
                    }
                    SetStationMember(station, "stationEnterPlayerLocation", srcGo.transform);
                    SetStationMember(station, "stationExitPlayerLocation", srcGo.transform);
                    string mobNote = "";
                    if (d.Mobility != null)
                    {
                        string enumName = d.Mobility == "mobile" ? "Mobile" : (d.Mobility == "vehicle" ? "ImmobilizeForVehicle" : "Immobilize");
                        if (SetStationMobility(station, enumName)) mobNote = " mobility=" + d.Mobility;
                    }
                    ok = SetField(proxy, scriptType, "station", station, errors, d.Id);
                    applied.Add("  " + d.Id + ": interact " + d.Src + " -> use-station (ProtoStationInteract + VRCStation)" + mobNote);
                }
                if (!ok) break;
                if (!ApplyProxyModifications(proxy, errors)) break;
                Debug.Log("[ProtoGimmick] " + d.Id + ": wired on src='" + d.Src + "' (" + d.ScriptClass + ").");
            }
            Undo.CollapseUndoOperations(group);
            if (errors.Count > 0) { ShowReport("APPLY FAILED partway. Applied so far: " + applied.Count, errors, applied); return; }
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            ShowReport("APPLIED from " + AssetDatabase.GetAssetPath(_definition), null, applied);
        }

        private static string OnOff(bool b) { return b ? "on" : "off"; }

        private static string EnterExit(bool use, bool value)
        {
            if (!use) return "none";
            return value ? "on" : "off";
        }

        // Bake the initial active state into the scene so the pre-sync view
        // (and ClientSim) matches the synced initial value.
        private static void BakeInitial(GameObject targetGo, bool init, ref string note)
        {
            if (targetGo.activeSelf != init)
            {
                Undo.RecordObject(targetGo, "ProtoLayout Gimmick Initial State");
                targetGo.SetActive(init);
                note += " [initial state baked: " + OnOff(init) + "]";
            }
        }

        // src of a trigger pattern needs a trigger collider. Returns a report
        // note when something was changed.
        private static string EnsureTriggerCollider(GameObject srcGo)
        {
            var col = srcGo.GetComponent<Collider>();
            if (col != null)
            {
                if (!col.isTrigger)
                {
                    Undo.RecordObject(col, "ProtoLayout Gimmick Trigger Collider");
                    col.isTrigger = true;
                    return " [collider on src set to trigger]";
                }
                return "";
            }
            var renderer = srcGo.GetComponent<Renderer>();
            var box = Undo.AddComponent<BoxCollider>(srcGo);
            box.isTrigger = true;
            if (renderer != null)
            {
                var wb = renderer.bounds;
                box.center = srcGo.transform.InverseTransformPoint(wb.center);
                var size = srcGo.transform.InverseTransformVector(wb.size);
                box.size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
            }
            return " [trigger BoxCollider added to src]";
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
