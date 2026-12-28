using System.Collections.Generic;
using Tether.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tether.Visual
{
    /// <summary>
    /// 命中特效：聽 CombatHitUtility.DamageLanded，在受擊者身上播放。
    /// 場景載入後自動建立，參數在 Assets/Effects/Resources/HitFxSet；找不到就不播放。
    /// </summary>
    public class HitFxPlayer : MonoBehaviour
    {
        private const string ResourceName = "HitFxSet";

        private readonly List<Collider2D> colliders = new List<Collider2D>();
        private static HitFxPlayer instance;
        private HitFxSet set;
        private HitFxEmitter emitter;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Ensure()
        {
            if (FindAnyObjectByType<HitFxPlayer>() != null) return;
            HitFxSet set = Resources.Load<HitFxSet>(ResourceName);
            if (set == null) return;
            var go = new GameObject("[HitFx]");
            DontDestroyOnLoad(go);
            HitFxPlayer player = go.AddComponent<HitFxPlayer>();
            player.set = set;
            player.emitter = new HitFxEmitter(set);
            instance = player;
        }

        public static Material SpriteMaterial => instance != null ? instance.set.spriteMaterial : null;

        /// <summary>玩家成功破壞機制：播放編號對應的規則，並讓全場頓幀、鏡頭震動。</summary>
        /// <param name="groundY">地面高度，碎石落到這裡消失</param>
        public static void PlayBreak(string id, Vector3 point, float groundY, Vector2 direction)
        {
            if (instance == null || instance.emitter == null) return;
            HitFxSet.Rule rule = instance.emitter.Emit(id, DamageSourceType.Environment, 0, point, groundY, direction, Time.time);
            if (rule == null) return;
            CameraShakeAndTilt.Shake(rule.shake, rule.shakeDuration);
            HitStopTime.Freeze(rule.hitStop);
        }

        /// <summary>子彈打在沒有扣血的東西上（牆、屍袋、功能彈命中）：只播放筆觸與碎光。</summary>
        public static void PlayBulletImpact(string attackId, Vector3 point, Vector2 direction)
        {
            if (instance != null && instance.emitter != null) instance.emitter.Emit(attackId, DamageSourceType.PlayerBullet, 0, point, point.y, direction, Time.time);
        }

        private void OnEnable()
        {
            CombatHitUtility.DamageLanded += HandleDamage;
            SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        private void OnDisable()
        {
            CombatHitUtility.DamageLanded -= HandleDamage;
            SceneManager.sceneLoaded -= HandleSceneLoaded;
        }

        /// <summary>重新開始時，舊場景裡的特效物件已經被刪除，要重新建立。</summary>
        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (set == null) return;
            emitter?.Destroy();
            emitter = new HitFxEmitter(set);
        }

        private void OnDestroy() => emitter?.Destroy();
        private void LateUpdate() => emitter?.Tick(Time.deltaTime);

        private void HandleDamage(GameObject target, CombatHitInfo hit)
        {
            if (emitter == null || target == null) return;

            // 子彈有真正的命中點；近戰與範圍攻擊只給目標的物件中心（在小腿高度），改用受擊框中央
            Bounds body = BodyBounds(target);
            bool exactPoint = hit.SourceType == DamageSourceType.PlayerBullet;
            Vector3 point = exactPoint ? (Vector3)hit.HitPosition : body.center;
            point.z = target.transform.position.z;
            HitFxSet.Rule rule = emitter.Emit(hit.AttackId, hit.SourceType, target.GetHashCode(), point, body.min.y, hit.HitDirection, Time.time);
            if (rule == null) return;

            bool playerHurt = target.GetComponentInParent<PlayerController>() != null
                || target.GetComponentInParent<PartnerController>() != null;
            if (playerHurt || hit.SourceType == DamageSourceType.PartnerAttack || hit.SourceType == DamageSourceType.PlayerMelee) CameraShakeAndTilt.Shake(rule.shake, rule.shakeDuration);
            if (playerHurt)
            {
                HitStopTime.Freeze(rule.hitStop);
                return;
            }

            RigVisual visual = target.GetComponentInParent<RigVisual>();
            if (visual == null) return;
            visual.HitStop(rule.hitStop);
            if (rule.flashStrength > 0f) visual.Flash(set.flashMaterial, set.flashColor, rule.flashStrength, rule.flashDuration);
        }

        /// <summary>受擊框的範圍；沒有的話用物件位置估計。</summary>
        private Bounds BodyBounds(GameObject target)
        {
            var best = new Bounds(target.transform.position, Vector3.one);
            float bestArea = 0f;
            target.GetComponents(colliders);
            foreach (Collider2D col in colliders)
            {
                if (!col.enabled) continue;
                float area = col.bounds.size.x * col.bounds.size.y;
                if (area <= bestArea) continue;
                bestArea = area;
                best = col.bounds;
            }
            return best;
        }
    }
}
