using UnityEngine;

namespace Tether.Visual
{
    /// <summary>受擊閃白：短暫把整個角色換成閃白材質，淡回後還原。</summary>
    public class RigFlash
    {
        // 連射時不要一直重閃，避免畫面閃爍
        private const float MinGap = 0.12f;

        private static readonly int TintId = Shader.PropertyToID("_Tint");
        private static readonly int FlashColorId = Shader.PropertyToID("_FlashColor");
        private static readonly int FlashId = Shader.PropertyToID("_Flash");

        private readonly SpriteRenderer[] parts;
        private readonly Material[] originals;
        private Material material;
        private Material source;
        private float strength;
        private float duration;
        private float elapsed;
        private bool active;
        private float sinceStart = float.PositiveInfinity;

        public RigFlash(SpriteRenderer[] parts)
        {
            this.parts = parts;
            originals = new Material[parts.Length];
        }

        private float Current => active ? strength * (1f - Mathf.Clamp01(elapsed / duration)) : 0f;

        public void Begin(Material flashMaterial, Color color, float flashStrength, float seconds, Color tint)
        {
            if (flashMaterial == null || flashStrength <= 0f || seconds <= 0f) return;
            // 比目前還亮的（例如諾拉的重擊）可以立刻蓋過去
            if (sinceStart < MinGap && flashStrength <= strength) return;
            if (flashStrength <= Current) return;

            if (material == null || source != flashMaterial)
            {
                Restore();
                if (material != null) Object.Destroy(material);
                source = flashMaterial;
                material = new Material(flashMaterial);
            }
            strength = flashStrength;
            duration = seconds;
            elapsed = 0f;
            sinceStart = 0f;
            material.SetColor(FlashColorId, color);
            Apply(tint);

            if (active) return;
            active = true;
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == null) continue;
                originals[i] = parts[i].sharedMaterial;
                parts[i].sharedMaterial = material;
            }
        }

        public void Tick(float dt, Color tint)
        {
            sinceStart += dt;
            if (!active) return;
            Apply(tint);
            elapsed += dt;
            if (elapsed > duration) Restore();
        }

        /// <summary>立刻還原成原本的材質。</summary>
        public void Restore()
        {
            if (!active) return;
            active = false;
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] != null) parts[i].sharedMaterial = originals[i];
            }
        }

        public void Destroy()
        {
            Restore();
            if (material != null) Object.Destroy(material);
        }

        private void Apply(Color tint)
        {
            material.SetColor(TintId, tint);
            material.SetFloat(FlashId, strength * (1f - Mathf.Clamp01(elapsed / duration)));
        }
    }
}
