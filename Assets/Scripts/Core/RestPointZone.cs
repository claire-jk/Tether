using UnityEngine;

public class RestPointZone : MonoBehaviour, IRestPointProvider
{
    [Header("休息點設定")]
    [SerializeField] private bool isPlayerInside = false;
    [SerializeField] private KeyCode testEquipKey = KeyCode.None; // 若想測試按鍵換裝可指定，預設 None

    public bool IsAtRestPoint => isPlayerInside;

    private PlayerController currentPlayer;

    private void Update()
    {
        if (testEquipKey != KeyCode.None && isPlayerInside && currentPlayer != null && Input.GetKeyDown(testEquipKey))
        {
            if (currentPlayer.ActiveLoadout != null)
            {
                currentPlayer.TryEquipLoadout(currentPlayer.ActiveLoadout);
            }
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        PlayerController player = other.GetComponent<PlayerController>() ?? other.GetComponentInParent<PlayerController>();
        if (player == null) return;

        currentPlayer = player;
        isPlayerInside = true;
        player.SetRestPointState(true);
        Debug.Log($"<color=green>[RestPoint] 進入休息點：{gameObject.name}（可更換屍鍛工具與追憶）</color>");
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        PlayerController player = other.GetComponent<PlayerController>() ?? other.GetComponentInParent<PlayerController>();
        if (player == null) return;

        if (currentPlayer == player)
        {
            currentPlayer = null;
        }
        isPlayerInside = false;
        player.SetRestPointState(false);
        Debug.Log($"<color=yellow>[RestPoint] 離開休息點：{gameObject.name}（已鎖定配置更換）</color>");
    }
}