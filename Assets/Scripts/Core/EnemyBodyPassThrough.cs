using System.Collections.Generic;
using Tether.Boss;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tether.Core
{
    /// <summary>
    /// 敵人本體不擋操控角色（01 1.1：傷害只由攻擊判定 hitbox 決定，沒有本體碰撞）。
    ///
    /// 老卡爾與小怪身上的實體碰撞體會把佩妮洛普／諾拉推開、壓在牆角，甚至讓人無法起跳。
    /// 這裡讓「敵人的實體碰撞體」與「佩妮洛普、諾拉的碰撞體」互相忽略：
    ///   - 老卡爾與小怪之間也互相忽略，否則小怪走路會把站定的老卡爾推走。
    ///   - 敵人仍站在地上、仍被牆擋住（只忽略與角色、老卡爾與小怪之間的碰撞）。
    ///   - 所有招式的命中都是 Overlap 查詢（OC_Charge 的本體衝撞也是），不受影響。
    ///   - 諾拉以夥伴球飛行時也一樣穿過本體；Tag 為 WeakPoint 的碰撞體不忽略，仍能被球撞破。
    ///   - 小怪彼此之間仍會互相擋住，才不會疊在一起。
    /// 小怪與屍袋會在戰鬥中生成：生成時呼叫 RequestRescan 立即收集，另外也定期重新收集。
    /// 每次載入場景（含死亡重生、重新開始）都會重新建立。
    /// </summary>
    [DefaultExecutionOrder(10000)]   // 排在同一物理步的其他 FixedUpdate 之後，才收得到剛生成的物件
    public class EnemyBodyPassThrough : MonoBehaviour
    {
        [SerializeField] private float rescanInterval = 0.25f;

        private readonly List<Collider2D> playerCols = new List<Collider2D>();
        private readonly List<Collider2D> partnerCols = new List<Collider2D>();
        private readonly List<Collider2D> bossCols = new List<Collider2D>();
        private readonly List<Collider2D> minionCols = new List<Collider2D>();
        private readonly List<Collider2D> enemyCols = new List<Collider2D>();   // 老卡爾＋小怪
        private readonly List<Collider2D> bagCols = new List<Collider2D>();
        private static bool rescanRequested;
        private float nextRescanTime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Init()
        {
            // AfterSceneLoad 只在遊戲啟動時執行一次，之後重新載入場景要靠 sceneLoaded
            SceneManager.sceneLoaded -= HandleSceneLoaded;
            SceneManager.sceneLoaded += HandleSceneLoaded;
            EnsureForBossScene();
        }

        private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode) => EnsureForBossScene();

        /// <summary>有新的敵人或屍袋碰撞體時呼叫，在下一個物理步之前就套用忽略。</summary>
        public static void RequestRescan() => rescanRequested = true;

        private static void EnsureForBossScene()
        {
            if (FindAnyObjectByType<EnemyBodyPassThrough>() != null) return;
            if (FindAnyObjectByType<BossController>() == null) return;
            new GameObject("[EnemyBodyPassThrough]").AddComponent<EnemyBodyPassThrough>();
        }

        private void FixedUpdate()
        {
            if (rescanRequested || Time.time >= nextRescanTime)
            {
                rescanRequested = false;
                nextRescanTime = Time.time + rescanInterval;
                Rescan();
            }

            ApplyIgnore(playerCols, true);
            ApplyIgnore(partnerCols, true);
            ApplyIgnore(bossCols, minionCols, true);

            // B1.10：屍袋只擋子彈與勾爪，不擋角色、老卡爾與小怪移動
            ApplyIgnore(bagCols, playerCols, true);
            ApplyIgnore(bagCols, partnerCols, true);
            ApplyIgnore(bagCols, enemyCols, true);
        }

        private void Rescan()
        {
            playerCols.Clear();
            PlayerController player = FindAnyObjectByType<PlayerController>();
            if (player != null) CollectCharacter(player.gameObject, playerCols);

            partnerCols.Clear();
            PartnerController partner = FindAnyObjectByType<PartnerController>();
            if (partner != null) CollectCharacter(partner.gameObject, partnerCols);

            bossCols.Clear();
            minionCols.Clear();
            enemyCols.Clear();
            foreach (BossController boss in FindObjectsByType<BossController>(FindObjectsSortMode.None))
            {
                CollectEnemySolid(boss.gameObject, bossCols);
            }
            foreach (MinionController minion in FindObjectsByType<MinionController>(FindObjectsSortMode.None))
            {
                CollectEnemySolid(minion.gameObject, minionCols);
            }
            enemyCols.AddRange(bossCols);
            enemyCols.AddRange(minionCols);

            bagCols.Clear();
            foreach (OC_Bag bag in FindObjectsByType<OC_Bag>(FindObjectsSortMode.None)) CollectCharacter(bag.gameObject, bagCols);
            foreach (OC_BagHigh bag in FindObjectsByType<OC_BagHigh>(FindObjectsSortMode.None)) CollectCharacter(bag.gameObject, bagCols);
        }

        private void ApplyIgnore(List<Collider2D> characterCols, bool ignore) => ApplyIgnore(enemyCols, characterCols, ignore);

        private static void ApplyIgnore(List<Collider2D> bodies, List<Collider2D> characterCols, bool ignore)
        {
            for (int e = 0; e < bodies.Count; e++)
            {
                Collider2D enemy = bodies[e];
                if (enemy == null) continue;
                for (int c = 0; c < characterCols.Count; c++)
                {
                    Collider2D ch = characterCols[c];
                    if (ch == null) continue;
                    if (Physics2D.GetIgnoreCollision(enemy, ch) == ignore) continue;
                    Physics2D.IgnoreCollision(enemy, ch, ignore);
                }
            }
        }

        /// <summary>角色身上的所有碰撞體（含觸發器：諾拉的夥伴球判定可能是觸發器，狀態切換時需一併處理）。</summary>
        private static void CollectCharacter(GameObject root, List<Collider2D> into)
        {
            Collider2D[] cols = root.GetComponentsInChildren<Collider2D>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null) into.Add(cols[i]);
            }
        }

        /// <summary>敵人的實體碰撞體（觸發器不動，避免影響其他觸發判定）。</summary>
        private static void CollectEnemySolid(GameObject root, List<Collider2D> into)
        {
            Collider2D[] cols = root.GetComponentsInChildren<Collider2D>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] == null || cols[i].isTrigger) continue;
                if (cols[i].CompareTag("WeakPoint")) continue;
                into.Add(cols[i]);
            }
        }
    }
}
