using System;
using UnityEngine;

namespace Tether.Visual
{
    /// <summary>陣勢範圍的粒子參數，每種陣勢一組。長度單位是場景 unit。</summary>
    [CreateAssetMenu(menuName = "Tether/陣勢特效", fileName = "FormationFxSet")]
    public class FormationFxSet : ScriptableObject
    {
        public enum Motion
        {
            [InspectorName("飄動")] Drift,
            [InspectorName("繞圈")] Orbit
        }

        [Serializable]
        public class Layer
        {
            [Tooltip("給人看的名稱")]
            public string name;
            [Tooltip("圖集裡的範圍")]
            public Rect[] frames = Array.Empty<Rect>();
            public Color color = Color.white;
            [Tooltip("每平方 unit 幾顆；半徑改變時疏密不變")]
            public float density = 1f;
            [Tooltip("寬度的最小與最大值")]
            public Vector2 width = new Vector2(0.1f, 0.2f);
            [Tooltip("不透明度的最小與最大值")]
            public Vector2 alpha = new Vector2(0.5f, 0.9f);
            [Tooltip("每顆存在幾秒，之後換位置重新出現")]
            public Vector2 life = new Vector2(2f, 4f);
            [Tooltip("放在外緣的比例；沒有邊框，靠這個看出範圍")]
            [Range(0f, 1f)] public float rimShare = 0.5f;
            public Motion motion;
            [Tooltip("飄動：一生左右（隨機方向）與往上移動的距離")]
            public Vector2 drift;
            [Tooltip("飄動：一生最多轉幾度")]
            public float spin;
            [Tooltip("繞圈：一生順時針繞幾度")]
            public float orbit = 90f;
        }

        [Serializable]
        public class Formation
        {
            public FormationEffectType type;
            [Tooltip("由下往上畫")]
            public Layer[] layers = Array.Empty<Layer>();
        }

        public Material material;
        [Tooltip("角色是 1～3，數字較大會畫在角色前面")]
        public int sortingOrder = 5;
        [Tooltip("從落點擴散到整個範圍的秒數")]
        public float spreadTime = 0.6f;
        [Tooltip("結束時逐漸變稀到消失的秒數")]
        public float endTime = 0.7f;
        public Formation[] formations = Array.Empty<Formation>();

        public Formation Find(FormationEffectType type)
        {
            foreach (Formation f in formations)
            {
                if (f.type == type) return f;
            }
            return null;
        }
    }
}
