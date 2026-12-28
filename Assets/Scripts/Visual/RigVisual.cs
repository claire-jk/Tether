using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tether.Visual
{
    /// <summary>
    /// 綁骨角色外觀層的共同部分。掛在原本的角色物件上，執行時生出綁骨角色並藏起原本的測試圖。
    /// 遊戲邏輯照舊讀寫原本的 SpriteRenderer（翻面、變色、閃爍、顯示），這裡每格把結果同步到綁骨角色。
    /// 沒有指定 rigSet 時什麼都不做，畫面維持原本的測試圖。
    /// </summary>
    [DefaultExecutionOrder(200)]
    public abstract class RigVisual : MonoBehaviour
    {
        [Header("綁骨外觀")]
        [SerializeField] protected CharacterRigSet rigSet;
        [Tooltip("原本的測試圖；執行時不顯示，但翻面與顏色仍以它為準")]
        [SerializeField] protected SpriteRenderer sourceRenderer;
        [Tooltip("一併藏起來的測試用圖（眼睛、槍口方塊等）")]
        [SerializeField] protected SpriteRenderer[] placeholders = new SpriteRenderer[0];
        [Tooltip("額外的大小倍率，播放中可即時調整；角色本身的身高比例在 RigSet 的 Display Scale")]
        [SerializeField] protected float visualScale = 1f;
        [Tooltip("腳底相對角色物件中心的高度（碰撞框底部）")]
        [SerializeField] protected float footOffset = -0.5f;
        [SerializeField] protected int sortingOrder = 0;
        [Tooltip("翻面過渡秒數；0 = 立刻翻面")]
        [SerializeField] protected float flipDuration = 0f;
        [Tooltip("攻擊特效；留空代表沒有")]
        [SerializeField] protected RigFxSet fxSet;

        private readonly Dictionary<string, Transform> bones = new Dictionary<string, Transform>();
        private SpriteRenderer[] parts = new SpriteRenderer[0];
        private Color lastColor = Color.white;
        private bool lastVisible = true;
        private float facingBlend = 1f;
        private string actionClip;
        private float actionCommit;
        private RigFxPlayer fx;
        private RigFlash flash;
        private float recoil;
        private float recoilElapsed;
        private const float RecoilSeconds = 0.2f;

        protected Transform Pivot { get; private set; }
        protected RigAnimator Rig { get; private set; }
        protected Transform Muzzle { get; private set; }
        protected CharacterHurtbox Hurtbox { get; private set; }
        public bool HasHurtRect => rigSet != null && rigSet.hurtSize.x > 0f && rigSet.hurtSize.y > 0f;
        /// <summary>方框受擊範圍（角色物件座標）。</summary>
        public Vector2 HurtCenter => new Vector2(0f, footOffset + rigSet.hurtCenterY * Scale);
        /// <summary>頭頂相對角色物件中心的高度；沒有外觀資料時為 0。</summary>
        public float HeadTopY => rigSet != null && rigSet.bodyHeight > 0f ? footOffset + rigSet.bodyHeight * Scale : 0f;
        public Vector2 HurtSize => rigSet.hurtSize * Scale;
        protected bool Ready => Rig != null;
        /// <summary>跑步動作播到第幾輪（一輪兩步）；不在跑步時為 -1。給腳步聲用。</summary>
        public float RunCycle
        {
            get
            {
                if (!Ready || !Rig.Looping || Rig.Length <= 0f) return -1f;
                return Rig.Current == "run" || Rig.Current == "run_back" || Rig.Current == "follow" ? Rig.Time / Rig.Length : -1f;
            }
        }
        protected float Scale => visualScale * (rigSet.displayScale > 0f ? rigSet.displayScale : 1f);

        protected virtual void Awake()
        {
            if (rigSet == null || rigSet.prefab == null)
            {
                Debug.LogWarning($"[角色外觀] {name} 沒有指定綁骨資料，維持原本的圖", this);
                enabled = false;
                return;
            }

            if (sourceRenderer == null) sourceRenderer = GetComponent<SpriteRenderer>();
            Spawn();
        }

        protected virtual void OnDestroy()
        {
            Rig?.Destroy();
            fx?.Destroy();
            flash?.Destroy();
        }

        private void Spawn()
        {
            Pivot = new GameObject("RigVisual").transform;
            Pivot.SetParent(transform, false);
            Pivot.localPosition = new Vector3(0f, footOffset, 0f);

            GameObject body = Instantiate(rigSet.prefab, Pivot, false);
            body.name = rigSet.prefab.name;
            body.transform.localPosition = Vector3.zero;
            body.transform.localRotation = Quaternion.identity;
            body.transform.localScale = Vector3.one;

            foreach (Transform t in body.GetComponentsInChildren<Transform>(true))
            {
                if (t != body.transform && !bones.ContainsKey(t.name)) bones.Add(t.name, t);
            }

            // 讓腳底落在 Pivot 上
            Transform root = Bone(rigSet.rootBone);
            if (root != null)
            {
                Vector3 local = Pivot.InverseTransformPoint(root.position);
                body.transform.localPosition = new Vector3(-local.x, rigSet.rootHeight - local.y, 0f);
            }

            foreach (string layer in rigSet.hiddenLayers)
            {
                Transform t = Bone(layer);
                if (t != null && t.TryGetComponent(out SpriteRenderer sr)) sr.enabled = false;
            }

            if (!string.IsNullOrEmpty(rigSet.muzzleBone) && Bone(rigSet.muzzleBone) != null)
            {
                Muzzle = new GameObject("Muzzle").transform;
                Muzzle.SetParent(Bone(rigSet.muzzleBone), false);
                Muzzle.localPosition = rigSet.muzzleOffset;
            }

            SortingGroup group = Pivot.gameObject.AddComponent<SortingGroup>();
            group.sortingOrder = sortingOrder;
            parts = body.GetComponentsInChildren<SpriteRenderer>(true);

            // 用 forceRenderingOff 而不是 enabled：遊戲邏輯會自己開關 enabled
            if (sourceRenderer != null)
            {
                sourceRenderer.forceRenderingOff = true;
                // 測試方塊用顏色區分角色，不能染到正式的圖上；之後遊戲邏輯改的顏色（閃爍、紅光）照常同步
                sourceRenderer.color = Color.white;
            }
            foreach (SpriteRenderer sr in placeholders)
            {
                if (sr != null) sr.forceRenderingOff = true;
            }

            Animator animator = body.GetComponent<Animator>();
            if (animator == null) animator = body.AddComponent<Animator>();
            animator.runtimeAnimatorController = null;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Rig = new RigAnimator(animator, rigSet, $"{name} Rig");
            Rig.Play("idle");
            Pivot.localScale = new Vector3(Scale, Scale, 1f);
            SetupHurtbox();
            if (fxSet != null) fx = new RigFxPlayer(fxSet, Muzzle, HasGroundBelow);
        }

        private void SetupHurtbox()
        {
            bool useOutline = rigSet.hurtOutline != null && rigSet.hurtOutline.Length >= 3;
            if (!useOutline && !HasHurtRect) return;
            Hurtbox = CharacterHurtbox.Create(gameObject);
            if (Hurtbox == null) return;

            if (useOutline)
            {
                var outlineBones = new Transform[rigSet.hurtOutline.Length];
                var outlinePoints = new Vector2[rigSet.hurtOutline.Length];
                for (int i = 0; i < outlineBones.Length; i++)
                {
                    outlineBones[i] = Bone(rigSet.hurtOutline[i].bone);
                    outlinePoints[i] = rigSet.hurtOutline[i].point;
                }
                ApplyFacing(0f);
                Hurtbox.UseOutline(outlineBones, outlinePoints, footOffset);
            }
            else
            {
                Hurtbox.SetBox(HurtCenter, HurtSize);
            }
        }

        private void FixedUpdate()
        {
            // 翻面過渡中寬度會被壓扁、受擊抖動時會偏移，等結束再更新
            if (Hurtbox != null && recoil == 0f && Mathf.Abs(facingBlend) >= 1f) Hurtbox.UpdateOutline();
        }

        // 在遊戲邏輯的 Update 之後、Animator 計算之前決定動作，同一格就會反映
        private void Update()
        {
            if (!Ready || Time.deltaTime <= 0f) return;
            Drive(Time.deltaTime);
            Rig.Tick(Time.deltaTime);
        }

        protected virtual void LateUpdate()
        {
            if (!Ready) return;
            ApplyFacing(Time.deltaTime);
            ApplyRecoil(Time.deltaTime);
            SyncAppearance();
            flash?.Tick(Time.deltaTime, lastColor);
            TickFx();
        }

        /// <summary>被打中時是否閃白；只有敵人會。</summary>
        protected virtual bool FlashesWhenHit => false;

        public void Flash(Material flashMaterial, Color color, float strength, float seconds)
        {
            if (!Ready || !FlashesWhenHit) return;
            if (flash == null) flash = new RigFlash(parts);
            flash.Begin(flashMaterial, color, strength, seconds, lastColor);
        }

        /// <summary>
        /// 受擊反應：動作停一下，身體被打退、壓扁再彈回來。只影響外觀，位置與招式判定照常。
        /// </summary>
        /// <param name="stopSeconds">動作停頓秒數，停完會追回進度</param>
        /// <param name="directionX">受力方向</param>
        /// <param name="distance">打退距離（unit）</param>
        public void HitReact(float stopSeconds, float directionX, float distance)
        {
            if (!Ready || !FlashesWhenHit) return;
            if (stopSeconds > 0f) Rig.HitStop(stopSeconds, true);
            if (distance <= 0f) return;
            // 小的一下不要蓋掉還在進行的大的一下
            if (distance < Mathf.Abs(recoil) * RecoilLeft) return;
            recoil = distance * (directionX < 0f ? -1f : 1f);
            recoilElapsed = 0f;
        }

        private float RecoilLeft
        {
            get
            {
                float t = Mathf.Clamp01(recoilElapsed / RecoilSeconds);
                return (1f - t) * (1f - t);
            }
        }

        /// <summary>用遊戲時間彈回：全場頓幀時會停在被打退最遠的地方，那一下才看得清楚。</summary>
        private void ApplyRecoil(float dt)
        {
            if (recoil == 0f) return;
            float left = RecoilLeft;
            recoilElapsed += dt;
            float tremble = Mathf.Sin(Time.unscaledTime * 95f) * 0.18f * left;
            float parent = transform.lossyScale.x < 0f ? -1f : 1f;
            Pivot.localPosition = new Vector3(recoil * (left + tremble) * parent, footOffset, 0f);

            // 腳底為軸壓扁
            float squash = Mathf.Min(0.12f, Mathf.Abs(recoil) * 0.45f) * left;
            Vector3 s = Pivot.localScale;
            Pivot.localScale = new Vector3(s.x * (1f + squash * 0.7f), s.y * (1f - squash), s.z);

            if (recoilElapsed < RecoilSeconds) return;
            recoil = 0f;
            Pivot.localPosition = new Vector3(0f, footOffset, 0f);
        }

        /// <summary>這個位置底下有沒有地面；決定要不要出現砸地特效。</summary>
        protected virtual bool HasGroundBelow(Vector2 point) => true;

        /// <summary>用這一格最後的動作時間與角色位置更新攻擊特效。</summary>
        private void TickFx()
        {
            if (fx == null) return;
            float facing = FacingSign >= 0f ? 1f : -1f;
            fx.Tick(Rig, Pivot.position, new Vector2(Scale * facing, Scale), IsVisible, Time.deltaTime);
        }

        /// <summary>1 面向右、-1 面向左。</summary>
        protected abstract float FacingSign { get; }

        private void ApplyFacing(float dt)
        {
            float target = FacingSign >= 0f ? 1f : -1f;
            facingBlend = flipDuration > 0f ? Mathf.MoveTowards(facingBlend, target, dt * 2f / flipDuration) : target;
            // 不讓寬度變成 0，骨骼矩陣才不會失效
            float x = Mathf.Abs(facingBlend) < 0.1f ? 0.1f * target : facingBlend;
            // 角色物件本身可能已經用負的 scale.x 翻面，先抵銷
            float parent = transform.lossyScale.x < 0f ? -1f : 1f;
            Pivot.localScale = new Vector3(Scale * x * parent, Scale, 1f);
        }

        /// <summary>播放一次性動作。commit 秒（動作時間）之後，有移動等需求就可以打斷；否則播到結束。</summary>
        protected void PlayAction(string clip, float commit = float.PositiveInfinity, float speed = 1f, float startTime = 0f, float fade = 0.05f)
        {
            if (!Rig.Has(clip)) return;
            Rig.Play(clip, speed, fade, startTime, true);
            actionClip = clip;
            actionCommit = commit;
        }

        /// <summary>角色物件即將銷毀時，把外觀留在原地播完最後的動作，再淡出消失。</summary>
        protected void LeaveCorpse(string clip, float hold, float fade)
        {
            if (!Ready || !Rig.Has(clip)) return;
            flash?.Restore();
            Vector3 position = Pivot.position;
            float facing = FacingSign >= 0f ? 1f : -1f;
            Pivot.SetParent(null, true);
            Pivot.SetPositionAndRotation(position, Quaternion.identity);
            Pivot.localScale = new Vector3(Scale * facing, Scale, 1f);

            Rig.Play(clip, 1f, 0.06f, 0f, true);
            Pivot.gameObject.AddComponent<RigCorpse>().Begin(Rig, parts, Rig.Length + hold, fade);
            Rig = null;   // 之後由 RigCorpse 負責更新與釋放
        }

        /// <summary>一次性動作是否還要繼續播。</summary>
        protected bool ActionHolds(bool wantsInterrupt)
        {
            if (actionClip == null) return false;
            if (Rig.Current == actionClip && !Rig.Finished && !(wantsInterrupt && Rig.Time >= actionCommit)) return true;
            actionClip = null;
            return false;
        }

        protected bool IsPlayingAction(string clip) => actionClip == clip && Rig.Current == clip;

        /// <summary>每格讀取遊戲狀態，決定要播的動作。</summary>
        protected abstract void Drive(float dt);

        protected virtual bool IsVisible => sourceRenderer == null || sourceRenderer.enabled;

        protected virtual Color CurrentColor => sourceRenderer != null ? sourceRenderer.color : Color.white;

        protected Transform Bone(string boneName) =>
            !string.IsNullOrEmpty(boneName) && bones.TryGetValue(boneName, out Transform t) ? t : null;

        /// <summary>骨骼目前的方向，以角色面向為準（面向左時鏡像），單位度。</summary>
        protected float AngleInPivot(Transform bone)
        {
            // 用 Vector 版本才會算進鏡像縮放
            Vector3 dir = Pivot.InverseTransformVector(bone.TransformVector(Vector3.right));
            return Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
        }

        /// <summary>移動動作的播放速度：讓腳步跟實際速度對得上。</summary>
        protected float FootSpeed(string clip, float actualSpeed)
        {
            float authored = Rig.ClipSpeed(clip) * Scale;
            return authored > 0.01f ? Mathf.Clamp(Mathf.Abs(actualSpeed) / authored, 0.4f, 1.8f) : 1f;
        }

        private void SyncAppearance()
        {
            Color color = CurrentColor;
            if (color != lastColor)
            {
                lastColor = color;
                foreach (SpriteRenderer sr in parts)
                {
                    if (sr != null) sr.color = color;
                }
            }

            bool visible = IsVisible;
            if (visible != lastVisible)
            {
                lastVisible = visible;
                foreach (SpriteRenderer sr in parts)
                {
                    if (sr != null) sr.forceRenderingOff = !visible;
                }
            }
        }
    }
}
