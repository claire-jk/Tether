using UnityEngine;

namespace Tether.Boss
{
    public class MX_Duck2State : MonoBehaviour
    {
        [SerializeField] private MX_Duck2 duck2;

        public string StateName => "MX_Duck2";
        public bool IsActive => duck2 != null && duck2.IsDuck2Active;

        private void Awake()
        {
            if (duck2 == null)
            {
                duck2 = GetComponent<MX_Duck2>() ?? GetComponentInParent<MX_Duck2>();
            }
        }

        public void EnterState() => duck2?.StartDuck2();
        public void ExitState() => duck2?.StopDuck2();
    }
}