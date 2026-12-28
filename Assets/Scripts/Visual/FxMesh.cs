using UnityEngine;
using UnityEngine.Rendering;

namespace Tether.Visual
{
    /// <summary>特效共用的顯示物件：一個動態網格加一個 MeshRenderer。</summary>
    public class FxMesh
    {
        public readonly Mesh Mesh;
        public readonly MeshRenderer Renderer;
        private readonly GameObject root;
        private readonly float depth;
        private Material source;

        /// <summary>這個特效專用的材質副本；用 UseInstance 建立。</summary>
        public Material Material { get; private set; }
        public bool Alive => root != null;   // 場景卸載時會先被刪除

        /// <param name="depth">離鏡頭稍遠的距離：排序數字相同時，數值大的畫在後面（角色是 0）。</param>
        public FxMesh(string name, float depth)
        {
            this.depth = depth;
            // 不放在角色底下：角色有 SortingGroup，而且特效要留在原地
            root = new GameObject(name);
            Mesh = new Mesh { name = name };
            Mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh = Mesh;
            Renderer = root.AddComponent<MeshRenderer>();
            Renderer.shadowCastingMode = ShadowCastingMode.Off;
            Renderer.receiveShadows = false;
            root.SetActive(false);
        }

        public void UseInstance(Material material)
        {
            if (Material != null && source == material) return;
            if (Material != null) Object.Destroy(Material);
            source = material;
            Material = new Material(material);
            Renderer.sharedMaterial = Material;
        }

        public void Show(Vector3 position, Vector2 scale, int sortingOrder)
        {
            Renderer.sortingOrder = sortingOrder;
            Place(position, scale, 0f);
            root.SetActive(true);
        }

        public void Place(Vector3 position, Vector2 scale, float angle)
        {
            position.z += depth;
            root.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, 0f, angle));
            root.transform.localScale = new Vector3(scale.x, scale.y, 1f);
        }

        public void Hide() => root.SetActive(false);

        public void Destroy()
        {
            if (Material != null) Object.Destroy(Material);
            if (Mesh != null) Object.Destroy(Mesh);
            if (root != null) Object.Destroy(root);
        }

        /// <summary>count 個四邊形的三角形索引；頂點順序為左下、右下、左上、右上。</summary>
        public static int[] QuadTriangles(int count)
        {
            var triangles = new int[count * 6];
            for (int i = 0; i < count; i++)
            {
                int v = i * 4, t = i * 6;
                triangles[t] = v;
                triangles[t + 1] = v + 2;
                triangles[t + 2] = v + 1;
                triangles[t + 3] = v + 1;
                triangles[t + 4] = v + 2;
                triangles[t + 5] = v + 3;
            }
            return triangles;
        }
    }
}
