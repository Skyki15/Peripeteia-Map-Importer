// From PeriImporter by Shibsol (github.com/Shibsol/PeriImporter), used with their permission.
// Changed for Map Importer: only what the readers need, with the file's nodes and unit added.
using System.Collections.Generic;
using UnityEngine;

namespace PeriImporter
{
    /// <summary>A node of the file: its name, where it is and what it hangs on.</summary>
    public class ModelNode
    {
        public string Name;
        public Mat4 World;
        public int Parent = -1;
        public bool HasMesh;
        public long Id, ParentId;
    }

    public class ModelData
    {
        public const int AlphaOpaque = 0;
        public const int AlphaCutout = 1;
        public const int AlphaBlend = 2;
        public const int AlphaAuto = 3;

        public string Name = "model";
        public List<Vector3> Verts = new List<Vector3>();
        public List<Vector3> Normals = new List<Vector3>();
        public List<Vector2> UVs = new List<Vector2>();
        public List<List<int>> Tris = new List<List<int>>();
        public List<byte[]> Textures = new List<byte[]>();
        public List<string> MatNames = new List<string>();
        public List<int> AlphaModes = new List<int>();
        public List<float> Cutoffs = new List<float>();
        public List<Color> Colors = new List<Color>();
        public List<string> Parts = new List<string>();
        public List<Vector3> PartPivots = new List<Vector3>();
        public List<bool> HasPartPivot = new List<bool>();
        public List<bool> Glass = new List<bool>();
        public List<bool> DoubleSided = new List<bool>(); // only .glb/.gltf say so; .fbx: always
        public List<ModelNode> Nodes = new List<ModelNode>();
        public float UnitsPerMetre = 1f;
        public bool HasNormals = true;
        public string Info;

        public int AddSubMesh(string matName, string part = null, Vector3 pivot = default, bool hasPivot = false)
        {
            Tris.Add(new List<int>());
            Textures.Add(null);
            MatNames.Add(matName ?? "");
            AlphaModes.Add(AlphaOpaque);
            Cutoffs.Add(0.5f);
            Colors.Add(Color.white);
            Glass.Add(false);
            DoubleSided.Add(true);
            Parts.Add(part);
            PartPivots.Add(pivot);
            HasPartPivot.Add(hasPivot);
            return Tris.Count - 1;
        }
    }

    public static class Importer
    {
        /// steklo1 = 0.1 ... steklo10 = 1.0
        public static float GlassAlpha(string matName, float cutoff)
        {
            if (string.IsNullOrEmpty(matName)) return -1f;
            string n = matName.ToLowerInvariant();
            if (!n.Contains("steklo") && !n.Contains("glass") && !n.Contains("\u0441\u0442\u0435\u043a\u043b\u043e")) return -1f;
            int dot = n.IndexOf('.');
            if (dot > 0) n = n.Substring(0, dot);
            int end = n.Length - 1;
            while (end >= 0 && !char.IsDigit(n[end])) end--;
            int startDigit = end;
            while (startDigit >= 0 && char.IsDigit(n[startDigit])) startDigit--;
            if (end >= 0 && end - startDigit <= 3 && int.TryParse(n.Substring(startDigit + 1, end - startDigit), out int v) && v >= 1 && v <= 10)
                return v / 10f;
            if (cutoff > 0.02f && cutoff < 0.98f) return Mathf.Clamp(1f - cutoff, 0.05f, 0.95f);
            return 0.35f;
        }
    }
}
