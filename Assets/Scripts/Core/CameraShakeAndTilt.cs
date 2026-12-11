using System.Collections;
using UnityEngine;

namespace Tether.Core
{
    public class CameraShakeAndTilt : MonoBehaviour
    {
        public static CameraShakeAndTilt Instance { get; private set; }

        [Header("場地與鏡頭規格（寬 17.8 / 高 10 / 16:9）")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private bool lockFixedCamera = false;
        [SerializeField] private Vector3 fixedCameraPosition = new Vector3(0f, 0f, -10f);
        [SerializeField] private float fixedOrthoSize = 5f;
        [SerializeField] private Vector2 arenaSize = new Vector2(17.8f, 10f);

        [Header("跟隨玩家設定")]
        [SerializeField] private bool followPlayer = true;
        [SerializeField] private Transform followTarget;
        [SerializeField] private Vector2 followOffset = Vector2.zero;
        [SerializeField] private float followSmoothSpeed = 8f;
        [SerializeField] private bool clampToArenaBounds = false;

        [Header("長按 W / S 鏡頭上下移動設定")]
        [SerializeField] private bool enableVerticalPan = true;
        [SerializeField] private float verticalMoveSpeed = 6f;
        [SerializeField] private float maxVerticalOffset = 3.5f;
        [Tooltip("向下看的最大距離。Boss 戰地面切齊畫面下緣，向下看會看到地底，所以預設 0（擋住）")]
        [SerializeField] private float maxDownwardOffset = 0f;
        [SerializeField] private bool returnToCenterWhenReleased = true;
        [SerializeField] private float returnSpeed = 8f;

        private Vector3 baseLocalPosition;
        private Vector3 currentFollowBasePos;
        private Quaternion originalRotation;
        private Coroutine tiltCoroutine;
        private Coroutine shakeCoroutine;
        private Vector3 shakeOffset;
        private float verticalPanOffset = 0f;

        public Vector2 ArenaSize => arenaSize;
        public float HalfWidth => arenaSize.x * 0.5f;   // 8.9
        public float HalfHeight => arenaSize.y * 0.5f;  // 5.0
        public float VerticalPanOffset => verticalPanOffset;

        private void Awake()
        {
            if (Instance == null) Instance = this;
            else
            {
                Destroy(gameObject);
                return;
            }

            if (targetCamera == null) targetCamera = GetComponent<Camera>();
            baseLocalPosition = transform.localPosition;
            currentFollowBasePos = transform.position;
            originalRotation = transform.localRotation;

            ResolveFollowTargetIfNeeded();
            ApplyFixedCameraSettings();
        }

        private void Update()
        {
            ResolveFollowTargetIfNeeded();
            UpdateVerticalPanInput();
        }

        private void LateUpdate()
        {
            Vector3 panOffset = new Vector3(0f, verticalPanOffset, 0f);

            if (lockFixedCamera)
            {
                transform.position = fixedCameraPosition + panOffset + shakeOffset;
                if (targetCamera != null && targetCamera.orthographic)
                {
                    targetCamera.orthographicSize = fixedOrthoSize;
                }
                return;
            }

            if (followPlayer && followTarget != null)
            {
                float zPos = fixedCameraPosition.z != 0f ? fixedCameraPosition.z : transform.position.z;
                Vector3 desiredPos = new Vector3(
                    followTarget.position.x + followOffset.x,
                    followTarget.position.y + followOffset.y,
                    zPos
                );

                if (clampToArenaBounds && targetCamera != null && targetCamera.orthographic)
                {
                    float camHalfH = targetCamera.orthographicSize;
                    float camHalfW = camHalfH * targetCamera.aspect;
                    float minX = -HalfWidth + camHalfW;
                    float maxX = HalfWidth - camHalfW;
                    float minY = -HalfHeight + camHalfH;
                    float maxY = HalfHeight - camHalfH;

                    if (minX <= maxX) desiredPos.x = Mathf.Clamp(desiredPos.x, minX, maxX);
                    if (minY <= maxY) desiredPos.y = Mathf.Clamp(desiredPos.y, minY, maxY);
                }

                currentFollowBasePos = Vector3.Lerp(currentFollowBasePos, desiredPos, followSmoothSpeed * Time.deltaTime);
                transform.position = currentFollowBasePos + panOffset + shakeOffset;
            }
            else
            {
                transform.localPosition = baseLocalPosition + panOffset + shakeOffset;
            }
        }

        private void ResolveFollowTargetIfNeeded()
        {
            if (followTarget != null) return;

            PlayerController player = FindAnyObjectByType<PlayerController>();
            if (player != null)
            {
                followTarget = player.transform;
                return;
            }

            GameObject playerObj = GameObject.FindGameObjectWithTag("Player");
            if (playerObj != null)
            {
                followTarget = playerObj.transform;
            }
        }

        private void UpdateVerticalPanInput()
        {
            if (!enableVerticalPan)
            {
                verticalPanOffset = 0f;
                return;
            }

            float inputY = 0f;
            if (Input.GetKey(KeyCode.W)) inputY += 1f;
            if (Input.GetKey(KeyCode.S)) inputY -= 1f;

            if (Mathf.Abs(inputY) > 0.01f)
            {
                verticalPanOffset += inputY * verticalMoveSpeed * Time.unscaledDeltaTime;
                verticalPanOffset = Mathf.Clamp(verticalPanOffset, -Mathf.Min(maxDownwardOffset, maxVerticalOffset), maxVerticalOffset);
            }
            else if (returnToCenterWhenReleased && Mathf.Abs(verticalPanOffset) > 0.0001f)
            {
                verticalPanOffset = Mathf.MoveTowards(verticalPanOffset, 0f, returnSpeed * Time.unscaledDeltaTime);
            }
        }

        public void ResetVerticalPan()
        {
            verticalPanOffset = 0f;
        }

        [ContextMenu("套用固定鏡頭與 17.8x10 場地規格")]
        public void ApplyFixedCameraSettings()
        {
            if (targetCamera == null) targetCamera = GetComponent<Camera>();
            if (targetCamera != null && targetCamera.orthographic)
            {
                targetCamera.orthographicSize = fixedOrthoSize;
            }

            if (lockFixedCamera)
            {
                transform.position = fixedCameraPosition;
            }
            else if (followPlayer && followTarget != null)
            {
                float zPos = fixedCameraPosition.z != 0f ? fixedCameraPosition.z : transform.position.z;
                currentFollowBasePos = new Vector3(
                    followTarget.position.x + followOffset.x,
                    followTarget.position.y + followOffset.y,
                    zPos
                );
                transform.position = currentFollowBasePos;
            }

            baseLocalPosition = transform.localPosition;
            shakeOffset = Vector3.zero;
            verticalPanOffset = 0f;
        }

        /// <summary>
        /// 觸發 Parry 扭轉畫面效果 (逆時針扭轉 5 度並快速恢復)
        /// </summary>
        public void TriggerParryTilt(float tiltAngle = 5f, float duration = 0.15f)
        {
            if (tiltCoroutine != null) StopCoroutine(tiltCoroutine);
            tiltCoroutine = StartCoroutine(ParryTiltRoutine(tiltAngle, duration));
        }

        /// <summary>
        /// 觸發畫面震動效果（相對於目前鏡頭位置偏移，結束後自動歸零）
        /// </summary>
        public void TriggerShake(float intensity = 0.25f, float duration = 0.2f)
        {
            if (shakeCoroutine != null) StopCoroutine(shakeCoroutine);
            shakeCoroutine = StartCoroutine(ShakeRoutine(intensity, duration));
        }

        private IEnumerator ParryTiltRoutine(float tiltAngle, float duration)
        {
            Quaternion targetRotation = Quaternion.Euler(0f, 0f, tiltAngle);
            float halfDuration = duration * 0.3f;
            float returnDuration = duration * 0.7f;

            float timer = 0f;
            while (timer < halfDuration)
            {
                timer += Time.deltaTime;
                transform.localRotation = Quaternion.Slerp(originalRotation, targetRotation, timer / halfDuration);
                yield return null;
            }

            timer = 0f;
            while (timer < returnDuration)
            {
                timer += Time.deltaTime;
                transform.localRotation = Quaternion.Slerp(targetRotation, originalRotation, timer / returnDuration);
                yield return null;
            }

            transform.localRotation = originalRotation;
            tiltCoroutine = null;
        }

        private IEnumerator ShakeRoutine(float intensity, float duration)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float damper = 1f - Mathf.Clamp01(elapsed / duration);
                Vector2 random2D = UnityEngine.Random.insideUnitCircle * (intensity * damper);
                shakeOffset = new Vector3(random2D.x, random2D.y, 0f);
                yield return null;
            }

            shakeOffset = Vector3.zero;
            shakeCoroutine = null;
        }

        private void OnDrawGizmos()
        {
            Vector3 center = new Vector3(0f, 0f, 0f);
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireCube(center, new Vector3(arenaSize.x, arenaSize.y, 0.1f));
        }
    }
}