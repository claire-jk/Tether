using UnityEngine;

public class CameraVerticalLook : MonoBehaviour
{
    [Header("上下看驗收參數（可在 Inspector 邊玩邊調）")]
    [SerializeField] private float maxVerticalOffset = 2.5f;   // 最大上下偏移距離（world unit）
    [SerializeField] private float lookMoveSpeed = 6f;          // 按住 W/S 時的偏移變化速度
    [SerializeField] private float returnSpeed = 8f;            // 放開後回到 0 的速度
    [SerializeField] private float holdDelay = 0f;              // 長按延遲秒數（0 = 立即開始）

    private float currentOffsetY = 0f;
    private float holdTimer = 0f;

    public float CurrentOffsetY => currentOffsetY;

    private void Update()
    {
        if (CombatInputBuffer.Instance != null && CombatInputBuffer.Instance.IsGamePaused())
        {
            return;
        }

        float verticalInput = 0f;
        if (TetherInput.GetKey(KeyCode.W)) verticalInput += 1f;
        if (TetherInput.GetKey(KeyCode.S)) verticalInput -= 1f;

        if (!Mathf.Approximately(verticalInput, 0f))
        {
            holdTimer += Time.deltaTime;
            if (holdTimer >= holdDelay)
            {
                float targetOffset = verticalInput * maxVerticalOffset;
                currentOffsetY = Mathf.MoveTowards(currentOffsetY, targetOffset, lookMoveSpeed * Time.deltaTime);
            }
        }
        else
        {
            holdTimer = 0f;
            currentOffsetY = Mathf.MoveTowards(currentOffsetY, 0f, returnSpeed * Time.deltaTime);
        }

        Vector3 localPos = transform.localPosition;
        localPos.y = currentOffsetY;
        transform.localPosition = localPos;
    }
}