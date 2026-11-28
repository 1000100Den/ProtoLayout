using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProtoLayout
{
    /// <summary>
    /// Name -> Material lookup used by definition files (mat=&lt;name&gt;).
    /// A missing name is a hard error at generation time (never silently pink).
    /// </summary>
    [CreateAssetMenu(menuName = "ProtoLayout/Material Registry", fileName = "MaterialRegistry")]
    public class ProtoMaterialRegistry : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            public string key;
            public Material material;
        }

        public List<Entry> entries = new List<Entry>();

        public Material Find(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i] != null && entries[i].key == key)
                    return entries[i].material;
            }
            return null;
        }

        public bool Contains(string key)
        {
            return Find(key) != null;
        }
    }
}
