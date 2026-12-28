using System.Collections.Generic;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>每幀重畫的一批四邊形，共用一個網格與材質。用法：Clear → Add… → Apply。</summary>
    public class QuadBatch
    {
        public readonly FxMesh View;
        private readonly Vector3[] vertices;
        private readonly Color[] colors;
        private readonly Vector2[] uv;
        private readonly List<Vector4> frames;   // 只有氣團用，見 FxGas.shader
        private readonly List<Vector2> states;
        private int count;

        /// <param name="gas">材質是 Tether/FX/Gas 時為 true，用 AddGas 加入</param>
        public QuadBatch(string name, int capacity, float depth = 0f, bool gas = false)
        {
            View = new FxMesh(name, depth);
            vertices = new Vector3[capacity * 4];
            colors = new Color[capacity * 4];
            uv = new Vector2[capacity * 4];
            if (gas)
            {
                frames = new List<Vector4>(new Vector4[capacity * 4]);
                states = new List<Vector2>(new Vector2[capacity * 4]);
            }
            View.Mesh.vertices = vertices;
            View.Mesh.triangles = FxMesh.QuadTriangles(capacity);
        }

        public void Clear() => count = 0;

        /// <param name="angle">弧度</param>
        /// <param name="color">一般（sRGB）顏色</param>
        public void Add(Vector2 center, float width, float height, float angle, Rect frame, Color color, float alpha)
        {
            int v = count * 4;
            if (v >= vertices.Length || alpha <= 0f) return;
            count++;

            float w = width * 0.5f, h = height * 0.5f, c = Mathf.Cos(angle), s = Mathf.Sin(angle);
            vertices[v] = Corner(center, -w, -h, c, s);
            vertices[v + 1] = Corner(center, w, -h, c, s);
            vertices[v + 2] = Corner(center, -w, h, c, s);
            vertices[v + 3] = Corner(center, w, h, c, s);
            uv[v] = new Vector2(frame.xMin, frame.yMin);
            uv[v + 1] = new Vector2(frame.xMax, frame.yMin);
            uv[v + 2] = new Vector2(frame.xMin, frame.yMax);
            uv[v + 3] = new Vector2(frame.xMax, frame.yMax);
            Color linear = color.linear;   // 頂點色不會自動轉成線性
            linear.a = alpha;
            for (int k = 0; k < 4; k++) colors[v + k] = linear;
        }

        /// <param name="dissolve">0 完整、1 完全散掉</param>
        public void AddGas(Vector2 center, float width, float height, float angle, Rect frame, Color color, float alpha, float dissolve, float seed)
        {
            int v = count * 4;
            Add(center, width, height, angle, new Rect(0f, 0f, 1f, 1f), color, alpha);
            if (count * 4 == v) return;   // 看不見或放不下
            for (int k = 0; k < 4; k++)
            {
                frames[v + k] = new Vector4(frame.xMin, frame.yMin, frame.width, frame.height);
                states[v + k] = new Vector2(dissolve, seed);
            }
        }

        public void Apply()
        {
            Vector3 rest = count > 0 ? vertices[0] : new Vector3(0f, 0f, 0f);   // 沒用到的收成一點，不影響外框
            for (int i = count * 4; i < vertices.Length; i++) vertices[i] = rest;
            View.Mesh.vertices = vertices;
            View.Mesh.uv = uv;
            View.Mesh.colors = colors;
            if (frames != null)
            {
                View.Mesh.SetUVs(1, frames);
                View.Mesh.SetUVs(2, states);
            }
            View.Mesh.RecalculateBounds();
        }

        private static Vector3 Corner(Vector2 origin, float x, float y, float c, float s) =>
            new Vector3(origin.x + x * c - y * s, origin.y + x * s + y * c, 0f);
    }
}
